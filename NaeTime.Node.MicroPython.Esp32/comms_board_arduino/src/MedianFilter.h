#pragma once
// Fixed-size running median, O(N) per sample.
// Keeps the window in arrival order (ring) and in sorted order; each new value
// replaces the oldest one in the sorted array and is moved into place.

#include <stdint.h>

template <int N>
class MedianFilter {
    static_assert(N % 2 == 1, "Median window must be odd");
    static_assert(N >= 1 && N <= 255, "Median window must be 1..255");

public:
    // Sets every slot to value, so the filter starts settled at that level.
    void fill(uint16_t value) {
        for (int i = 0; i < N; ++i) {
            ring_[i] = value;
            sorted_[i] = value;
        }
        position_ = 0;
    }

    // Adds a value and returns the new median.
    uint16_t add(uint16_t value) {
        const uint16_t oldest = ring_[position_];
        ring_[position_] = value;
        position_ = (position_ + 1) % N;

        // Find the oldest value in the sorted array and overwrite it
        int low = 0;
        int high = N - 1;
        while (low < high) {
            const int mid = (low + high) / 2;
            if (sorted_[mid] < oldest) {
                low = mid + 1;
            } else {
                high = mid;
            }
        }
        int i = low;
        sorted_[i] = value;

        // Move it into sorted position
        while (i > 0 && sorted_[i - 1] > sorted_[i]) {
            swap(i - 1, i);
            --i;
        }
        while (i < N - 1 && sorted_[i + 1] < sorted_[i]) {
            swap(i, i + 1);
            ++i;
        }
        return sorted_[N / 2];
    }

    static constexpr int size() { return N; }

private:
    void swap(int a, int b) {
        const uint16_t t = sorted_[a];
        sorted_[a] = sorted_[b];
        sorted_[b] = t;
    }

    uint16_t ring_[N] = {};
    uint16_t sorted_[N] = {};
    int position_ = 0;
};
