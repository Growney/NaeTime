#pragma once
// Which lanes each RX5808 module serves.
//
// Each module socket is set to 0 (not fitted) or more lanes. Lane numbers are
// handed out round robin over the fitted modules: one lane per module in
// socket order, then a second lane for each module that has two or more, and
// so on. For example:
//   4 modules with 2 lanes each (sockets 0-3): socket 0 = lanes 0, 4
//                                              socket 1 = lanes 1, 5 ...
//   sockets 0, 1, 4, 5 fitted, 1 lane each:    socket 0 = lane 0, socket 1 = lane 1,
//                                              socket 4 = lane 2, socket 5 = lane 3
// A module with several lanes cycles through them in that order.

#include <stdint.h>

#include "NodeConfig.h"

struct ModuleLayout {
    uint8_t lanesPerModule[node::MODULE_COUNT] = {};

    // Derived by build()
    uint8_t laneCount = 0;
    int8_t laneModule[node::LANE_COUNT] = {};                      // module serving each lane, -1 if the lane doesn't exist
    uint8_t moduleLanes[node::MODULE_COUNT][node::LANE_COUNT] = {};  // lanes of each module, in the order it cycles them

    // At least one lane, at most LANE_COUNT in total
    static bool isValid(const uint8_t lanesPerModule[node::MODULE_COUNT]) {
        int total = 0;
        for (int m = 0; m < node::MODULE_COUNT; ++m) total += lanesPerModule[m];
        return total >= 1 && total <= node::LANE_COUNT;
    }

    static ModuleLayout build(const uint8_t lanesPerModule[node::MODULE_COUNT]) {
        ModuleLayout layout;
        for (int m = 0; m < node::MODULE_COUNT; ++m) layout.lanesPerModule[m] = lanesPerModule[m];
        for (int lane = 0; lane < node::LANE_COUNT; ++lane) layout.laneModule[lane] = -1;

        int lane = 0;
        for (int round = 0; round < node::LANE_COUNT && lane < node::LANE_COUNT; ++round) {
            for (int m = 0; m < node::MODULE_COUNT && lane < node::LANE_COUNT; ++m) {
                if (layout.lanesPerModule[m] <= round) continue;
                layout.moduleLanes[m][round] = uint8_t(lane);
                layout.laneModule[lane] = int8_t(m);
                ++lane;
            }
        }
        layout.laneCount = uint8_t(lane);
        return layout;
    }

    // One lane on every module: lane n is module n (the layout before modules could be shared)
    static ModuleLayout defaults() {
        uint8_t lanes[node::MODULE_COUNT];
        for (uint8_t& n : lanes) n = 1;
        return build(lanes);
    }

    bool laneExists(int lane) const { return lane >= 0 && lane < laneCount; }
    bool isShared(int module) const { return lanesPerModule[module] > 1; }
};
