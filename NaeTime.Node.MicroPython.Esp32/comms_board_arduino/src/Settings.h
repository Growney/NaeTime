#pragma once
// Persistent settings in NVS (replaces the JSON files written by config.py).
// NVS writes are atomic, so a power cut leaves either the old or new value.

#include <stdint.h>

#include "NodeConfig.h"
#include "PeakDetector.h"

struct LaneSettings {
    bool enabled;
    uint8_t bandId;
    uint16_t frequencyMhz;
    uint16_t entryThreshold;
    uint16_t exitThreshold;
    uint8_t passColour[3];  // r, g, b flashed on the UI board LEDs on a pass
    uint16_t passFlashMs;   // 0 = no flash

    bool flashesOnPass() const { return passFlashMs > 0 && (passColour[0] || passColour[1] || passColour[2]); }
};

struct NetworkSettings {
    bool dhcp;
    uint8_t ip[4];
    uint8_t subnet[4];
    uint8_t gateway[4];
    uint8_t dns[4];
};

namespace settings {

// Defaults match main.py: disabled, band 4, 5658..5917 MHz, thresholds 60000
void defaultLanes(LaneSettings lanes[node::LANE_COUNT]);

bool loadLanes(LaneSettings lanes[node::LANE_COUNT]);
bool saveLanes(const LaneSettings lanes[node::LANE_COUNT]);

// Pass detection settings per lane, stored apart from LaneSettings so saved lanes
// from before automatic detection still load. Invalid saved values are replaced
// with the defaults. Returns false if nothing is saved.
bool loadDetection(DetectionSettings detection[node::LANE_COUNT]);
bool saveDetection(const DetectionSettings detection[node::LANE_COUNT]);

bool loadNetwork(NetworkSettings& network);
bool saveNetwork(const NetworkSettings& network);

bool loadAdcAttenuation(uint8_t& attenuation);
bool saveAdcAttenuation(uint8_t attenuation);

// Lanes per RX5808 module (see ModuleLayout.h). Returns false if nothing valid is saved.
bool loadModuleLanes(uint8_t lanesPerModule[node::MODULE_COUNT]);
bool saveModuleLanes(const uint8_t lanesPerModule[node::MODULE_COUNT]);

// Hostname is stored separately from NetworkSettings so existing saved network
// configs stay valid. out must hold node::MAX_HOSTNAME_LENGTH + 1 bytes.
bool loadHostname(char* out, size_t size);
bool saveHostname(const char* hostname);

// Counts this boot: increments the saved boot count and returns the new value. Returns false if it couldn't be saved.
bool nextBootCount(uint32_t& bootCount);

}  // namespace settings
