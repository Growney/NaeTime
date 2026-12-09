#pragma once
// Finds passes in one lane's filtered RSSI and works out what is on the lane.
//
// Levels it tracks (all in the 0..65535 RSSI scale):
//   floor   - the background level, without passes: drops quickly, rises slowly
//   empty   - the lowest the floor has been since the lane was tuned (or reset):
//             what the receiver reads with no VTX on the frequency
//   noise   - how much RSSI jitters around its smoothed level while steady
//   movement- the same over the last second; it goes up a lot while a drone
//             is flying around, and is how "flying" is guessed
//   typical - median height (peak - floor) of the last few accepted passes,
//             0 until there has been one ("learning")
//
// What is on the lane, in order of precedence:
//   Passing - a pass is in progress (RSSI above the entry level)
//   Flying  - best guess: movement above the flying level, or a recent pass
//   Powered - the floor is more than poweredMargin above the empty level
//   Empty   - nothing on the frequency
//
// Automatic mode (the entry and exit levels follow the floor):
//   entry = floor + entryPercent of max(typical, minPeakHeight), and at least
//           DETECTION_NOISE_FACTOR x noise above the floor
//   exit  = peak - exitPercent of (peak - floor), so it follows each pass
//   A finished peak is a pass if it is at least minPeakHeight above the floor
//   and acceptPercent of typical; otherwise it is reported as rejected.
// Manual mode uses the entry and exit thresholds as set, and accepts every peak.
//
// Both modes: a pass only ends once RSSI is below the exit level AND the level
// the pass started at (for longer than mergeMs). Until then the drone hasn't
// left the gate, so however RSSI dips and recovers it is the same pass and gets
// one detection, timed across the whole of it.
//
// Pass time (both modes): the middle of the time RSSI spent within
// timingPercent of the pass height below the peak, i.e. where the rising and
// falling sides cross the same level. 0 times the peak itself.
//
// Not thread safe: RssiSampler calls it from the sampling task only.

#include <stdint.h>

#include "NodeConfig.h"

// Per-lane settings, sent by the server and saved in NVS
struct DetectionSettings {
    uint8_t automatic;       // 1 = levels follow the floor, 0 = manual entry/exit thresholds
    uint8_t entryPercent;    // 1..99
    uint8_t exitPercent;     // 1..99
    uint8_t acceptPercent;   // 0..100
    uint8_t timingPercent;   // 0..99
    uint16_t minPeakHeight;  // smallest peak above the floor that can be a pass
    uint16_t poweredMargin;  // floor this far above the empty level = drone powered on
    uint16_t flyingMovement; // movement above this = drone flying
    uint16_t mergeMs;        // a dip below the exit level shorter than this doesn't end a pass

    static DetectionSettings defaults();
    bool isValid() const;
};

enum class LaneActivity : uint8_t {
    Empty = 0,
    Powered = 1,
    Flying = 2,
    Passing = 3,
};

enum class PeakVerdict : uint8_t {
    Accepted = 0,
    TooSmall = 1,      // below minPeakHeight
    BelowTypical = 2,  // below acceptPercent of the typical pass height
    TooLong = 3,       // above the entry level for longer than DETECTION_MAX_PASS_MS
};

struct PeakResult {
    PeakVerdict verdict;
    uint64_t startUs;  // RSSI rose above the entry level
    uint64_t endUs;    // RSSI fell below the exit level (for good)
    uint64_t passUs;   // the pass time (see timingPercent)
    uint64_t peakUs;   // middle of the time at the highest value
    uint16_t peak;
    uint16_t floor;
    uint16_t typical;  // typical pass height when the peak was judged, 0 if none yet
};

struct DetectorStatus {
    LaneActivity activity;
    bool learning;  // no typical pass height yet
    uint16_t empty;
    uint16_t floor;
    uint16_t noise;
    uint16_t movement;
    uint16_t typical;
    uint16_t entry;  // level a pass starts at (during a pass: the level it started at)
    uint16_t exit;   // level a pass ends at; 0 in automatic mode outside a pass
    uint16_t peak;   // highest value of the pass in progress, 0 outside a pass
};

class PeakDetector {
public:
    // Forgets everything learned (empty level, floor, noise, typical height):
    // the next sample starts again from scratch.
    void reset();

    // Adds one filtered sample. simulated: the sample was injected for a test,
    // so a pass it makes isn't learned from. Returns true when a peak has just
    // finished, with result filled in.
    bool addSample(uint16_t value, uint64_t timeUs, bool simulated, const DetectionSettings& settings,
                   uint16_t manualEntry, uint16_t manualExit, PeakResult& result);

    bool inPass() const { return inPass_; }
    DetectorStatus status(const DetectionSettings& settings, uint16_t manualEntry, uint16_t manualExit) const;

private:
    struct Sample {
        uint32_t offsetUs;  // from the start of the pass
        uint16_t value;
    };

    uint16_t typicalHeight() const;
    float entryLevel(const DetectionSettings& settings, uint16_t manualEntry) const;
    float exitLevel(const DetectionSettings& settings, uint16_t manualExit) const;
    void startPass(uint16_t value, uint64_t timeUs, float entry);
    void record(uint16_t value, uint64_t timeUs);
    void finishPass(uint64_t endUs, bool tooLong, const DetectionSettings& settings, PeakResult& result);
    uint64_t passTime(const DetectionSettings& settings) const;
    void learnHeight(uint16_t height);

    bool started_ = false;
    uint64_t lastUs_ = 0;
    float level_ = 0;
    float floor_ = 0;
    float empty_ = 0;
    float noise_ = 0;
    float movement_ = 0;
    uint64_t flyingUntilUs_ = 0;

    uint16_t heights_[node::DETECTION_TYPICAL_PASSES] = {};
    uint8_t heightCount_ = 0;
    uint8_t heightNext_ = 0;
    uint8_t rejectsInRow_ = 0;

    bool inPass_ = false;
    bool simulatedPass_ = false;
    bool ending_ = false;
    uint64_t endingSinceUs_ = 0;
    uint64_t passStartUs_ = 0;
    float passFloor_ = 0;
    float passEntry_ = 0;
    uint16_t peak_ = 0;
    uint64_t peakFirstUs_ = 0;
    uint64_t peakLastUs_ = 0;

    Sample samples_[node::DETECTION_PASS_BUFFER];
    int sampleCount_ = 0;
    int stride_ = 1;      // keep every stride_-th sample
    int strideSkip_ = 0;  // samples skipped since the last one kept
};
