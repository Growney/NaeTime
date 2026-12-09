#include "Settings.h"

#include <Preferences.h>
#include <string.h>

#include "ModuleLayout.h"

namespace settings {

namespace {

constexpr const char* NAMESPACE = "naetime";
constexpr const char* KEY_LANES = "lanes";
constexpr const char* KEY_NETWORK = "network";
constexpr const char* KEY_ATTENUATION = "adc_atten";
constexpr const char* KEY_HOSTNAME = "hostname";
constexpr const char* KEY_MODULE_LANES = "module_lanes";
constexpr const char* KEY_BOOT_COUNT = "boot_count";
constexpr const char* KEY_DETECTION = "lane_detect";

// Bump when LaneSettings or NetworkSettings change layout so old blobs are ignored
constexpr uint8_t BLOB_VERSION = 1;

template <typename T>
struct Blob {
    uint8_t version;
    T value;
};

template <typename T>
bool loadBlob(const char* key, T& value) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, true)) return false;
    Blob<T> blob;
    const size_t size = prefs.getBytes(key, &blob, sizeof(blob));
    prefs.end();
    if (size != sizeof(blob) || blob.version != BLOB_VERSION) return false;
    value = blob.value;
    return true;
}

template <typename T>
bool saveBlob(const char* key, const T& value) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, false)) return false;
    Blob<T> blob;
    blob.version = BLOB_VERSION;
    blob.value = value;
    const size_t written = prefs.putBytes(key, &blob, sizeof(blob));
    prefs.end();
    return written == sizeof(blob);
}

struct LaneArray {
    LaneSettings lanes[node::LANE_COUNT];
};

struct ModuleLanes {
    uint8_t lanes[node::MODULE_COUNT];
};

struct DetectionArray {
    DetectionSettings lanes[node::LANE_COUNT];
};

}  // namespace

void defaultLanes(LaneSettings lanes[node::LANE_COUNT]) {
    static const uint16_t frequencies[node::LANE_COUNT] = {5658, 5695, 5732, 5769, 5806, 5843, 5880, 5917};
    for (int i = 0; i < node::LANE_COUNT; ++i) {
        lanes[i] = {};
        lanes[i].enabled = false;
        lanes[i].bandId = 4;
        lanes[i].frequencyMhz = frequencies[i];
        lanes[i].entryThreshold = 60000;
        lanes[i].exitThreshold = 60000;
    }
}

bool loadLanes(LaneSettings lanes[node::LANE_COUNT]) {
    LaneArray array;
    if (!loadBlob(KEY_LANES, array)) return false;
    for (int i = 0; i < node::LANE_COUNT; ++i) lanes[i] = array.lanes[i];
    return true;
}

bool saveLanes(const LaneSettings lanes[node::LANE_COUNT]) {
    LaneArray array;
    for (int i = 0; i < node::LANE_COUNT; ++i) array.lanes[i] = lanes[i];
    return saveBlob(KEY_LANES, array);
}

bool loadDetection(DetectionSettings detection[node::LANE_COUNT]) {
    DetectionArray array;
    if (!loadBlob(KEY_DETECTION, array)) return false;
    for (int i = 0; i < node::LANE_COUNT; ++i) {
        detection[i] = array.lanes[i].isValid() ? array.lanes[i] : DetectionSettings::defaults();
    }
    return true;
}

bool saveDetection(const DetectionSettings detection[node::LANE_COUNT]) {
    DetectionArray array;
    for (int i = 0; i < node::LANE_COUNT; ++i) array.lanes[i] = detection[i];
    return saveBlob(KEY_DETECTION, array);
}

bool loadNetwork(NetworkSettings& network) { return loadBlob(KEY_NETWORK, network); }

bool saveNetwork(const NetworkSettings& network) { return saveBlob(KEY_NETWORK, network); }

bool loadAdcAttenuation(uint8_t& attenuation) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, true)) return false;
    const bool exists = prefs.isKey(KEY_ATTENUATION);
    if (exists) attenuation = prefs.getUChar(KEY_ATTENUATION, node::DEFAULT_ADC_ATTENUATION);
    prefs.end();
    return exists;
}

bool saveAdcAttenuation(uint8_t attenuation) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, false)) return false;
    const size_t written = prefs.putUChar(KEY_ATTENUATION, attenuation);
    prefs.end();
    return written == 1;
}

bool loadModuleLanes(uint8_t lanesPerModule[node::MODULE_COUNT]) {
    ModuleLanes saved;
    if (!loadBlob(KEY_MODULE_LANES, saved) || !ModuleLayout::isValid(saved.lanes)) return false;
    for (int m = 0; m < node::MODULE_COUNT; ++m) lanesPerModule[m] = saved.lanes[m];
    return true;
}

bool saveModuleLanes(const uint8_t lanesPerModule[node::MODULE_COUNT]) {
    ModuleLanes value;
    for (int m = 0; m < node::MODULE_COUNT; ++m) value.lanes[m] = lanesPerModule[m];
    return saveBlob(KEY_MODULE_LANES, value);
}

bool loadHostname(char* out, size_t size) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, true)) return false;
    const bool exists = prefs.isKey(KEY_HOSTNAME);
    const size_t length = exists ? prefs.getString(KEY_HOSTNAME, out, size) : 0;
    prefs.end();
    return length > 0;
}

bool saveHostname(const char* hostname) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, false)) return false;
    const size_t written = prefs.putString(KEY_HOSTNAME, hostname);
    prefs.end();
    return written == strlen(hostname);
}

bool nextBootCount(uint32_t& bootCount) {
    Preferences prefs;
    if (!prefs.begin(NAMESPACE, false)) return false;
    bootCount = prefs.getUInt(KEY_BOOT_COUNT, 0) + 1;
    const size_t written = prefs.putUInt(KEY_BOOT_COUNT, bootCount);
    prefs.end();
    return written == sizeof(uint32_t);
}

}  // namespace settings
