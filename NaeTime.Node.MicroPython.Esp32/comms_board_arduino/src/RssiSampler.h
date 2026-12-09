#pragma once
// RSSI sampling for the 8 module RSSI pins using the ESP-IDF continuous (DMA) ADC driver.
//
// Each module's conversions are routed to the lane the module is tuned to (see
// attachModule / detachModule). A module that serves several lanes is moved
// from lane to lane by RadioManager; conversions taken while it settles on a
// new frequency are dropped.
//
// Pipeline per lane, run in a dedicated high-priority FreeRTOS task:
//   ADC conversions (5 kHz per module, while the module is on this lane)
//     -> average of ADC_OVERSAMPLE conversions, scaled to 0..65535 (1 kHz)
//     -> optional injected test values (TRIGGER_TEST_DETECTION)
//     -> running median (RSSI_MEDIAN_WINDOW)
//     -> pass detection (PeakDetector: automatic or manual entry/exit levels)
//
// Other tasks talk to it through thread-safe calls only.

#include <stdint.h>

#include <atomic>
#include <vector>

#include <esp_adc/adc_continuous.h>
#include <freertos/FreeRTOS.h>
#include <freertos/queue.h>
#include <freertos/task.h>

#include "MedianFilter.h"
#include "NodeConfig.h"
#include "PeakDetector.h"

// A finished peak: a pass (result.verdict == Accepted) or a rejected peak
struct PeakEvent {
    uint8_t lane;
    uint16_t passCount;  // passes on the lane so far, including this one if it was accepted
    PeakResult result;
};

struct LaneReading {
    uint16_t rssi;
    uint64_t timeUs;
};

struct SamplerStats {
    uint32_t laneSamples[node::LANE_COUNT];  // filtered samples produced per lane
    uint32_t frames;                         // DMA frames processed
    uint64_t busyUs;                         // time spent processing frames
    uint32_t maxFrameUs;                     // longest time to process one frame
    uint32_t poolOverflows;                  // times the driver dropped data
};

class RssiSampler {
public:
    RssiSampler();
    // Starts the sampling task, which owns the ADC (starts, stops and reads it).
    // Lane settings and module routes can be set before or after.
    bool begin(uint8_t attenuation);

    // --- Settings (any task) ---
    void setLaneEnabled(int lane, bool enabled);
    void setEntryThreshold(int lane, uint16_t threshold);
    void setExitThreshold(int lane, uint16_t threshold);
    uint16_t entryThreshold(int lane) const { return entry_[lane].load(); }
    uint16_t exitThreshold(int lane) const { return exit_[lane].load(); }
    // Applied from the lane's next sample
    void setDetectionSettings(int lane, const DetectionSettings& settings);
    // Forgets what the lane's detector has learned (empty level, floor, typical
    // pass height), e.g. after the lane is retuned. Applied from the next sample.
    void resetDetection(int lane);

    // --- Module routing (any task) ---
    // From validFromUs (esp_timer time) on, the module's conversions go to lane.
    // shared: the module is cycled between several lanes, so the lane is only
    // sampled part of the time. Lanes on unshared modules are processed exactly
    // as they were before modules could be shared.
    void attachModule(int module, int lane, int64_t validFromUs, bool shared);
    // From atUs on, the module's conversions are dropped until the next
    // attachModule. Conversions taken before atUs still go to the old lane.
    void detachModule(int module, int64_t atUs);

    static bool isValidAttenuation(uint8_t attenuation) { return attenuation < node::ADC_ATTENUATION_COUNT; }
    // Applied by the sampling task (the ADC is restarted with the new setting)
    bool setAttenuation(uint8_t attenuation);
    uint8_t attenuation() const { return requestedAttenuation_.load(); }

    // --- Readings (any task) ---
    // The value to put in the next NodeStatus for this lane. With
    // REPORT_PEAK_SINCE_LAST_SEND this is the highest filtered value since the
    // previous call, otherwise the latest filtered value.
    LaneReading takeReport(int lane);
    bool popPeakEvent(PeakEvent& event);
    // What the lane's detector sees as of its latest sample
    DetectorStatus detectionStatus(int lane);
    // RSSI has gone above the lane's entry level and not yet back below its exit level
    bool isInPass(int lane) const { return lane >= 0 && lane < node::LANE_COUNT && inPass_[lane].load(); }
    // Latest oversampled value before the median filter (used as the base of a test spike)
    uint16_t lastRawValue(int lane) const { return lastRaw_[lane].load(); }

    // --- Test detection ---
    bool isSimulating(int lane) const { return injectionPending_[lane].load() || simulating_[lane].load(); }
    // Replaces the next values.size() lane samples (before the median) with values.
    bool injectRawValues(int lane, std::vector<uint16_t>&& values);

    SamplerStats takeStats();

private:
    struct LaneState {
        uint32_t oversampleSum = 0;
        uint32_t oversampleCount = 0;
        bool active = false;  // false until the first sample after enable/restart
        // Set from the module route: the lane's module is cycled between several lanes
        bool shared = false;
        // Which filter the lane was last run through; a change refills the other one
        bool filteredAsShared = false;
        // Lanes sampled all the time
        MedianFilter<node::RSSI_MEDIAN_WINDOW> median;
        // Lanes on a shared module, sampled in short bursts. The median's output
        // is timed from when each sample in its window was taken, because the
        // samples aren't evenly spaced
        MedianFilter<node::SHARED_RSSI_MEDIAN_WINDOW> sharedMedian;
        int64_t sampleTimesUs[node::SHARED_RSSI_MEDIAN_WINDOW] = {};
        int sampleTimePosition = 0;
        PeakDetector detector;
        DetectionSettings settings = DetectionSettings::defaults();
        uint16_t passCount = 0;
        std::vector<uint16_t> injection;
        size_t injectionPosition = 0;
    };

    struct LaneShared {
        uint16_t latest = 0;
        uint64_t latestTimeUs = 0;
        bool hasPeak = false;
        uint16_t peak = 0;
        uint64_t peakTimeUs = 0;
        DetectorStatus status = {};
        // Handed to the sampling task at its next sample of the lane
        DetectionSettings pendingSettings = DetectionSettings::defaults();
        bool settingsPending = false;
        bool resetPending = false;
    };

    struct ModuleRoute {
        int8_t lane = -1;  // lane receiving conversions from validFromUs on, -1 for none
        int64_t validFromUs = 0;
        bool shared = false;  // the module is cycled between several lanes
        int8_t previousLane = -1;  // lane that owns conversions taken before previousUntilUs
        int64_t previousUntilUs = 0;
    };

    static void taskEntry(void* arg);
    static bool onPoolOverflow(adc_continuous_handle_t handle, const adc_continuous_evt_data_t* data, void* arg);
    static int routeLane(const ModuleRoute& route, int64_t timeUs);
    void run();
    bool startAdc(uint8_t attenuation);
    void stopAdc();
    void resetLaneStates();
    void processConversion(int lane, uint32_t raw, int64_t timeUs);
    void processLaneSample(int lane, uint16_t value, int64_t timeUs);

    adc_continuous_handle_t handle_ = nullptr;
    uint8_t activeAttenuation_ = 0xFF;
    int8_t channelToModule_[16];
    uint8_t moduleChannel_[node::MODULE_COUNT];

    TaskHandle_t task_ = nullptr;
    QueueHandle_t peakQueue_ = nullptr;
    portMUX_TYPE lock_ = portMUX_INITIALIZER_UNLOCKED;

    // Written by any task under lock_; the sampling task copies them once per frame
    ModuleRoute routes_[node::MODULE_COUNT];
    // Sampling task only: the lane each module last fed, to restart oversampling on a switch
    int8_t lastRoutedLane_[node::MODULE_COUNT];

    LaneState lanes_[node::LANE_COUNT];
    LaneShared shared_[node::LANE_COUNT];

    std::atomic<bool> enabled_[node::LANE_COUNT];
    std::atomic<uint16_t> entry_[node::LANE_COUNT];
    std::atomic<uint16_t> exit_[node::LANE_COUNT];
    std::atomic<uint16_t> lastRaw_[node::LANE_COUNT];
    std::atomic<bool> inPass_[node::LANE_COUNT];  // copy of the detector's inPass() for other tasks
    std::atomic<uint8_t> requestedAttenuation_{node::DEFAULT_ADC_ATTENUATION};

    // Injection hand-off: the caller fills pendingInjection_ and sets the flag;
    // the sampling task takes the vector and clears the flag.
    std::vector<uint16_t> pendingInjection_[node::LANE_COUNT];
    std::atomic<bool> injectionPending_[node::LANE_COUNT];
    std::atomic<bool> simulating_[node::LANE_COUNT];

    // Stats (written by the sampling task, read and reset by takeStats)
    SamplerStats stats_ = {};
    std::atomic<uint32_t> poolOverflows_{0};
};
