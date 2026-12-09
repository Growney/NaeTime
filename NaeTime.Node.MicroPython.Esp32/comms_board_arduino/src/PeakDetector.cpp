#include "PeakDetector.h"

#include <math.h>

namespace {

// Longest gap between samples treated as time passing. A lane on a shared
// module isn't read while the module is on its other lanes; its first sample
// back shouldn't count as hundreds of ms of the averages moving towards it.
constexpr uint64_t MAX_STEP_US = 50000;

// Fraction of the way an average with time constant tauMs moves towards a new
// value dtMs after the previous one
inline float step(float dtMs, uint32_t tauMs) { return dtMs / (float(tauMs) + dtMs); }

inline uint16_t toLevel(float value) {
    if (value <= 0) return 0;
    if (value >= 65535.0f) return 65535;
    return uint16_t(value + 0.5f);
}

}  // namespace

DetectionSettings DetectionSettings::defaults() {
    DetectionSettings settings;
    settings.automatic = node::DEFAULT_DETECTION_AUTOMATIC;
    settings.entryPercent = node::DEFAULT_ENTRY_PERCENT;
    settings.exitPercent = node::DEFAULT_EXIT_PERCENT;
    settings.acceptPercent = node::DEFAULT_ACCEPT_PERCENT;
    settings.timingPercent = node::DEFAULT_TIMING_PERCENT;
    settings.minPeakHeight = node::DEFAULT_MIN_PEAK_HEIGHT;
    settings.poweredMargin = node::DEFAULT_POWERED_MARGIN;
    settings.flyingMovement = node::DEFAULT_FLYING_MOVEMENT;
    settings.mergeMs = node::DEFAULT_MERGE_MS;
    return settings;
}

bool DetectionSettings::isValid() const {
    return automatic <= 1 && entryPercent >= 1 && entryPercent <= 99 && exitPercent >= 1 && exitPercent <= 99 &&
           acceptPercent <= 100 && timingPercent <= 99 && minPeakHeight >= 1 && mergeMs <= 2000;
}

void PeakDetector::reset() {
    started_ = false;
    inPass_ = false;
    ending_ = false;
    simulatedPass_ = false;
    heightCount_ = 0;
    heightNext_ = 0;
    rejectsInRow_ = 0;
    flyingUntilUs_ = 0;
    sampleCount_ = 0;
}

uint16_t PeakDetector::typicalHeight() const {
    if (heightCount_ == 0) return 0;
    uint16_t sorted[node::DETECTION_TYPICAL_PASSES];
    for (int i = 0; i < heightCount_; ++i) {
        // Insertion sort: at most a handful of values
        const uint16_t value = heights_[i];
        int j = i;
        while (j > 0 && sorted[j - 1] > value) {
            sorted[j] = sorted[j - 1];
            --j;
        }
        sorted[j] = value;
    }
    const int middle = heightCount_ / 2;
    if (heightCount_ % 2 == 1) return sorted[middle];
    return uint16_t((uint32_t(sorted[middle - 1]) + sorted[middle]) / 2);
}

float PeakDetector::entryLevel(const DetectionSettings& settings, uint16_t manualEntry) const {
    if (!settings.automatic) return manualEntry;

    const uint16_t typical = typicalHeight();
    const float height = float(typical > settings.minPeakHeight ? typical : settings.minPeakHeight);
    float rise = height * settings.entryPercent / 100.0f;
    const float noiseRise = noise_ * node::DETECTION_NOISE_FACTOR;
    if (rise < noiseRise) rise = noiseRise;
    return floor_ + rise;
}

float PeakDetector::exitLevel(const DetectionSettings& settings, uint16_t manualExit) const {
    float exit;
    if (settings.automatic) {
        const float height = float(peak_) - passFloor_;
        exit = float(peak_) - (height > 0 ? height : 0) * settings.exitPercent / 100.0f;
    } else {
        exit = manualExit;
    }
    // The drone hasn't left the gate while RSSI is still above the level the pass started at: a strong pass's exit level (part
    // way down from its peak) is often above it, and a fade while still over the gate would end the pass there and start
    // another straight away, giving two detections for one pass. So a pass only ends below both.
    return exit < passEntry_ ? exit : passEntry_;
}

void PeakDetector::startPass(uint16_t value, uint64_t timeUs, float entry) {
    inPass_ = true;
    ending_ = false;
    passStartUs_ = timeUs;
    passFloor_ = floor_;
    passEntry_ = entry;
    peak_ = value;
    peakFirstUs_ = timeUs;
    peakLastUs_ = timeUs;
    sampleCount_ = 0;
    stride_ = 1;
    strideSkip_ = 0;
    record(value, timeUs);
}

void PeakDetector::record(uint16_t value, uint64_t timeUs) {
    if (strideSkip_ + 1 < stride_) {
        ++strideSkip_;
        return;
    }
    strideSkip_ = 0;

    if (sampleCount_ == node::DETECTION_PASS_BUFFER) {
        // Full: keep every other sample and from now on only every stride_-th
        for (int i = 0; i < node::DETECTION_PASS_BUFFER / 2; ++i) samples_[i] = samples_[2 * i];
        sampleCount_ = node::DETECTION_PASS_BUFFER / 2;
        stride_ *= 2;
    }
    const uint64_t offset = timeUs > passStartUs_ ? timeUs - passStartUs_ : 0;
    samples_[sampleCount_++] = {uint32_t(offset), value};
}

uint64_t PeakDetector::passTime(const DetectionSettings& settings) const {
    const uint64_t peakMiddle = peakFirstUs_ + (peakLastUs_ - peakFirstUs_) / 2;
    const float height = float(peak_) - passFloor_;
    if (settings.timingPercent == 0 || height <= 0 || sampleCount_ == 0) return peakMiddle;

    float level = float(peak_) - height * settings.timingPercent / 100.0f;
    // The rising side is only recorded from the entry level up
    if (level < passEntry_) level = passEntry_;
    if (level > peak_) level = peak_;

    // Time the line from sample a (below level) to sample b (at or above it) crosses level
    auto crossing = [this, level](int below, int above) {
        const float t0 = float(samples_[below].offsetUs);
        const float t1 = float(samples_[above].offsetUs);
        const float v0 = samples_[below].value;
        const float v1 = samples_[above].value;
        if (v1 <= v0) return t1;
        return t0 + (level - v0) / (v1 - v0) * (t1 - t0);
    };

    int first = -1;
    for (int i = 0; i < sampleCount_; ++i) {
        if (samples_[i].value >= level) {
            first = i;
            break;
        }
    }
    // The peak sample itself can be dropped from a long pass's buffer
    if (first < 0) return peakMiddle;
    int last = first;
    for (int i = sampleCount_ - 1; i >= first; --i) {
        if (samples_[i].value >= level) {
            last = i;
            break;
        }
    }

    const float rise = first == 0 ? float(samples_[0].offsetUs) : crossing(first - 1, first);
    const float fall = last == sampleCount_ - 1 ? float(samples_[last].offsetUs) : crossing(last + 1, last);
    const float middle = (rise + fall) / 2;
    return passStartUs_ + uint64_t(middle > 0 ? middle : 0);
}

void PeakDetector::learnHeight(uint16_t height) {
    heights_[heightNext_] = height;
    heightNext_ = uint8_t((heightNext_ + 1) % node::DETECTION_TYPICAL_PASSES);
    if (heightCount_ < node::DETECTION_TYPICAL_PASSES) ++heightCount_;
}

void PeakDetector::finishPass(uint64_t endUs, bool tooLong, const DetectionSettings& settings, PeakResult& result) {
    const float rawHeight = float(peak_) - passFloor_;
    const uint16_t height = toLevel(rawHeight);
    const uint16_t typical = typicalHeight();

    PeakVerdict verdict = PeakVerdict::Accepted;
    if (tooLong) {
        verdict = PeakVerdict::TooLong;
    } else if (settings.automatic) {
        if (height < settings.minPeakHeight) {
            verdict = PeakVerdict::TooSmall;
        } else if (typical > 0 && uint32_t(height) * 100 < uint32_t(typical) * settings.acceptPercent) {
            verdict = PeakVerdict::BelowTypical;
        }
    }

    result.verdict = verdict;
    result.startUs = passStartUs_;
    result.endUs = endUs;
    result.passUs = passTime(settings);
    result.peakUs = peakFirstUs_ + (peakLastUs_ - peakFirstUs_) / 2;
    result.peak = peak_;
    result.floor = toLevel(passFloor_);
    result.typical = typical;

    if (!simulatedPass_) {
        if (verdict == PeakVerdict::Accepted) {
            if (height > 0) learnHeight(height);
            rejectsInRow_ = 0;
            const uint64_t flyingUntil = endUs + uint64_t(node::DETECTION_PASS_FLYING_HOLD_MS) * 1000;
            if (flyingUntil > flyingUntilUs_) flyingUntilUs_ = flyingUntil;
        } else if (verdict == PeakVerdict::BelowTypical) {
            if (++rejectsInRow_ >= node::DETECTION_RESET_AFTER_REJECTS) {
                // Passes really are smaller now: start learning again
                heightCount_ = 0;
                heightNext_ = 0;
                rejectsInRow_ = 0;
            }
        }
    }

    if (tooLong) {
        // Something is sitting by the gate: it's the background now
        floor_ = level_;
    }

    inPass_ = false;
    ending_ = false;
    simulatedPass_ = false;
}

bool PeakDetector::addSample(uint16_t value, uint64_t timeUs, bool simulated, const DetectionSettings& settings,
                             uint16_t manualEntry, uint16_t manualExit, PeakResult& result) {
    const float v = value;
    if (!started_) {
        started_ = true;
        level_ = v;
        floor_ = v;
        empty_ = v;
        noise_ = 0;
        movement_ = 0;
        lastUs_ = timeUs;
        return false;
    }

    uint64_t dtUs = timeUs > lastUs_ ? timeUs - lastUs_ : 0;
    if (timeUs > lastUs_) lastUs_ = timeUs;
    if (dtUs > MAX_STEP_US) dtUs = MAX_STEP_US;
    const float dtMs = dtUs / 1000.0f;

    level_ += step(dtMs, node::DETECTION_LEVEL_TAU_MS) * (v - level_);
    const float deviation = fabsf(v - level_);
    movement_ += step(dtMs, node::DETECTION_MOVEMENT_TAU_MS) * (deviation - movement_);

    float flyingLevel = noise_ * node::DETECTION_FLYING_NOISE_FACTOR;
    if (flyingLevel < settings.flyingMovement) flyingLevel = settings.flyingMovement;
    if (movement_ > flyingLevel) {
        const uint64_t flyingUntil = timeUs + uint64_t(node::DETECTION_FLYING_HOLD_MS) * 1000;
        if (flyingUntil > flyingUntilUs_) flyingUntilUs_ = flyingUntil;
    }
    const bool flying = timeUs < flyingUntilUs_;

    if (!inPass_) {
        const uint32_t floorTau = v < floor_ ? node::DETECTION_FLOOR_DOWN_TAU_MS : node::DETECTION_FLOOR_UP_TAU_MS;
        floor_ += step(dtMs, floorTau) * (v - floor_);
        if (floor_ < empty_) empty_ = floor_;
        // Measured while steady, so flying around doesn't make the lane look noisy
        if (!flying) noise_ += step(dtMs, node::DETECTION_NOISE_TAU_MS) * (deviation - noise_);

        const float entry = entryLevel(settings, manualEntry);
        if (v > entry) {
            startPass(value, timeUs, entry);
            simulatedPass_ = simulated;
        }
        return false;
    }

    if (simulated) simulatedPass_ = true;
    record(value, timeUs);
    if (value > peak_) {
        peak_ = value;
        peakFirstUs_ = timeUs;
        peakLastUs_ = timeUs;
    } else if (value == peak_) {
        peakLastUs_ = timeUs;
    }

    if (v < exitLevel(settings, manualExit)) {
        if (!ending_) {
            ending_ = true;
            endingSinceUs_ = timeUs;
        }
    } else {
        // Back up before the merge time ran out: the same pass (e.g. two peaks
        // either side of the antenna's null right over the gate)
        ending_ = false;
    }

    if (ending_ && timeUs - endingSinceUs_ >= uint64_t(settings.mergeMs) * 1000) {
        finishPass(endingSinceUs_, false, settings, result);
        return true;
    }
    if (timeUs - passStartUs_ >= uint64_t(node::DETECTION_MAX_PASS_MS) * 1000) {
        finishPass(timeUs, true, settings, result);
        return true;
    }
    return false;
}

DetectorStatus PeakDetector::status(const DetectionSettings& settings, uint16_t manualEntry, uint16_t manualExit) const {
    DetectorStatus status;
    if (inPass_) {
        status.activity = LaneActivity::Passing;
    } else if (lastUs_ < flyingUntilUs_) {
        status.activity = LaneActivity::Flying;
    } else if (floor_ > empty_ + settings.poweredMargin) {
        status.activity = LaneActivity::Powered;
    } else {
        status.activity = LaneActivity::Empty;
    }
    status.learning = heightCount_ == 0;
    status.empty = toLevel(empty_);
    status.floor = toLevel(inPass_ ? passFloor_ : floor_);
    status.noise = toLevel(noise_);
    status.movement = toLevel(movement_);
    status.typical = typicalHeight();
    status.entry = toLevel(inPass_ ? passEntry_ : entryLevel(settings, manualEntry));
    if (inPass_) {
        status.exit = toLevel(exitLevel(settings, manualExit));
    } else {
        status.exit = settings.automatic ? 0 : manualExit;
    }
    status.peak = inPass_ ? peak_ : 0;
    return status;
}
