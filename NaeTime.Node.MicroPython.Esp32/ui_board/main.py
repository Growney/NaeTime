# main.py
from machine import Pin, SPI, UART, PWM
import led
import time
import ST7735  # Your driver file
import font5x8  # Optional font module if you have one
from dpad import DPad
from menu import Menu
from machine import PWM
from uart_comms import UARTCommsClient
from frequencies import (BANDS, BAND_NAMES, CUSTOM_BAND_ID,
                         find_band_channel, get_channel_display_values,
                         get_band_id, get_channel_freq)

# --- SPI and Pin Setup ---
spi = SPI(1, baudrate=20000000, polarity=0, phase=0,
          sck=Pin(19), mosi=Pin(21))

# Control pins
cs_pin = 4
rst_pin = 15
dc_pin = 2

# Initialize display
tft = ST7735.TFT(spi, dc_pin, rst_pin, cs_pin)

# Use red tab init (you can change to initb / initg if your display tab is different)
tft.initr()
tft.rotation(3)
tft.fill(ST7735.TFT.BLACK)

# Initialize D-pad with pin assignments
# up=19, down=16, left=18, right=17
dpad = DPad(up_pin=25, down_pin=27, left_pin=14, right_pin=26)

leds = led.RGBLed(red_pin=22, green_pin=32, blue_pin=33)

buzzer = Pin(13, Pin.OUT)

backlight = PWM(Pin(23), freq=1000, duty_u16=65535)

uartTx = Pin(17)
uartRx = Pin(16, Pin.IN, Pin.PULL_DOWN)

comms_uart = UART(2, baudrate=115200, tx=uartTx, rx=uartRx, timeout=0)

def on_comms_set_led(r, g, b, duration_ms):
    """Comms board asked for an LED colour. duration_ms > 0 turns the LEDs
    off automatically once it elapses."""
    if test_led_on:
        return  # Tests menu has manual control of the LED
    leds.set_colour_for(r, g, b, duration_ms)

uart_client = UARTCommsClient(comms_uart, on_set_led=on_comms_set_led)

# Create Settings submenu
network_menu = Menu(tft, dpad, title="Network Settings")

# Non-interactive status line at the top of the network menu.
# Updated with a live query each time the user enters the menu.
network_status_item = network_menu.add_item("Net: Unknown")
network_status_item.disabled = True

def on_dhcp_toggle(value):
    print(f"DHCP {'enabled' if value else 'disabled'}")
    # Grey out the static address fields when DHCP is active
    network_menu.set_item_disabled(ip_item, value)
    network_menu.set_item_disabled(subnet_item, value)
    network_menu.set_item_disabled(gateway_item, value)

def on_ip_change(value):
    print(f"IP address set to {value}")

def on_subnet_change(value):
    print(f"Subnet mask set to {value}")

def on_gateway_change(value):
    print(f"Gateway set to {value}")

def on_hostname_change(value):
    print(f"Hostname set to {value}")

def hostname_error(name):
    """Return why a hostname is invalid, or None. Same rules as the comms board:
    1-24 of a-z, 0-9 and '-', not starting or ending with '-'."""
    if not name:
        return "Name Empty"
    if name[0] == '-' or name[-1] == '-':
        return "Name Bad '-'"
    return None

# --- Populate network menu ---
# The hostname lets the server connect by name (<hostname> or <hostname>.local)
# instead of IP, and applies with DHCP or a static address.
hostname_item = network_menu.add_text_item("Hostname",
                                           text="",
                                           max_length=24,
                                           on_change=on_hostname_change)
dhcp_item = network_menu.add_toggle_item("DHCP",
                                          on_change=on_dhcp_toggle,
                                          initial=False)
ip_item = network_menu.add_ip_address_item("IP Address",
                                            ip="0.0.0.0",
                                            on_change=on_ip_change)
subnet_item = network_menu.add_ip_address_item("Subnet",
                                                ip="0.0.0.0",
                                                on_change=on_subnet_change)
gateway_item = network_menu.add_ip_address_item("Gateway",
                                                 ip="0.0.0.0",
                                                 on_change=on_gateway_change)

def apply_network_config():
    """Read current menu values and send a ConfigureNetwork command to the comms board."""
    dhcp    = dhcp_item.value_index == 1
    ip      = ip_item.get_value()
    subnet  = subnet_item.get_value()
    gateway = gateway_item.get_value()
    # Only send the hostname if the comms board reported one (older firmware doesn't support it)
    hostname = hostname_item.get_value() if not hostname_item.disabled else None
    print(f"Applying network config: dhcp={dhcp} ip={ip} subnet={subnet} gateway={gateway} hostname={hostname}")

    error = hostname_error(hostname) if hostname is not None else None
    if error is not None:
        apply_item.label = "Apply: " + error
        network_menu.redraw_item(apply_item)
        return

    # The call below blocks for up to the timeout, so show that it is busy first
    apply_item.label = "Applying..."
    network_menu.redraw_item(apply_item)

    result = uart_client.configure_network(dhcp, ip, subnet, gateway, hostname=hostname, timeout_ms=5000)
    if result is True:
        message = "Applied OK"
    elif result is False:
        message = "Apply Failed"
    else:
        message = "Apply Timeout"
    print("Network apply result:", message)

    # Show the result on the Apply item (where the cursor is) and the status line
    apply_item.label = "Apply: " + message
    network_status_item.label = message
    network_menu.redraw_item(apply_item)
    network_menu.redraw_item(network_status_item)

apply_item = network_menu.add_item("Apply", callback=apply_network_config)
network_menu.add_back_item()

# Start with static fields disabled until we know the DHCP state,
# and the hostname disabled until the comms board reports it
ip_item.disabled = True
subnet_item.disabled = True
gateway_item.disabled = True
hostname_item.disabled = True

# --- Radio menu ---
radio_menu = Menu(tft, dpad, title="Radio Config")

# Status line updated each time the menu is opened.
radio_status_item = radio_menu.add_item("Status: Unknown")
radio_status_item.disabled = True

# Cached lane configurations retrieved from the comms board.
_lane_configs = []

# RX5808 module sockets on the comms board, and the most lanes a node can have.
MODULE_COUNT = 8
MAX_LANES = 8

# Lanes per module (0 = not fitted) reported by the comms board, or None if it
# didn't answer (older firmware: one lane per module).
_lanes_per_module = None


def lane_modules(lanes_per_module):
    """Return the module serving each lane, in lane order.

    Same rule as the comms board (ModuleLayout.h): lane numbers are handed out
    round robin, one per fitted module in socket order, then a second lane for
    each module with two or more, and so on.
    """
    modules = []
    for round_index in range(MAX_LANES):
        for module, count in enumerate(lanes_per_module):
            if count > round_index and len(modules) < MAX_LANES:
                modules.append(module)
    return modules

def _refresh_channel_list(band_list_idx):
    """Replace the channel item's values list for the given band."""
    radio_channel_item.values = get_channel_display_values(band_list_idx)
    radio_channel_item.value_index = 0


def _update_lane_module_info(lane_idx):
    """Show which module the selected lane is on, and whether it is shared."""
    if _lanes_per_module is None:
        radio_lane_module_item.label = "Module: {}".format(lane_idx)
        return
    modules = lane_modules(_lanes_per_module)
    if lane_idx < len(modules):
        module = modules[lane_idx]
        shared = _lanes_per_module[module]
        if shared > 1:
            radio_lane_module_item.label = "Module {} (1 of {})".format(module, shared)
        else:
            radio_lane_module_item.label = "Module {}".format(module)
    else:
        radio_lane_module_item.label = "Module: none"


def _load_lane_into_editor(lane_idx):
    """Populate band / channel / custom-freq items from the cached lane config."""
    _update_lane_module_info(lane_idx)
    if lane_idx < len(_lane_configs):
        cfg = _lane_configs[lane_idx]
        band_id  = cfg['band_id']
        freq_mhz = cfg['frequency_mhz']
    else:
        band_id  = 0
        freq_mhz = 5800

    bi, ci = find_band_channel(band_id, freq_mhz)
    if bi is not None:
        # Known band and channel — select them by name.
        radio_band_item.value_index = bi
        _refresh_channel_list(bi)
        radio_channel_item.value_index = ci
        radio_menu.set_item_disabled(radio_channel_item, False)
        radio_menu.set_item_disabled(radio_custom_freq_item, True)
    else:
        # Unknown / custom frequency — fall back to the Custom entry.
        radio_band_item.value_index = len(BANDS)  # "Custom" sentinel
        radio_menu.set_item_disabled(radio_channel_item, True)
        radio_menu.set_item_disabled(radio_custom_freq_item, False)
        radio_custom_freq_item._value = freq_mhz

def on_radio_lane_change(value):
    """Called (live) when the user changes the lane selector."""
    _load_lane_into_editor(int(value))
    if radio_menu.visible:
        radio_menu._draw_full_menu()

# max_value is set from the comms board's lane count when the menu opens
radio_lane_item = radio_menu.add_numeric_item(
    "Lane", value=0, increment=1, min_value=0, max_value=MAX_LANES - 1,
    on_change=on_radio_lane_change, live_update=True)

# Which module the selected lane is on (information only)
radio_lane_module_item = radio_menu.add_item("Module: -")
radio_lane_module_item.disabled = True


def on_radio_band_change(value):
    """Called (live) when the user cycles through bands."""
    if value == "Custom":
        radio_menu.set_item_disabled(radio_channel_item, True)
        radio_menu.set_item_disabled(radio_custom_freq_item, False)
    else:
        bi = BAND_NAMES.index(value)
        _refresh_channel_list(bi)
        radio_menu.set_item_disabled(radio_channel_item, False)
        radio_menu.set_item_disabled(radio_custom_freq_item, True)
    if radio_menu.visible:
        radio_menu._draw_full_menu()


def on_radio_channel_change(value):
    """Called (live) when the user cycles through channels."""
    is_custom = (value == "Custom")
    radio_menu.set_item_disabled(radio_custom_freq_item, not is_custom)
    if radio_menu.visible:
        radio_menu._draw_full_menu()


radio_band_item = radio_menu.add_value_item(
    "Band", values=BAND_NAMES,
    on_change=on_radio_band_change, live_update=True)

radio_channel_item = radio_menu.add_value_item(
    "Channel", values=get_channel_display_values(0),
    on_change=on_radio_channel_change, live_update=True)

radio_custom_freq_item = radio_menu.add_numeric_item(
    "Custom MHz", value=5800, increment=1, min_value=5000, max_value=6000,
    fmt="{} MHz")
radio_custom_freq_item.disabled = True

def apply_radio_config():
    """Read current menu values and send a TuneLane command to the comms board."""
    lane      = radio_lane_item.get_value()
    band_name = radio_band_item.get_value()

    if band_name == "Custom":
        # Fully custom: use CUSTOM_BAND_ID and the manually entered frequency.
        band_id  = CUSTOM_BAND_ID
        freq_mhz = radio_custom_freq_item.get_value()
    else:
        bi       = BAND_NAMES.index(band_name)
        band_id  = get_band_id(bi)
        chan_val = radio_channel_item.get_value()
        if chan_val == "Custom":
            # Known band, custom channel frequency.
            freq_mhz = radio_custom_freq_item.get_value()
        else:
            ci       = radio_channel_item.value_index
            freq_mhz = get_channel_freq(bi, ci)

    print(f"Applying radio config: lane={lane} band_id={band_id} freq={freq_mhz}")
    result = uart_client.tune_lane(lane, band_id, freq_mhz, timeout_ms=5000)
    if result is True:
        radio_status_item.label = "Applied OK"
    elif result is False:
        radio_status_item.label = "Apply Failed"
    else:
        radio_status_item.label = "Apply Timeout"
    if radio_menu.visible:
        radio_menu._draw_item(0, False)  # refresh status row

radio_menu.add_item("Apply", callback=apply_radio_config)

# --- Module lanes submenu (Radio > Module Lanes) ---
# Sets how many lanes each RX5808 module serves, for boards that don't have all
# 8 modules fitted. 0 = no module in that socket. A module with several lanes
# is retuned from lane to lane. Lane numbers are handed out round robin over
# the fitted modules (see lane_modules), e.g. 4 modules with 2 lanes each:
# module 0 = lanes 0 and 4, module 1 = lanes 1 and 5, ...
module_menu = Menu(tft, dpad, title="Module Lanes")

module_status_item = module_menu.add_item("Status: Unknown")
module_status_item.disabled = True


def _module_lane_values():
    return [item.get_value() for item in module_items]


def _update_module_total():
    total = sum(_module_lane_values())
    if total == 0:
        module_total_item.label = "Total: 0 (need 1+)"
    elif total > MAX_LANES:
        module_total_item.label = "Total: {} (max {})".format(total, MAX_LANES)
    else:
        module_total_item.label = "Total: {} lanes".format(total)
    module_menu.redraw_item(module_total_item)


def on_module_lanes_change(value):
    _update_module_total()


module_items = []
for _module in range(MODULE_COUNT):
    module_items.append(module_menu.add_numeric_item(
        "Module {}".format(_module), value=1, increment=1, min_value=0, max_value=MAX_LANES,
        on_change=on_module_lanes_change, live_update=True))

module_total_item = module_menu.add_item("Total: -")
module_total_item.disabled = True


def apply_module_lanes():
    """Send the lanes per module to the comms board."""
    lanes_per_module = _module_lane_values()
    total = sum(lanes_per_module)
    if total < 1 or total > MAX_LANES:
        module_apply_item.label = "Apply: Need 1-{}".format(MAX_LANES)
        module_menu.redraw_item(module_apply_item)
        return

    # Retuning every module takes a moment, so show that it is busy first
    module_apply_item.label = "Applying..."
    module_menu.redraw_item(module_apply_item)

    result = uart_client.configure_module_lanes(lanes_per_module, timeout_ms=5000)
    if result is True:
        message = "Applied OK"
        # Lane numbers have changed, so reload the radio menu's lanes
        _refresh_radio_data()
    elif result is False:
        message = "Apply Failed"
    else:
        message = "Apply Timeout"
    print("Module lanes apply result:", message)
    module_apply_item.label = "Apply: " + message
    module_status_item.label = message
    module_menu.redraw_item(module_apply_item)
    module_menu.redraw_item(module_status_item)


module_apply_item = module_menu.add_item("Apply", callback=apply_module_lanes)
module_menu.add_back_item()


def open_module_menu():
    """Load the module layout from the comms board, then open the submenu."""
    if _lanes_per_module is not None:
        for item, count in zip(module_items, _lanes_per_module):
            item._value = count
        module_status_item.label = "Lanes: {}".format(sum(_lanes_per_module))
    else:
        for item in module_items:
            item._value = 1
        module_status_item.label = "Not supported"
    module_apply_item.label = "Apply"
    module_menu.set_item_disabled(module_apply_item, _lanes_per_module is None)
    _update_module_total()
    radio_menu.open_submenu(module_menu)


radio_menu.add_item("Module Lanes", callback=open_module_menu)
radio_menu.add_back_item()


def _refresh_radio_data():
    """Query the comms board for the module layout and lane configurations and
    load them into the radio menu."""
    global _lane_configs, _lanes_per_module

    modules = uart_client.query_module_configuration(timeout_ms=2000)
    print(f"Queried module configuration: {modules}")
    if modules is not None:
        _lanes_per_module = modules['lanes_per_module']
        lane_count = modules['lane_count']
    else:
        # Older comms board firmware: one lane per module
        _lanes_per_module = None
        lane_count = MAX_LANES
    radio_lane_item.max_value = max(0, lane_count - 1)

    result = uart_client.query_lane_configurations(lane_mask=0xFF, timeout_ms=5000)
    print(f"Queried lane configurations: {result}")
    radio_lane_item._value = 0
    if result is not None:
        _lane_configs = result['lanes']
        radio_status_item.label = "Lanes OK ({})".format(len(_lane_configs))
        # Initialise display with lane 0 values.
        _load_lane_into_editor(0)
    else:
        _lane_configs = []
        radio_status_item.label = "Status: Error"
        _update_lane_module_info(0)
        radio_band_item.value_index = 0
        _refresh_channel_list(0)
        radio_custom_freq_item._value = 5800


def open_radio_menu():
    """Query the comms board for lane configurations, populate the menu, then open it."""
    _refresh_radio_data()
    menu.open_submenu(radio_menu)

# --- Tests menu ---
tests_menu = Menu(tft, dpad, title="Tests")

test_buzzer_on = False
test_led_on = False
test_led_hue = 0

def on_test_buzzer_toggle(value):
    global test_buzzer_on
    test_buzzer_on = value
    buzzer.value(1 if value else 0)

def on_test_led_toggle(value):
    global test_led_on
    test_led_on = value
    if not value:
        leds.off()
    elif value:
        r, g, b = wheel(test_led_hue)
        leds.set_colour(r, g, b)

def on_test_led_hue_change(value):
    global test_led_hue
    test_led_hue = value
    r, g, b = wheel(test_led_hue)
    leds.set_colour(r, g, b)

tests_menu.add_toggle_item("Buzzer",
                            on_change=on_test_buzzer_toggle,
                            initial=False,
                            live_update=True)
tests_menu.add_separator()
tests_menu.add_toggle_item("LED",
                            on_change=on_test_led_toggle,
                            initial=False)
tests_menu.add_numeric_item("LED Hue",
                             value=0,
                             increment=1,
                             min_value=0,
                             max_value=255,
                             on_change=on_test_led_hue_change,
                             fmt="{}",
                             live_update=True)
tests_menu.add_separator()

# Detection tests: one item per lane. Selecting a lane makes the comms board
# inject an RSSI spike into that lane's ADC readings, so the pass, RSSI stream
# and pass colour all behave as for a real detection.
DETECTION_TEST_LANES = 8
detection_tests_menu = Menu(tft, dpad, title="Detection Tests")

def make_detection_trigger(lane):
    def trigger():
        item = detection_lane_items[lane]
        item.label = "Lane {}: ...".format(lane)
        detection_tests_menu.redraw_item(item)

        result = uart_client.trigger_test_detection(lane)
        if result is True:
            status = "OK"
        elif result is False:
            status = "Rejected"  # lane disabled, busy or thresholds unreachable
        else:
            status = "Timeout"
        print("Test detection lane", lane, "result:", status)
        item.label = "Lane {}: {}".format(lane, status)
        detection_tests_menu.redraw_item(item)
    return trigger

detection_lane_items = []
for _lane in range(DETECTION_TEST_LANES):
    detection_lane_items.append(
        detection_tests_menu.add_item("Lane {}".format(_lane),
                                      callback=make_detection_trigger(_lane)))
detection_tests_menu.add_back_item()

tests_menu.add_submenu("Detection Tests", detection_tests_menu)
tests_menu.add_back_item()

# Create and configure main menu
menu = Menu(tft, dpad, title="NaeTime Menu")

def open_network_menu():
    """Query the comms board for full network status, populate all menu items,
    then open the Network Settings submenu."""
    result = uart_client.query_network_status(timeout_ms=5000)
    print(f"Queried network status: {result}")
    if result is not None:
        connected = result['connected']
        dhcp      = result['dhcp']
        ip        = result['ip']
        subnet    = result['subnet']
        gateway   = result['gateway']

        network_status_item.label = "Net: Connected" if connected else "Net: Disconnected"

        # Update DHCP toggle (value_index 0 = Off/False, 1 = On/True)
        dhcp_item.value_index = 1 if dhcp else 0

        # Update IP address fields directly from the comms board values
        ip_item._segments      = [int(x) for x in ip.split('.')]
        subnet_item._segments  = [int(x) for x in subnet.split('.')]
        gateway_item._segments = [int(x) for x in gateway.split('.')]

        # Enable or grey out static fields based on DHCP state
        network_menu.set_item_disabled(ip_item, dhcp)
        network_menu.set_item_disabled(subnet_item, dhcp)
        network_menu.set_item_disabled(gateway_item, dhcp)

        # Older comms board firmware doesn't report a hostname
        hostname = result.get('hostname')
        if hostname is not None:
            hostname_item.set_value(hostname)
        network_menu.set_item_disabled(hostname_item, hostname is None)
    else:
        network_status_item.label = "Net: Unknown"
        network_menu.set_item_disabled(hostname_item, True)

    # Clear any result left over from the last time the menu was open
    apply_item.label = "Apply"

    menu.open_submenu(network_menu)

menu.add_item("Network", callback=open_network_menu)
menu.add_item("Radio", callback=open_radio_menu)
menu.add_submenu("Tests", tests_menu)

# Show the menu
menu.show()

print("NaeTime Menu System Started!")

def wheel(pos):
    """Map a 0-255 position to an RGB rainbow colour."""
    pos = pos & 255
    if pos < 85:
        return (255 - pos * 3, pos * 3, 0)
    elif pos < 170:
        pos -= 85
        return (0, 255 - pos * 3, pos * 3)
    else:
        pos -= 170
        return (pos * 3, 0, 255 - pos * 3)

buzzer.value(1)
time.sleep(0.1)
buzzer.value(0)

# Main loop
hue = 0
while True:
    uart_client.poll()
    menu.update()


# async def sound_buzzer(pattern):
#     global buzzer_pin
#     for step in pattern:

#         buzzer_pin.value(step[0])
#         await asyncio.sleep_ms(step[1])
    
#     buzzer_pin.value(0)