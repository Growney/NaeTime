#pragma once
// RX5808 register access over its 3-wire bus (port of devices/rx5808.py).
// All receivers share the clock and data pins; each has its own select pin.

#include <stdint.h>

class Rx5808 {
public:
    Rx5808(int clockPin, int dataPin, int selectPin);

    void begin();

    void setFrequency(uint16_t frequencyMhz);
    bool confirmFrequency(uint16_t frequencyMhz);
    uint16_t getStoredFrequency();
    // Writes the frequency then reads it back. Returns true if it matches.
    bool tune(uint16_t frequencyMhz);

    static uint32_t frequencyToRegister(uint16_t frequencyMhz);
    static uint16_t registerToFrequency(uint32_t registerValue);
    static bool registerFrequenciesMatch(uint16_t target, uint16_t registered);

    int selectPin() const { return selectPin_; }

private:
    void pulseClock();
    void setSelect(bool high);
    void waitForDataPin();
    void writeBit(bool value);
    bool readBit();
    void setupDataPinForRead();
    void setupDataPinForWrite();
    void sendRegisterAddress(uint8_t address);
    uint32_t readRegister(uint8_t address);
    void writeRegister(uint8_t address, uint32_t value);

    int clockPin_;
    int dataPin_;
    int selectPin_;

    int64_t dataSetTime_ = 0;
    int64_t clockHighTime_ = 0;
    int64_t chipSelectHighTime_ = 0;
    int64_t chipSelectLowTime_ = 0;
    int64_t dataPinModeChangedTime_ = 0;
};
