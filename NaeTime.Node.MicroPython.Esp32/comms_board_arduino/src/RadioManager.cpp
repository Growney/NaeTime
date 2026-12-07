#include "RadioManager.h"

#include <Arduino.h>
#include <esp_timer.h>

namespace {

constexpr UBaseType_t TASK_PRIORITY = 5;  // above the Arduino loop, below the RSSI sampler
constexpr uint32_t TASK_STACK = 4096;
constexpr BaseType_t TASK_CORE = 0;  // the RSSI sampler has core 1

// How long a shared module stays on each lane
constexpr int64_t DWELL_US = int64_t(node::MULTIPLEX_DWELL_MS) * 1000;
// How long a shared module's RSSI is ignored after a retune
constexpr int64_t SETTLE_US = int64_t(node::MULTIPLEX_SETTLE_MS) * 1000;
// Longest a shared module stays on a lane because a pass is in progress
constexpr int64_t MAX_HOLD_US = int64_t(node::MULTIPLEX_MAX_HOLD_MS) * 1000;
// While holding for a pass, how often to check whether it has ended
constexpr int64_t HOLD_CHECK_US = 2000;

// The RX5808 needs this long between a register write and the next access
constexpr uint32_t REGISTER_GAP_MS = 30;

static_assert(node::MODULE_COUNT == 8, "receivers_ is initialised for 8 modules");

}  // namespace

RadioManager::RadioManager(RssiSampler& sampler)
    : sampler_(sampler),
      receivers_{
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[0]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[1]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[2]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[3]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[4]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[5]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[6]),
          Rx5808(node::RX5808_CLK_PIN, node::RX5808_DATA_PIN, node::RX5808_SELECT_PINS[7]),
      } {}

bool RadioManager::begin() {
    mutex_ = xSemaphoreCreateMutex();
    if (mutex_ == nullptr) return false;

    for (Rx5808& receiver : receivers_) receiver.begin();
    // Give the modules time to power up before the first register access
    delay(1000);

    return xTaskCreatePinnedToCore(taskEntry, "radio", TASK_STACK, this, TASK_PRIORITY, &task_, TASK_CORE) == pdPASS;
}

void RadioManager::applyLayout(const ModuleLayout& layout, const uint16_t frequenciesMhz[node::LANE_COUNT]) {
    xSemaphoreTake(mutex_, portMAX_DELAY);

    layout_ = layout;
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) frequencies_[lane] = frequenciesMhz[lane];
    sharedCount_ = 0;
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        position_[module] = 0;
        holdStartUs_[module] = 0;
        if (layout_.isShared(module)) sharedModules_[sharedCount_++] = uint8_t(module);
    }

    // Lane numbers may now mean different modules, so stop all routing, write
    // every fitted module's first lane, then read them all back after one gap
    // (rather than waiting the gap once per module)
    const int64_t now = esp_timer_get_time();
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        sampler_.detachModule(module, now);
        if (layout_.lanesPerModule[module] == 0) continue;
        receivers_[module].setFrequency(frequencies_[layout_.moduleLanes[module][0]]);
    }
    delay(REGISTER_GAP_MS);

    const int64_t settle = SETTLE_US;
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        const uint8_t laneCount = layout_.lanesPerModule[module];
        if (laneCount == 0) {
            Serial.printf("Module %d: not fitted\n", module);
            continue;
        }

        const int lane = layout_.moduleLanes[module][0];
        const bool success = receivers_[module].confirmFrequency(frequencies_[lane]);
        // A module with one lane is read all the time; a shared one after MULTIPLEX_SETTLE_MS
        const int64_t validFromUs = esp_timer_get_time() + (layout_.isShared(module) ? settle : 0);
        sampler_.attachModule(module, lane, validFromUs, layout_.isShared(module));
        Serial.printf("Module %d: %u lane(s), on lane %d at %u MHz, tuned: %s\n", module, laneCount, lane,
                      frequencies_[lane], success ? "True" : "False");
    }
    // Each shared module runs on its own timer. Their first retunes are spread
    // over one dwell so they don't all use the RX5808 bus at the same moment.
    const int64_t start = esp_timer_get_time();
    for (int i = 0; i < sharedCount_; ++i) {
        nextRetuneUs_[sharedModules_[i]] = start + DWELL_US + (DWELL_US * i) / sharedCount_;
    }
    if (sharedCount_ > 0) {
        Serial.printf("%d shared module(s): %u ms per lane, %u ms settle, hold during a pass up to %u ms\n",
                      sharedCount_, unsigned(node::MULTIPLEX_DWELL_MS), unsigned(settle / 1000),
                      unsigned(node::MULTIPLEX_MAX_HOLD_MS));
    }

    xSemaphoreGive(mutex_);

    // Wake the radio task if it was idle (no shared modules before)
    if (task_ != nullptr) xTaskNotifyGive(task_);
}

bool RadioManager::tuneLane(int lane, uint16_t frequencyMhz) {
    xSemaphoreTake(mutex_, portMAX_DELAY);
    if (!layout_.laneExists(lane)) {
        xSemaphoreGive(mutex_);
        return false;
    }
    frequencies_[lane] = frequencyMhz;
    const int module = layout_.laneModule[lane];
    if (layout_.isShared(module)) {
        // Written by the radio task the next time the module moves to this
        // lane (or straight after a pass on its current lane ends)
        xSemaphoreGive(mutex_);
        return true;
    }

    // A module to itself: write it now, and read it back once the RX5808 allows.
    // The receivers are released while waiting so the shared modules keep cycling.
    receivers_[module].setFrequency(frequencyMhz);
    xSemaphoreGive(mutex_);

    vTaskDelay(pdMS_TO_TICKS(REGISTER_GAP_MS));

    xSemaphoreTake(mutex_, portMAX_DELAY);
    const bool success = receivers_[module].confirmFrequency(frequencyMhz);
    xSemaphoreGive(mutex_);
    return success;
}

uint16_t RadioManager::laneFrequency(int lane) {
    if (lane < 0 || lane >= node::LANE_COUNT) return 0;

    xSemaphoreTake(mutex_, portMAX_DELAY);
    uint16_t frequency = frequencies_[lane];
    if (layout_.laneExists(lane)) {
        const int module = layout_.laneModule[lane];
        // A shared module is on another lane most of the time, so its register
        // only says which lane it happens to be on
        if (!layout_.isShared(module)) frequency = receivers_[module].getStoredFrequency();
    }
    xSemaphoreGive(mutex_);
    return frequency;
}

void RadioManager::retuneLocked(int module, int lane) {
    // RSSI read up to now belongs to the lane the module was on
    sampler_.detachModule(module, esp_timer_get_time());
    receivers_[module].setFrequency(frequencies_[lane]);
    // RSSI from the first SETTLE_US after the retune is ignored; after that the
    // lane is read until the module's next retune
    sampler_.attachModule(module, lane, esp_timer_get_time() + SETTLE_US, true);
}

void RadioManager::taskEntry(void* arg) {
    static_cast<RadioManager*>(arg)->run();
}

void RadioManager::run() {
    for (;;) {
        xSemaphoreTake(mutex_, portMAX_DELAY);
        if (sharedCount_ == 0) {
            // Every module has one lane: nothing to cycle until the layout changes
            xSemaphoreGive(mutex_);
            ulTaskNotifyTake(pdTRUE, portMAX_DELAY);
            continue;
        }

        int64_t nextWakeUs = INT64_MAX;
        for (int i = 0; i < sharedCount_; ++i) {
            const int module = sharedModules_[i];
            const int64_t now = esp_timer_get_time();
            if (now >= nextRetuneUs_[module]) serviceModuleLocked(module, now);
            if (nextRetuneUs_[module] < nextWakeUs) nextWakeUs = nextRetuneUs_[module];
        }
        xSemaphoreGive(mutex_);

        const int64_t waitUs = nextWakeUs - esp_timer_get_time();
        if (waitUs > 0) {
            const TickType_t ticks = pdMS_TO_TICKS(uint32_t((waitUs + 999) / 1000));
            // A layout change wakes the task early so it picks up the new modules straight away
            ulTaskNotifyTake(pdTRUE, ticks > 0 ? ticks : 1);
        }
    }
}

void RadioManager::serviceModuleLocked(int module, int64_t now) {
    const int lane = layout_.moduleLanes[module][position_[module]];

    // A pass is in progress on the current lane: stay on it until the pass
    // ends, so the whole pass is read at the full rate, but not past the hold limit
    if (sampler_.isInPass(lane)) {
        if (holdStartUs_[module] == 0) holdStartUs_[module] = now;
        if (now - holdStartUs_[module] < MAX_HOLD_US) {
            nextRetuneUs_[module] = now + HOLD_CHECK_US;
            return;
        }
        Serial.printf("Module %d: lane %d still in a pass after %u ms, moving on\n", module, lane,
                      unsigned(node::MULTIPLEX_MAX_HOLD_MS));
    }
    holdStartUs_[module] = 0;

    position_[module] = uint8_t((position_[module] + 1) % layout_.lanesPerModule[module]);
    retuneLocked(module, layout_.moduleLanes[module][position_[module]]);
    nextRetuneUs_[module] = esp_timer_get_time() + DWELL_US;
}
