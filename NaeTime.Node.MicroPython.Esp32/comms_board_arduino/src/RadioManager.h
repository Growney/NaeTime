#pragma once
// Owns the RX5808 receivers and keeps them tuned to their lanes.
//
// A module with one lane stays on that lane's frequency and is read all the
// time. Each module with several lanes runs on its own timer: it stays on a
// lane for MULTIPLEX_DWELL_MS, then moves to its next lane, unless a pass is in
// progress on the lane, in which case it stays until the pass ends (at most
// MULTIPLEX_MAX_HOLD_MS). RssiSampler is told which lane each module is on, and
// ignores a shared module's RSSI for MULTIPLEX_SETTLE_MS after each retune.
//
// The receivers share their clock and data pins, so every register access
// (from the radio task or a command) is made under one mutex.

#include <stdint.h>

#include <freertos/FreeRTOS.h>
#include <freertos/semphr.h>
#include <freertos/task.h>

#include "ModuleLayout.h"
#include "NodeConfig.h"
#include "RssiSampler.h"
#include "Rx5808.h"

class RadioManager {
public:
    explicit RadioManager(RssiSampler& sampler);

    // Sets up the receiver pins and starts the radio task.
    bool begin();

    // Tunes every fitted module to its first lane and starts cycling the modules
    // that have several lanes. Blocks for about 30 ms.
    void applyLayout(const ModuleLayout& layout, const uint16_t frequenciesMhz[node::LANE_COUNT]);

    // A lane with a module to itself is tuned now and read back (about 30 ms);
    // returns whether the module took the frequency. A lane on a shared module
    // gets the frequency the next time its module moves to it. Returns false if
    // the lane doesn't exist in the current layout.
    bool tuneLane(int lane, uint16_t frequencyMhz);

    // The frequency the lane is tuned to: read from the receiver for a lane with
    // a module to itself, otherwise the frequency the lane is cycled to.
    uint16_t laneFrequency(int lane);

private:
    static void taskEntry(void* arg);
    void run();
    // Moves a shared module to a lane. The mutex must be held.
    void retuneLocked(int module, int lane);
    // A shared module's dwell has ended: hold it if its lane is in a pass,
    // otherwise move it to its next lane. The mutex must be held.
    void serviceModuleLocked(int module, int64_t now);

    RssiSampler& sampler_;
    Rx5808 receivers_[node::MODULE_COUNT];

    SemaphoreHandle_t mutex_ = nullptr;
    TaskHandle_t task_ = nullptr;

    // Guarded by mutex_
    ModuleLayout layout_;
    uint16_t frequencies_[node::LANE_COUNT] = {};
    uint8_t position_[node::MODULE_COUNT] = {};        // index in layout_.moduleLanes of the lane each module is on
    uint8_t sharedModules_[node::MODULE_COUNT] = {};   // modules with more than one lane, in socket order
    int sharedCount_ = 0;
    int64_t nextRetuneUs_[node::MODULE_COUNT] = {};  // when each shared module's dwell (or hold check) ends
    int64_t holdStartUs_[node::MODULE_COUNT] = {};   // when the module started holding for a pass, 0 if not
};
