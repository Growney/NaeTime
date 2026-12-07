import json
import os
import sys
import time
import asyncio

LANE_CONFIG_FILE = '/lane_config.json'
NETWORK_CONFIG_FILE = '/network_config.json'
NODE_CONFIG_FILE = '/node_config.json'

# Lane settings can change rapidly (e.g. dragging a threshold slider), so they
# are written once no further changes have arrived for this long.
LANE_SAVE_DELAY_MS = 2000

_pending_lane_data = None
_lane_save_requested_at = 0
_lane_save_event = asyncio.Event()


def _write_json(path, data):
    """Write JSON so that losing power at any point leaves either the old or
    the new file readable: write a temp file, then swap it into place."""
    temp_path = path + '.tmp'
    with open(temp_path, 'w') as f:
        json.dump(data, f)
    try:
        os.remove(path)
    except OSError:
        pass
    os.rename(temp_path, path)


def _read_json(path):
    """Read JSON from path, falling back to the temp file in case power was
    lost after the old file was removed but before the rename completed."""
    for candidate in (path, path + '.tmp'):
        try:
            with open(candidate, 'r') as f:
                return json.load(f)
        except Exception:
            pass
    return None


def load_lane_config():
    """Load persisted lane configurations from flash.
    Returns a list of dicts or None if no saved config exists."""
    return _read_json(LANE_CONFIG_FILE)


def save_lane_config(lane_configurations):
    """Queue the lane configurations to be persisted to flash.
    The write happens in run_lane_config_saver once changes settle."""
    global _pending_lane_data
    global _lane_save_requested_at

    data = []
    for lc in lane_configurations:
        data.append({
            'is_enabled': lc.is_enabled,
            'bandId': lc.bandId,
            'frequency_in_mhz': lc.frequency_in_mhz,
            'entry_threshold': lc.entry_threshold,
            'exit_threshold': lc.exit_threshold,
            'pass_colour': list(lc.pass_colour),
            'pass_flash_ms': lc.pass_flash_ms,
        })
    _pending_lane_data = data
    _lane_save_requested_at = time.ticks_ms()
    _lane_save_event.set()
    return True


async def run_lane_config_saver():
    """Background task that writes queued lane configurations to flash."""
    global _pending_lane_data

    while True:
        await _lane_save_event.wait()
        _lane_save_event.clear()

        while True:
            elapsed = time.ticks_diff(time.ticks_ms(), _lane_save_requested_at)
            if elapsed >= LANE_SAVE_DELAY_MS:
                break
            await asyncio.sleep_ms(LANE_SAVE_DELAY_MS - elapsed)

        data = _pending_lane_data
        _pending_lane_data = None
        if data is None:
            continue
        try:
            _write_json(LANE_CONFIG_FILE, data)
            print("Lane config saved")
        except Exception as e:
            print("Failed to save lane config:", e)


def load_network_config():
    """Load persisted network configuration from flash.
    Returns a dict with keys dhcp, ip, subnet, gateway, dns,
    or None if no saved config exists."""
    return _read_json(NETWORK_CONFIG_FILE)


def save_network_config(dhcp, ip, subnet, gateway, dns='8.8.8.8'):
    """Persist network configuration to flash as JSON."""
    try:
        data = {
            'dhcp': dhcp,
            'ip': ip,
            'subnet': subnet,
            'gateway': gateway,
            'dns': dns,
        }
        _write_json(NETWORK_CONFIG_FILE, data)
        return True
    except Exception as e:
        print("Failed to save network config:", repr(e))
        sys.print_exception(e)
        return False


def load_node_config():
    """Load the persisted node-wide configuration from flash.
    Returns a dict with key adc_attenuation, or None if no saved config exists."""
    return _read_json(NODE_CONFIG_FILE)


def save_node_config(adc_attenuation):
    """Persist the node-wide configuration to flash as JSON."""
    try:
        _write_json(NODE_CONFIG_FILE, {'adc_attenuation': adc_attenuation})
        return True
    except Exception as e:
        print("Failed to save node config:", repr(e))
        sys.print_exception(e)
        return False
