# comms_board_arduino

Arduino (C++) port of `../comms_board` (MicroPython) for the ESP32-P4 comms board.

The UI board UART protocol is unchanged. The TCP protocol (port 5005) is the
MicroPython one plus clock synchronisation (see "Clock and timing"): every
`NODE_STATUS` and `LANE_PASS_EVENT` carries a boot id, so the current server
only works with this firmware.

## What's different from the MicroPython node

| | MicroPython | This port |
|---|---|---|
| RSSI sampling | `read_u16()` in an asyncio loop, ~9 Hz per lane by default | ESP-IDF continuous (DMA) ADC, all 8 pins scanned by hardware at 40 kHz |
| Per-lane rate | `polling_delay_ms` | 1 kHz (5 conversions averaged per sample) |
| Filter | first-order low-pass (alpha was ~0.99 at 100 ms, i.e. no filtering) | 31-sample running median, like RotorHazard's (which uses 255) |
| NodeStatus RSSI | latest value at send time | highest value since the previous NodeStatus, so peaks are never missed |
| Timestamps | separate µs counters in each asyncio loop | `esp_timer` (µs since boot) for every value; pass times corrected for the median delay |
| Packet parsing | packets after the first in one TCP read were dropped | every packet is handled |
| Settings | JSON files on the filesystem | NVS (`Preferences`): saved MicroPython settings are **not** carried over |
| `CONFIGURE_NODE` polling rate | sets the poll delay | ignored (logged); the ADC hardware sets the rate |
| Hostname | fixed `naetime-node` | configurable in the UI board's Network menu, default `naetimenode-xxxx` (last 2 MAC bytes), advertised over mDNS |
| Clock | `ticks_us()`, which wraps every 2^30 µs (about 18 minutes) | `esp_timer` (64-bit, never wraps), with a boot id and `TIME_SYNC` so the server can synchronise it |

## Clock and timing

Every time the node sends is `esp_timer` (µs since boot, 64-bit, so it never
wraps). The server maps it onto its own clock so passes on different nodes (the
two ends of a split) can be compared; laps on one node are timed on its own
clock.

- **Boot id**: a 32-bit id chosen at boot (`esp_random()` mixed with a boot count
  saved in NVS, so it's different every boot even with little entropy). It's
  printed at boot and sent with every clock time, so the server never compares
  times from before and after a restart.
- **`TIME_SYNC` (0x0E)**: payload `sequence(4)`. Answered straight away with
  `RESPONSE`: `TIME_SYNC(1) sequence(4) boot_id(4) received_us(8) sent_us(8)`.
  The server sends a few a second and keeps the quickest round trip in each
  2 second window, which pins the clock to within half a round trip (well under
  a millisecond on a wired network).
- `NODE_STATUS`: `current_us(8) boot_id(4) lane_count(1) enabled_mask(1)`, then
  for each enabled lane `lane(1) read_us(8) rssi(2)`. `current_us` is taken as
  the status is sent, so it's also used as a one way sample.
- `LANE_PASS_EVENT`: `lane(1) pass_count(2) start_us(8) end_us(8) boot_id(4)
  pass_us(8) peak_us(8) peak(2) floor(2) typical(2)`. `pass_us` is the pass time
  (see Pass detection); servers that predate it read up to `boot_id` and use the
  middle of `start_us` and `end_us`.

The server's Hardware page shows each timer's synchronisation and recent passes.
To check two nodes agree, tune a lane on each to the same frequency and fly
through a gate both can see: each pass shows on both, with the gap between them.

## Hostname

The node sends its hostname to the DHCP server and advertises `<hostname>.local`
over mDNS (with a `_naetime._tcp` service on port 5005), so the server can be
given the name instead of an IP address. The default is `naetimenode-` plus the
last 2 bytes of the Ethernet MAC (printed at boot), so each node gets its own name.

The hostname is changed in the UI board's Network menu and saved in NVS. It is
carried at the end of the UART network packets:

- `NETWORK_STATUS` response: `... gateway(4) hostname_length(1) hostname(n)`
- `CONFIGURE_NETWORK`: `dhcp(1) ip(4) subnet(4) gateway(4) [hostname_length(1) hostname(n)]`;
  without the hostname part the current hostname is kept.

Names are 1-24 characters of `a-z`, `0-9` and `-`, not starting or ending with `-`.

RSSI values are still scaled to 0..65535 like `read_u16()`, so existing entry/exit
thresholds should still be in the right range. Continuous mode is calibrated
slightly differently from one-shot reads, so check them on the first run.

Every 5 seconds the serial monitor prints the sampler stats: per-lane sample rate,
DMA frames processed, CPU busy %, the longest frame time and any dropped data
(`overflows`).

## Pass detection

Each lane runs a `PeakDetector` (`src/PeakDetector.*`) on its filtered RSSI. It
learns, per lane:

- **empty**: RSSI with nothing on the frequency (the lowest the floor has been)
- **floor**: the background level, which drops quickly and rises slowly, so a pass barely moves it
- **noise** and **movement**: how much RSSI jitters while steady, and over the last second
- **typical**: the median height above the floor of the last 5 passes ("learning" until there is one)

and from those what is on the lane: **empty**, **drone powered** (floor more than
the powered margin above empty), **flying** (a best guess: movement above the
flying level, or a pass in the last few seconds) or **passing**.

In **automatic** mode (the default) a pass starts when RSSI rises `entry %` of a
typical pass (or the minimum peak height, while learning) above the floor, and
ends when it falls `exit %` of the way back from its peak. In both modes a pass
only ends once RSSI is also below the level it started at: until then the drone
hasn't left the gate, so a fade while it's still over the gate can't end the pass
and start another (two detections for one pass). A dip shorter than the merge
time doesn't end it either, so two peaks either side of the antenna's null over
the gate are one pass. A finished peak counts only if it is at least the minimum
peak height and `accept %` of typical; otherwise it is sent as
`LANE_PEAK_REJECTED` with the reason. Three big-enough peaks in a row below
`accept %` (the pilot turned their VTX down, say) and the lane starts learning
again. **Manual** mode uses the entry and exit thresholds as set and counts every
peak.

The pass time (both modes) is the middle of the time RSSI was within `timing %`
of the pass height below its peak: both sides are measured at the same level, so
it doesn't drift after the gate when the entry and exit levels differ.

Anything above the entry level for 4 s is dropped as `too long` (a drone parked
by the gate) and becomes the new floor. A lane forgets what it learned when it is
retuned, the module layout or ADC attenuation changes, or the server sends
`RESET_LANE_DETECTION`.

The settings are per lane, set by the server and saved in NVS:

- `CONFIGURE_LANE_DETECTION` / `REQUEST_LANE_DETECTION`: `lane(1) automatic(1) entry_percent(1) exit_percent(1)
  accept_percent(1) timing_percent(1) min_peak_height(2) powered_margin(2) flying_movement(2) merge_ms(2)`
- `LANE_DETECTION_STATUS`, sent with every `NODE_STATUS`: `current_us(8) boot_id(4) lane_count(1)`, then for each enabled lane
  `lane(1) activity(1) flags(1) empty(2) floor(2) noise(2) movement(2) typical(2) entry(2) exit(2) peak(2)`

The defaults and time constants are in `src/NodeConfig.h`: entry 65%, exit 40%,
accept 50%, timing 10%, minimum peak height 5000, powered margin 1000, flying
movement 400, merge 250 ms. They were tuned on one bench recording (a drone
powered next to the timer, then moved over it five times) replayed through a
copy of the detector, so check them against the numbers the track tuner shows on
a real track. Settings already saved on a node are kept: use Defaults then Apply
in the tuner to move a lane to them.

## Modules and lanes

Not every board has all 8 RX5808 modules fitted, so each module socket is set to
0 (not fitted) or more lanes in the UI board's **Radio > Module Lanes** menu
(saved in NVS; the default is one lane per module). The node has up to 8 lanes in total.

Lane numbers are handed out round robin over the fitted modules: one lane per
module in socket order, then a second lane for each module with two or more, and
so on (`src/ModuleLayout.h`). With 4 modules of 2 lanes, module 0 has lanes 0
and 4 and module 1 has lanes 1 and 5. With sockets 0, 1, 4 and 5 fitted (1 lane
each), they are lanes 0-3.

Modules with one lane are never retuned and are read all the time, so a board
with every module fitted runs at full resolution.

A module with several lanes is retuned from lane to lane by the radio task
(`src/RadioManager.*`). The ADC reads every module all the time, so each shared
module runs on its own timer: it stays on a lane for `MULTIPLEX_DWELL_MS` (60 ms),
then moves to its next lane. A shared lane is read for the whole time its module
is on it, apart from the first `MULTIPLEX_SETTLE_MS` after a retune. With 2 lanes
on a module and no settle time, each lane gets about 60 samples every 120 ms
(about 500 per second) and is not read for 60 ms in between.

If a pass is in progress on the current lane when the dwell ends (RSSI above the
entry threshold and not yet below the exit threshold), the module stays on that
lane until the pass ends, so the pass is read at the full 1 kHz and timed as
accurately as on a module of its own. The module's other lanes aren't read
meanwhile, so two pilots on the same module crossing at the same moment can't
both be timed accurately. A hold lasts at most `MULTIPLEX_MAX_HOLD_MS` (1 s), so a
lane stuck above its exit threshold can't block the others. A pass shorter than
the time a lane goes unread can still be missed if it falls entirely in that gap.

`MULTIPLEX_SETTLE_MS` is 0 for now: the RTC6715 datasheet gives no settle time,
and RotorHazard waits 35 ms after a retune before reading RSSI. If a shared lane
shows spikes or false passes right after its module switches to it, raise it.

The server reads the layout with `REQUEST_MODULE_CONFIGURATION` (0x0C) when it
connects and updates the node's lane count. Changing the layout
(`CONFIGURE_MODULE_LANES`, 0x0D) drops the server's connection so it
reconnects and reads the new lanes.

## Tuning (src/NodeConfig.h)

- `ADC_TOTAL_SAMPLE_HZ`, `ADC_OVERSAMPLE`: raw ADC rate and how many conversions are averaged per lane sample.
- `RSSI_MEDIAN_WINDOW`: median length in lane samples (odd, up to 255). Raise it if the baseline is noisy.
- `SHARED_RSSI_MEDIAN_WINDOW`: median length for lanes on a shared module (default 15). These lanes are read in
  bursts (about 60 samples per visit with the defaults), so keep it well below the samples in one burst.
- `MULTIPLEX_DWELL_MS`, `MULTIPLEX_SETTLE_MS`, `MULTIPLEX_MAX_HOLD_MS`: shared-module timing (see "Modules and lanes").
- `REPORT_PEAK_SINCE_LAST_SEND`: set to `false` for the old "latest value" behaviour.
- `DEBUG_UART_BYTES`: print every UART byte, as the MicroPython node did.

## Building

Needs **PlatformIO Core 6.2+** (`pio upgrade`). The project uses the
[pioarduino](https://github.com/pioarduino/platform-espressif32) platform, because
the official espressif32 platform does not support the ESP32-P4 or Arduino core 3.x.

```
pio run                 # build
pio run -t upload       # flash
pio device monitor      # serial output
```

This is an Arduino-only build (`framework = arduino`): ESP-IDF comes precompiled
with the Arduino core, and the code calls its APIs (continuous ADC, LDO,
`esp_timer`) directly. Only the Arduino core and `src/` are compiled.

The precompiled ESP-IDF does not enable `CONFIG_ADC_CONTINUOUS_ISR_IRAM_SAFE`, so
while settings are written to flash (a few ms, at most once per 2 s after a
settings change) a few ADC samples can be dropped. They show up as `overflows`
in the stats line; normal running is unaffected.

### Chip revision

`platformio.ini` has two environments. Use the one that matches the chip (the
first boot line shows the ROM, e.g. `ESP-ROM:esp32p4-eco2-...` is pre-rev-3):

- `comms_board`: ESP32-P4 before revision 3.0 (eco0..eco2, v0.x/v1.x).
- `comms_board_r3`: revision 3.0 and later.

Flashing the wrong one crashes at boot with `Guru Meditation Error ... Illegal
instruction` right after `entry 0x...`.

## Layout

| File | Port of |
|---|---|
| `src/main.cpp` | `main.py`: setup, command handling, NodeStatus/pass sending, UI LEDs |
| `src/RssiSampler.*`, `src/MedianFilter.h` | `devices/rssi.py`, `devices/filters.py`, the RSSI loop |
| `src/PeakDetector.*` | `PeakDetector` in `devices/rssi.py`, rewritten (see Pass detection) |
| `src/Rx5808.*` | `devices/rx5808.py` |
| `src/Protocol.*` | framing, escaping and CRC from `comms.py` |
| `src/Transport.*` | `TCPServerSocketRadio` and `UARTRadio` from `comms.py` |
| `src/Settings.*` | `config.py` |
| `src/NodeConfig.h` | pins and constants |
