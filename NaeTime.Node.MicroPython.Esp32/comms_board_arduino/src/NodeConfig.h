#pragma once
// Pins, timing and tuning constants for the comms board.
// Pin assignments match comms_board/main.py.

#include <stddef.h>
#include <stdint.h>

namespace node {

// RX5808 module sockets on the board. Each socket has its own RSSI pin and select pin.
constexpr int MODULE_COUNT = 8;

// Most lanes a node can have. The protocol carries lane masks in one byte, so
// this can't go above 8. A module can serve several lanes (see ModuleLayout.h),
// so a board with fewer modules fitted can still have up to 8 lanes.
constexpr int LANE_COUNT = 8;

// --- RSSI inputs (ADC1 on the ESP32-P4), in module order ----------------------
constexpr int RSSI_PINS[MODULE_COUNT] = {19, 18, 17, 16, 20, 21, 22, 23};

// --- RX5808 receivers: shared clock/data, one select pin per module -----------
constexpr int RX5808_CLK_PIN = 15;
constexpr int RX5808_DATA_PIN = 3;
constexpr int RX5808_SELECT_PINS[MODULE_COUNT] = {14, 6, 5, 4, 26, 27, 32, 33};

// --- Modules with more than one lane -------------------------------------------
// A module with several lanes ("shared module") is retuned from lane to lane.
// Modules with one lane are never retuned and are sampled all the time, so a
// board with every module fitted and one lane each runs at full resolution.
//
// The ADC reads every module all the time, so each shared module runs on its
// own timer: it stays on a lane for MULTIPLEX_DWELL_MS, then moves to its next
// lane. RSSI from the first MULTIPLEX_SETTLE_MS after each retune is ignored
// while the receiver settles on the new frequency; after that the lane is read
// until the module moves on.
//   with 2 lanes on a module: each lane is read for (DWELL - SETTLE) ms out of every 2 * DWELL ms
// A longer dwell gives more samples per visit but leaves each lane unread for
// longer. DWELL must be at least 30 ms, the gap the RX5808 needs between
// register writes.
//
// Hold during a pass: if the module's current lane is in a pass (RSSI has gone
// above the entry threshold and not yet below the exit threshold) when its
// dwell ends, the module stays on that lane until the pass ends, so the whole
// pass is read at the full rate and its peak is timed as accurately as on a
// module of its own. The module's other lanes aren't read meanwhile. A hold
// lasts at most MULTIPLEX_MAX_HOLD_MS, so a lane stuck above its exit
// threshold (a quad parked by the gate, or thresholds set too low) can't
// stop the module's other lanes being read.
//
// SETTLE is 0 for testing: the datasheet gives no settle time. RotorHazard
// waits 35 ms after a retune before reading RSSI. If a shared lane shows a
// spike or a false pass just after its module switches to it (often the other
// lane's signal still showing), raise SETTLE.
constexpr uint32_t MULTIPLEX_DWELL_MS = 60;
constexpr uint32_t MULTIPLEX_SETTLE_MS = 0;
constexpr uint32_t MULTIPLEX_MAX_HOLD_MS = 1000;
static_assert(MULTIPLEX_DWELL_MS >= 30, "The RX5808 needs 30 ms between register writes");
static_assert(MULTIPLEX_SETTLE_MS < MULTIPLEX_DWELL_MS, "Settle time must leave time to read");

// LDO channel 4 powers the RF modules (esp32.LDO(4, 3300) in MicroPython)
constexpr int RF_LDO_CHANNEL = 4;
constexpr int RF_LDO_MILLIVOLTS = 3300;

// --- UI board UART ------------------------------------------------------------
constexpr int UI_UART_TX_PIN = 47;
constexpr int UI_UART_RX_PIN = 48;
constexpr uint32_t UI_UART_BAUD = 115200;

// --- Ethernet (IP101 PHY, RMII, external 50 MHz reference clock in) -----------
constexpr int ETH_PHY_ADDRESS = 1;
constexpr int ETH_MDC_PIN = 31;
constexpr int ETH_MDIO_PIN = 52;
constexpr int ETH_RESET_PIN = 51;
constexpr int ETH_REF_CLK_PIN = 50;

constexpr uint16_t TCP_PORT = 5005;

// Default static address used when nothing is saved (same as MicroPython)
constexpr uint8_t DEFAULT_IP[4] = {192, 168, 1, 4};
constexpr uint8_t DEFAULT_SUBNET[4] = {255, 255, 255, 0};
constexpr uint8_t DEFAULT_GATEWAY[4] = {192, 168, 1, 1};
constexpr uint8_t DEFAULT_DNS[4] = {8, 8, 8, 8};

// Hostname sent to DHCP and advertised over mDNS (<hostname>.local), so the
// server can connect by name instead of IP. The default is this prefix plus the
// last 2 bytes of the Ethernet MAC in hex (e.g. naetimenode-a1b2), so every
// node gets a different name. Letters, digits and '-' only.
constexpr const char* HOSTNAME_PREFIX = "naetimenode-";
constexpr size_t MAX_HOSTNAME_LENGTH = 24;  // the UI board menu edits up to this many characters

// --- RSSI sampling --------------------------------------------------------------
// The ADC runs in continuous (DMA) mode, scanning all 8 RSSI pins in a loop.
// ADC_TOTAL_SAMPLE_HZ is the total conversion rate across all 8 channels.
//   per-channel raw rate = ADC_TOTAL_SAMPLE_HZ / MODULE_COUNT     (5 kHz)
//   per-lane sample rate = per-channel raw rate / ADC_OVERSAMPLE   (1 kHz)
// Each lane sample is the average of ADC_OVERSAMPLE raw conversions, which
// lowers ADC noise. RotorHazard samples at about 1 kHz. A lane that shares
// its module only gets samples while the module is tuned to it.
constexpr uint32_t ADC_TOTAL_SAMPLE_HZ = 40000;
constexpr uint32_t ADC_OVERSAMPLE = 5;
constexpr uint32_t LANE_SAMPLE_HZ = ADC_TOTAL_SAMPLE_HZ / MODULE_COUNT / ADC_OVERSAMPLE;

// Conversions per DMA frame. Smaller frames mean lower latency between a
// conversion and its timestamp; 64 conversions = 1.6 ms at 40 kHz.
constexpr uint32_t ADC_FRAME_CONVERSIONS = 64;

// Running median applied to each lane after oversampling (must be odd, <= 255).
// At 1 kHz, 31 samples = 31 ms. It removes spikes and noise but keeps the
// plateau of a pass. RotorHazard uses 255 at 1 kHz; raise this if the
// baseline is still noisy. Pass timestamps are corrected for the median's
// delay of (window / 2) samples.
constexpr int RSSI_MEDIAN_WINDOW = 31;

// Running median for lanes on a shared module (one cycled between several
// lanes), which are read in bursts: one burst of up to (MULTIPLEX_DWELL_MS -
// MULTIPLEX_SETTLE_MS) samples each time the module comes back to the lane
// (about 60 with the defaults). A pass has to hold more than half of the median
// window above the entry threshold, so keep this well below the samples in one
// burst so a pass is noticed within a burst, after which the module holds on
// the lane. These lanes' pass times use the time each sample was taken, as the
// samples aren't evenly spaced (must be odd, <= 255).
constexpr int SHARED_RSSI_MEDIAN_WINDOW = 15;

// When true, each NodeStatus reports the highest filtered RSSI seen since the
// previous NodeStatus (and its timestamp), so peaks are never lost between
// sends. When false, it reports the latest value, like the MicroPython node.
constexpr bool REPORT_PEAK_SINCE_LAST_SEND = true;

// --- Pass detection (PeakDetector) ----------------------------------------------
// The per-lane settings (automatic or manual thresholds, percentages, margins)
// come from the server and are saved in NVS; these are their defaults and the
// fixed time constants behind them. See PeakDetector.h for how they are used.
//
// Tuned on a bench recording (drone powered next to the timer, then moved over
// it five times) replayed through a copy of PeakDetector: these give exactly the
// five passes, with the power up rejected as too long, and keep doing so with
// any one value a step either way. Its signal also showed on the other lanes
// (crosstalk) at up to ~14000 above their floor, which these settings don't
// filter out: that would need a lane's peak compared with the others'.
constexpr uint8_t DEFAULT_DETECTION_AUTOMATIC = 1;
constexpr uint8_t DEFAULT_ENTRY_PERCENT = 65;     // of a typical pass height above the floor
constexpr uint8_t DEFAULT_EXIT_PERCENT = 40;      // of the way from the peak back down to the floor
constexpr uint8_t DEFAULT_ACCEPT_PERCENT = 50;    // of a typical pass height
constexpr uint8_t DEFAULT_TIMING_PERCENT = 10;    // of the pass height below the peak
constexpr uint16_t DEFAULT_MIN_PEAK_HEIGHT = 5000;
constexpr uint16_t DEFAULT_POWERED_MARGIN = 1000;
constexpr uint16_t DEFAULT_FLYING_MOVEMENT = 400;
constexpr uint16_t DEFAULT_MERGE_MS = 250;

// Smoothed level the movement is measured around
constexpr uint32_t DETECTION_LEVEL_TAU_MS = 300;
// Movement (average distance of RSSI from the smoothed level)
constexpr uint32_t DETECTION_MOVEMENT_TAU_MS = 1000;
// Noise: the same measure, averaged over longer and only while the drone isn't flying
constexpr uint32_t DETECTION_NOISE_TAU_MS = 5000;
// The floor drops quickly and rises slowly, so a pass barely moves it
constexpr uint32_t DETECTION_FLOOR_DOWN_TAU_MS = 100;
constexpr uint32_t DETECTION_FLOOR_UP_TAU_MS = 3000;
// A pass must rise at least this many times the noise above the floor
constexpr uint32_t DETECTION_NOISE_FACTOR = 6;
// Movement must be at least this many times the noise to count as flying
constexpr uint32_t DETECTION_FLYING_NOISE_FACTOR = 3;
// Once seen flying, the lane stays "flying" this long after movement stops
constexpr uint32_t DETECTION_FLYING_HOLD_MS = 3000;
// ... and this long after an accepted pass
constexpr uint32_t DETECTION_PASS_FLYING_HOLD_MS = 5000;
// A pass still going after this long is a drone parked by the gate: it is
// dropped and the floor jumps to the current level
constexpr uint32_t DETECTION_MAX_PASS_MS = 4000;
// Typical pass height = median of this many recent accepted passes
constexpr int DETECTION_TYPICAL_PASSES = 5;
// This many peaks in a row that were big enough but well below typical (the
// pilot turned their VTX power down, say) and the node starts learning again
constexpr uint8_t DETECTION_RESET_AFTER_REJECTS = 3;
// Samples kept per pass for timing. A longer pass keeps every 2nd, 4th, ... sample.
constexpr int DETECTION_PASS_BUFFER = 512;

// ADC attenuation index sent over the protocol: 0 = 0 dB, 1 = 2.5 dB, 2 = 6 dB, 3 = 12 dB
constexpr uint8_t ADC_ATTENUATION_COUNT = 4;
constexpr uint8_t DEFAULT_ADC_ATTENUATION = 3;

// --- Comms ---------------------------------------------------------------------
constexpr uint32_t DEFAULT_TRANSMIT_DELAY_MS = 100;  // NodeStatus every 100 ms (10 Hz)
constexpr uint32_t LANE_SAVE_DELAY_MS = 2000;        // debounce lane config writes
constexpr uint32_t STATS_PRINT_INTERVAL_MS = 5000;

// Print every byte sent/received on the UI UART (the MicroPython node did this)
constexpr bool DEBUG_UART_BYTES = false;

// --- UI LEDs -------------------------------------------------------------------
constexpr uint8_t LED_YELLOW[3] = {255, 160, 0};
constexpr uint8_t LED_GREEN[3] = {0, 255, 0};
constexpr uint32_t LED_CONNECTED_DURATION_MS = 3000;
constexpr uint32_t LED_WAITING_RESEND_MS = 5000;
constexpr uint32_t LED_LOOP_INTERVAL_MS = 200;

// --- Test detection spike (TRIGGER_TEST_DETECTION) -----------------------------
constexpr uint32_t ADC_MAX = 65535;
constexpr uint32_t TEST_SPIKE_MARGIN = 3000;
constexpr uint32_t TEST_SPIKE_RISE_MS = 300;
constexpr uint32_t TEST_SPIKE_HOLD_MS = 200;
constexpr uint32_t TEST_SPIKE_FALL_MS = 300;
constexpr uint32_t TEST_SPIKE_TAIL_MS = 200;

}  // namespace node
