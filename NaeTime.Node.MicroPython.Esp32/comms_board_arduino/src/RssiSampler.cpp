#include "RssiSampler.h"

#include <Arduino.h>
#include <esp_timer.h>
#include <soc/soc_caps.h>

namespace {

constexpr adc_atten_t ATTENUATIONS[node::ADC_ATTENUATION_COUNT] = {
    ADC_ATTEN_DB_0,
    ADC_ATTEN_DB_2_5,
    ADC_ATTEN_DB_6,
    ADC_ATTEN_DB_12,
};

constexpr uint32_t RESULT_BYTES = SOC_ADC_DIGI_RESULT_BYTES;
constexpr uint32_t FRAME_BYTES = node::ADC_FRAME_CONVERSIONS * RESULT_BYTES;
constexpr uint32_t ADC_MAX_RAW = (1u << SOC_ADC_DIGI_MAX_BITWIDTH) - 1;

// Time between two filtered samples of a continuously sampled lane
constexpr int64_t LANE_PERIOD_US = 1000000LL / node::LANE_SAMPLE_HZ;
// The median's output is the value from (window / 2) samples ago
constexpr int64_t MEDIAN_DELAY_US = (node::RSSI_MEDIAN_WINDOW / 2) * LANE_PERIOD_US;

constexpr UBaseType_t TASK_PRIORITY = configMAX_PRIORITIES - 2;
constexpr uint32_t TASK_STACK = 6144;
constexpr BaseType_t TASK_CORE = 1;
constexpr size_t PEAK_QUEUE_LENGTH = 64;

static_assert(node::ADC_TOTAL_SAMPLE_HZ % (node::MODULE_COUNT * node::ADC_OVERSAMPLE) == 0,
              "ADC_TOTAL_SAMPLE_HZ must divide evenly into modules and oversampling");
static_assert(node::MODULE_COUNT <= SOC_ADC_PATT_LEN_MAX, "Too many modules for one ADC scan pattern");
static_assert(node::ADC_TOTAL_SAMPLE_HZ >= SOC_ADC_SAMPLE_FREQ_THRES_LOW &&
                  node::ADC_TOTAL_SAMPLE_HZ <= SOC_ADC_SAMPLE_FREQ_THRES_HIGH,
              "ADC_TOTAL_SAMPLE_HZ is outside the range this chip supports");
static_assert(FRAME_BYTES % SOC_ADC_DIGI_DATA_BYTES_PER_CONV == 0, "Frame size must be a whole number of conversions");

}  // namespace

RssiSampler::RssiSampler() {
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) {
        enabled_[lane].store(false);
        entry_[lane].store(0xFFFF);
        exit_[lane].store(0xFFFF);
        lastRaw_[lane].store(0);
        inPass_[lane].store(false);
        injectionPending_[lane].store(false);
        simulating_[lane].store(false);
    }
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        moduleChannel_[module] = 0;
        lastRoutedLane_[module] = -1;
    }
    for (int8_t& module : channelToModule_) module = -1;
}

bool RssiSampler::begin(uint8_t attenuation) {
    // Map each module's RSSI pin to its ADC channel. The scan pattern only covers ADC1.
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        adc_unit_t unit;
        adc_channel_t channel;
        if (adc_continuous_io_to_channel(node::RSSI_PINS[module], &unit, &channel) != ESP_OK) {
            log_e("GPIO %d is not an ADC pin", node::RSSI_PINS[module]);
            return false;
        }
        if (unit != ADC_UNIT_1) {
            log_e("GPIO %d is on ADC%d; all RSSI pins must be on ADC1", node::RSSI_PINS[module], int(unit) + 1);
            return false;
        }
        moduleChannel_[module] = uint8_t(channel);
        channelToModule_[channel & 0x0F] = int8_t(module);
    }

    if (!isValidAttenuation(attenuation)) attenuation = node::DEFAULT_ADC_ATTENUATION;
    requestedAttenuation_.store(attenuation);

    peakQueue_ = xQueueCreate(PEAK_QUEUE_LENGTH, sizeof(PeakEvent));
    if (peakQueue_ == nullptr) return false;

    // The ADC is started by the sampling task, not here: adc_continuous_start()
    // takes the ADC unit mutex and adc_continuous_stop() releases it, and a
    // FreeRTOS mutex must be released by the task that took it. Starting here
    // (loop task) and stopping in the sampling task (attenuation change)
    // asserts in xTaskPriorityDisinherit. run() starts it on its first pass
    // because activeAttenuation_ differs from the requested value.
    return xTaskCreatePinnedToCore(taskEntry, "rssi", TASK_STACK, this, TASK_PRIORITY, &task_, TASK_CORE) == pdPASS;
}

bool RssiSampler::startAdc(uint8_t attenuation) {
    adc_continuous_handle_cfg_t handleConfig = {};
    handleConfig.max_store_buf_size = FRAME_BYTES * 8;
    handleConfig.conv_frame_size = FRAME_BYTES;
    // If this task falls behind, drop old data rather than return stale samples
    handleConfig.flags.flush_pool = 1;

    esp_err_t err = adc_continuous_new_handle(&handleConfig, &handle_);
    if (err != ESP_OK) {
        log_e("adc_continuous_new_handle failed: %s", esp_err_to_name(err));
        handle_ = nullptr;
        return false;
    }

    adc_digi_pattern_config_t pattern[node::MODULE_COUNT] = {};
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        pattern[module].atten = ATTENUATIONS[attenuation];
        pattern[module].channel = moduleChannel_[module];
        pattern[module].unit = ADC_UNIT_1;
        pattern[module].bit_width = SOC_ADC_DIGI_MAX_BITWIDTH;
    }

    adc_continuous_config_t config = {};
    config.pattern_num = node::MODULE_COUNT;
    config.adc_pattern = pattern;
    config.sample_freq_hz = node::ADC_TOTAL_SAMPLE_HZ;
    config.conv_mode = ADC_CONV_SINGLE_UNIT_1;
    // Output format is chosen by the driver (TYPE2 on the ESP32-P4: 12-bit data + channel)

    err = adc_continuous_config(handle_, &config);
    if (err != ESP_OK) {
        log_e("adc_continuous_config failed: %s", esp_err_to_name(err));
        adc_continuous_deinit(handle_);
        handle_ = nullptr;
        return false;
    }

    adc_continuous_evt_cbs_t callbacks = {};
    callbacks.on_pool_ovf = onPoolOverflow;
    adc_continuous_register_event_callbacks(handle_, &callbacks, this);

    err = adc_continuous_start(handle_);
    if (err != ESP_OK) {
        log_e("adc_continuous_start failed: %s", esp_err_to_name(err));
        adc_continuous_deinit(handle_);
        handle_ = nullptr;
        return false;
    }

    activeAttenuation_ = attenuation;
    resetLaneStates();
    log_i("ADC continuous mode started: %u Hz total, %u Hz per module, attenuation index %u",
          unsigned(node::ADC_TOTAL_SAMPLE_HZ), unsigned(node::LANE_SAMPLE_HZ), unsigned(attenuation));
    return true;
}

void RssiSampler::stopAdc() {
    if (handle_ == nullptr) return;
    adc_continuous_stop(handle_);
    adc_continuous_deinit(handle_);
    handle_ = nullptr;
    activeAttenuation_ = 0xFF;
}

void RssiSampler::resetLaneStates() {
    for (LaneState& lane : lanes_) {
        lane.oversampleSum = 0;
        lane.oversampleCount = 0;
        lane.active = false;
        // A new attenuation changes every level, so start learning again
        lane.detector.reset();
    }
    for (int8_t& lane : lastRoutedLane_) lane = -1;
}

int RssiSampler::routeLane(const ModuleRoute& route, int64_t timeUs) {
    if (timeUs < route.previousUntilUs) return route.previousLane;
    if (route.lane >= 0 && timeUs >= route.validFromUs) return route.lane;
    return -1;  // detached, or settling after a retune
}

void RssiSampler::attachModule(int module, int lane, int64_t validFromUs, bool shared) {
    if (module < 0 || module >= node::MODULE_COUNT || lane < 0 || lane >= node::LANE_COUNT) return;
    portENTER_CRITICAL(&lock_);
    routes_[module].lane = int8_t(lane);
    routes_[module].validFromUs = validFromUs;
    routes_[module].shared = shared;
    portEXIT_CRITICAL(&lock_);
}

void RssiSampler::detachModule(int module, int64_t atUs) {
    if (module < 0 || module >= node::MODULE_COUNT) return;
    portENTER_CRITICAL(&lock_);
    ModuleRoute& route = routes_[module];
    // Conversions up to atUs still belong to the lane the module was on (or to
    // the lane before it, if this module was detached again before settling)
    if (route.lane >= 0 && atUs > route.validFromUs) {
        route.previousLane = route.lane;
        route.previousUntilUs = atUs;
    }
    route.lane = -1;
    portEXIT_CRITICAL(&lock_);
}

bool IRAM_ATTR RssiSampler::onPoolOverflow(adc_continuous_handle_t, const adc_continuous_evt_data_t*, void* arg) {
    static_cast<RssiSampler*>(arg)->poolOverflows_.fetch_add(1, std::memory_order_relaxed);
    return false;
}

void RssiSampler::taskEntry(void* arg) {
    static_cast<RssiSampler*>(arg)->run();
}

void RssiSampler::run() {
    static uint8_t buffer[FRAME_BYTES] __attribute__((aligned(4)));

    for (;;) {
        const uint8_t wanted = requestedAttenuation_.load();
        if (wanted != activeAttenuation_) {
            stopAdc();
            if (!startAdc(wanted)) {
                vTaskDelay(pdMS_TO_TICKS(1000));
                continue;
            }
        }

        uint32_t bytesRead = 0;
        const esp_err_t err = adc_continuous_read(handle_, buffer, FRAME_BYTES, &bytesRead, 100);
        // This task has a high priority, so it wakes as soon as a frame is ready:
        // the read time is (close to) the time of the last conversion in it.
        const int64_t readTimeUs = esp_timer_get_time();
        if (err != ESP_OK) continue;

        // Routes are copied after the read, so a retune that finished before
        // readTimeUs is already in the copy and every conversion in the frame
        // (all taken before readTimeUs) can be routed by its own time.
        ModuleRoute routes[node::MODULE_COUNT];
        portENTER_CRITICAL(&lock_);
        for (int module = 0; module < node::MODULE_COUNT; ++module) routes[module] = routes_[module];
        portEXIT_CRITICAL(&lock_);

        const uint32_t conversions = bytesRead / RESULT_BYTES;
        for (uint32_t i = 0; i < conversions; ++i) {
            const adc_digi_output_data_t* result =
                reinterpret_cast<const adc_digi_output_data_t*>(&buffer[i * RESULT_BYTES]);
            const uint32_t channel = result->type2.channel;
            if (channel >= 16) continue;
            const int module = channelToModule_[channel];
            if (module < 0) continue;

            const int64_t conversionTimeUs =
                readTimeUs - (int64_t(conversions - 1 - i) * 1000000LL) / node::ADC_TOTAL_SAMPLE_HZ;
            const int lane = routeLane(routes[module], conversionTimeUs);
            if (lane < 0) continue;

            if (lane != lastRoutedLane_[module]) {
                // The module has just moved to this lane: don't average in
                // conversions left over from the lane's previous turn
                lanes_[lane].oversampleSum = 0;
                lanes_[lane].oversampleCount = 0;
                lastRoutedLane_[module] = int8_t(lane);
            }
            lanes_[lane].shared = routes[module].shared;
            processConversion(lane, result->type2.data, conversionTimeUs);
        }

        const uint32_t frameUs = uint32_t(esp_timer_get_time() - readTimeUs);
        portENTER_CRITICAL(&lock_);
        stats_.frames++;
        stats_.busyUs += frameUs;
        if (frameUs > stats_.maxFrameUs) stats_.maxFrameUs = frameUs;
        portEXIT_CRITICAL(&lock_);
    }
}

void RssiSampler::processConversion(int lane, uint32_t raw, int64_t timeUs) {
    // lane is the lane the conversion's module was tuned to when it was taken
    LaneState& state = lanes_[lane];

    if (!enabled_[lane].load(std::memory_order_relaxed)) {
        // Not sampled, same as the MicroPython node; restart cleanly when re-enabled
        state.active = false;
        state.oversampleSum = 0;
        state.oversampleCount = 0;
        state.detector.reset();
        inPass_[lane].store(false, std::memory_order_relaxed);
        return;
    }

    state.oversampleSum += raw;
    if (++state.oversampleCount < node::ADC_OVERSAMPLE) return;

    // Average and scale to 0..65535 (the range of MicroPython's ADC.read_u16)
    uint16_t value = uint16_t((uint64_t(state.oversampleSum) * 65535u) / (uint64_t(ADC_MAX_RAW) * state.oversampleCount));
    state.oversampleSum = 0;
    state.oversampleCount = 0;
    lastRaw_[lane].store(value, std::memory_order_relaxed);

    // Test detection: take over a pending injection, then replay it
    if (injectionPending_[lane].load(std::memory_order_acquire)) {
        state.injection.swap(pendingInjection_[lane]);
        pendingInjection_[lane].clear();
        state.injectionPosition = 0;
        simulating_[lane].store(true);
        injectionPending_[lane].store(false, std::memory_order_release);
    }
    if (state.injectionPosition < state.injection.size()) {
        value = state.injection[state.injectionPosition++];
        if (state.injectionPosition >= state.injection.size()) {
            state.injection.clear();
            state.injectionPosition = 0;
            simulating_[lane].store(false);
        }
    }

    processLaneSample(lane, value, timeUs);
}

void RssiSampler::processLaneSample(int lane, uint16_t value, int64_t timeUs) {
    LaneState& state = lanes_[lane];

    // Start (or switch to) the filter for how this lane is sampled, settled at
    // the current value
    if (!state.active || state.filteredAsShared != state.shared) {
        if (state.shared) {
            state.sharedMedian.fill(value);
            for (int64_t& t : state.sampleTimesUs) t = timeUs;
            state.sampleTimePosition = 0;
        } else {
            state.median.fill(value);
        }
        state.filteredAsShared = state.shared;
        state.active = true;
    }

    // The median's output is the value from (window / 2) samples ago.
    uint16_t rssi;
    uint64_t rssiTimeUs;
    if (state.shared) {
        // Sampled in bursts, so that sample may be from an earlier turn of the
        // module: use the time it was actually taken
        constexpr int WINDOW = node::SHARED_RSSI_MEDIAN_WINDOW;
        rssi = state.sharedMedian.add(value);
        state.sampleTimesUs[state.sampleTimePosition] = timeUs;
        state.sampleTimePosition = (state.sampleTimePosition + 1) % WINDOW;
        const int middle = (state.sampleTimePosition - 1 - WINDOW / 2 + 2 * WINDOW) % WINDOW;
        const int64_t middleTimeUs = state.sampleTimesUs[middle];
        rssiTimeUs = uint64_t(middleTimeUs > 0 ? middleTimeUs : 0);
    } else {
        // Sampled all the time: a fixed delay of (window / 2) sample periods
        rssi = state.median.add(value);
        rssiTimeUs = uint64_t(timeUs > MEDIAN_DELAY_US ? timeUs - MEDIAN_DELAY_US : 0);
    }

    // Pass detection
    const uint16_t manualEntry = entry_[lane].load(std::memory_order_relaxed);
    const uint16_t manualExit = exit_[lane].load(std::memory_order_relaxed);
    const bool simulated = simulating_[lane].load(std::memory_order_relaxed);
    PeakEvent event;
    if (state.detector.addSample(rssi, rssiTimeUs, simulated, state.settings, manualEntry, manualExit, event.result)) {
        if (event.result.verdict == PeakVerdict::Accepted) state.passCount++;
        event.lane = uint8_t(lane);
        event.passCount = state.passCount;
        if (xQueueSend(peakQueue_, &event, 0) != pdTRUE) {
            // Queue full means nothing is draining it; drop the event rather than block sampling
        }
    }
    // Lets RadioManager keep a shared module on this lane until the pass ends
    inPass_[lane].store(state.detector.inPass(), std::memory_order_relaxed);
    const DetectorStatus status = state.detector.status(state.settings, manualEntry, manualExit);

    portENTER_CRITICAL(&lock_);
    LaneShared& shared = shared_[lane];
    shared.status = status;
    if (shared.settingsPending) {
        state.settings = shared.pendingSettings;
        shared.settingsPending = false;
    }
    if (shared.resetPending) {
        state.detector.reset();
        shared.resetPending = false;
    }
    shared.latest = rssi;
    shared.latestTimeUs = rssiTimeUs;
    if (!shared.hasPeak || rssi > shared.peak) {
        shared.peak = rssi;
        shared.peakTimeUs = rssiTimeUs;
        shared.hasPeak = true;
    }
    stats_.laneSamples[lane]++;
    portEXIT_CRITICAL(&lock_);
}

void RssiSampler::setLaneEnabled(int lane, bool enabled) {
    if (lane >= 0 && lane < node::LANE_COUNT) enabled_[lane].store(enabled);
}

void RssiSampler::setEntryThreshold(int lane, uint16_t threshold) {
    if (lane >= 0 && lane < node::LANE_COUNT) entry_[lane].store(threshold);
}

void RssiSampler::setExitThreshold(int lane, uint16_t threshold) {
    if (lane >= 0 && lane < node::LANE_COUNT) exit_[lane].store(threshold);
}

void RssiSampler::setDetectionSettings(int lane, const DetectionSettings& settings) {
    if (lane < 0 || lane >= node::LANE_COUNT) return;
    portENTER_CRITICAL(&lock_);
    shared_[lane].pendingSettings = settings;
    shared_[lane].settingsPending = true;
    portEXIT_CRITICAL(&lock_);
}

void RssiSampler::resetDetection(int lane) {
    if (lane < 0 || lane >= node::LANE_COUNT) return;
    portENTER_CRITICAL(&lock_);
    shared_[lane].resetPending = true;
    portEXIT_CRITICAL(&lock_);
}

DetectorStatus RssiSampler::detectionStatus(int lane) {
    DetectorStatus status = {};
    if (lane < 0 || lane >= node::LANE_COUNT) return status;
    portENTER_CRITICAL(&lock_);
    status = shared_[lane].status;
    portEXIT_CRITICAL(&lock_);
    return status;
}

bool RssiSampler::setAttenuation(uint8_t attenuation) {
    if (!isValidAttenuation(attenuation)) return false;
    requestedAttenuation_.store(attenuation);
    return true;
}

LaneReading RssiSampler::takeReport(int lane) {
    LaneReading reading;
    portENTER_CRITICAL(&lock_);
    LaneShared& shared = shared_[lane];
    if (node::REPORT_PEAK_SINCE_LAST_SEND && shared.hasPeak) {
        reading = {shared.peak, shared.peakTimeUs};
        shared.hasPeak = false;
    } else {
        reading = {shared.latest, shared.latestTimeUs};
    }
    portEXIT_CRITICAL(&lock_);
    return reading;
}

bool RssiSampler::popPeakEvent(PeakEvent& event) {
    return peakQueue_ != nullptr && xQueueReceive(peakQueue_, &event, 0) == pdTRUE;
}

bool RssiSampler::injectRawValues(int lane, std::vector<uint16_t>&& values) {
    if (lane < 0 || lane >= node::LANE_COUNT || isSimulating(lane) || values.empty()) return false;
    pendingInjection_[lane] = std::move(values);
    injectionPending_[lane].store(true, std::memory_order_release);
    return true;
}

SamplerStats RssiSampler::takeStats() {
    SamplerStats result;
    portENTER_CRITICAL(&lock_);
    result = stats_;
    stats_ = {};
    portEXIT_CRITICAL(&lock_);
    result.poolOverflows = poolOverflows_.exchange(0);
    return result;
}
