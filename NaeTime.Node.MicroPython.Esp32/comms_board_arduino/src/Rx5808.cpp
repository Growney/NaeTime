#include "Rx5808.h"

#include <Arduino.h>
#include <esp_timer.h>

namespace {

// Timings in microseconds, as in rx5808.py (datasheet nanoseconds / 10)
constexpr int64_t MIN_DATA_TO_CLOCK_HIGH_US = 2;          // T1
constexpr int64_t MIN_CLOCK_HIGH_TO_DATA_US = 2;          // T2
constexpr int64_t MIN_CLOCK_HIGH_TIME_US = 3;             // T3
constexpr int64_t MIN_LAST_CLOCK_TO_SELECT_HIGH_US = 3;   // T4
// The datasheet says T4 here, but in testing the module needs ~30 ms between transactions
constexpr int64_t MIN_CHIP_SELECT_PULSE_US = 30000;
constexpr int64_t MIN_SELECT_LOW_TO_CLOCK_HIGH_US = 2;    // T6
constexpr int64_t MIN_BETWEEN_CLOCK_PULSES_US = 10;       // T7
constexpr int64_t MIN_PIN_MODE_CHANGE_US = 0;

constexpr uint8_t SYNTHESIZER_B = 0x01;

int64_t nowUs() { return esp_timer_get_time(); }

void waitUs(int64_t us) {
    if (us <= 0) return;
    if (us >= 2000) {
        delay(uint32_t(us / 1000));
        us %= 1000;
    }
    if (us > 0) delayMicroseconds(uint32_t(us));
}

int64_t maxOf(int64_t a, int64_t b) { return a > b ? a : b; }

}  // namespace

Rx5808::Rx5808(int clockPin, int dataPin, int selectPin)
    : clockPin_(clockPin), dataPin_(dataPin), selectPin_(selectPin) {}

void Rx5808::begin() {
    pinMode(clockPin_, OUTPUT);
    digitalWrite(clockPin_, LOW);
    pinMode(dataPin_, OUTPUT);
    digitalWrite(dataPin_, LOW);
    pinMode(selectPin_, OUTPUT);
    digitalWrite(selectPin_, HIGH);

    const int64_t now = nowUs();
    dataSetTime_ = now;
    clockHighTime_ = now;
    chipSelectHighTime_ = now;
    chipSelectLowTime_ = now;
    dataPinModeChangedTime_ = now;
}

void Rx5808::setFrequency(uint16_t frequencyMhz) {
    writeRegister(SYNTHESIZER_B, frequencyToRegister(frequencyMhz));
}

bool Rx5808::confirmFrequency(uint16_t frequencyMhz) {
    return readRegister(SYNTHESIZER_B) == frequencyToRegister(frequencyMhz);
}

uint16_t Rx5808::getStoredFrequency() {
    return registerToFrequency(readRegister(SYNTHESIZER_B));
}

bool Rx5808::tune(uint16_t frequencyMhz) {
    setFrequency(frequencyMhz);
    return confirmFrequency(frequencyMhz);
}

uint32_t Rx5808::frequencyToRegister(uint16_t frequencyMhz) {
    const int32_t tf = (int32_t(frequencyMhz) - 479) / 2;
    const int32_t n = tf / 32;
    const int32_t a = tf % 32;
    return uint32_t((n << 7) + a);
}

uint16_t Rx5808::registerToFrequency(uint32_t registerValue) {
    const uint32_t n = registerValue >> 7;
    const uint32_t a = registerValue & 0x7F;
    const uint32_t tf = n * 32 + a;
    return uint16_t(tf * 2 + 479);
}

bool Rx5808::registerFrequenciesMatch(uint16_t target, uint16_t registered) {
    return frequencyToRegister(target) == frequencyToRegister(registered);
}

void Rx5808::pulseClock() {
    const int64_t now = nowUs();
    const int64_t dataDelay = MIN_DATA_TO_CLOCK_HIGH_US - (now - dataSetTime_);
    const int64_t selectDelay = MIN_SELECT_LOW_TO_CLOCK_HIGH_US - (now - chipSelectLowTime_);
    const int64_t clockDelay = MIN_BETWEEN_CLOCK_PULSES_US - (now - clockHighTime_);
    waitUs(maxOf(dataDelay, maxOf(selectDelay, clockDelay)));

    digitalWrite(clockPin_, HIGH);
    clockHighTime_ = nowUs();
    waitUs(MIN_CLOCK_HIGH_TIME_US);
    digitalWrite(clockPin_, LOW);
}

void Rx5808::setSelect(bool high) {
    const int64_t now = nowUs();
    if (high) {
        waitUs(MIN_LAST_CLOCK_TO_SELECT_HIGH_US - (now - clockHighTime_));
        digitalWrite(selectPin_, HIGH);
        chipSelectHighTime_ = nowUs();
    } else {
        waitUs(MIN_CHIP_SELECT_PULSE_US - (now - chipSelectHighTime_));
        digitalWrite(selectPin_, LOW);
        chipSelectLowTime_ = nowUs();
    }
}

void Rx5808::waitForDataPin() {
    const int64_t now = nowUs();
    const int64_t clockDelay = MIN_CLOCK_HIGH_TO_DATA_US - (now - clockHighTime_);
    const int64_t modeDelay = MIN_PIN_MODE_CHANGE_US - (now - dataPinModeChangedTime_);
    waitUs(maxOf(clockDelay, modeDelay));
}

void Rx5808::writeBit(bool value) {
    waitForDataPin();
    digitalWrite(dataPin_, value ? HIGH : LOW);
    dataSetTime_ = nowUs();
    pulseClock();
}

bool Rx5808::readBit() {
    waitForDataPin();
    const bool value = digitalRead(dataPin_) == HIGH;
    pulseClock();
    dataSetTime_ = nowUs();
    return value;
}

void Rx5808::setupDataPinForRead() {
    // Always reconfigure: the data pin is shared with the other receivers
    pinMode(dataPin_, INPUT_PULLUP);
    dataPinModeChangedTime_ = nowUs();
}

void Rx5808::setupDataPinForWrite() {
    pinMode(dataPin_, OUTPUT);
    digitalWrite(dataPin_, LOW);
    dataPinModeChangedTime_ = nowUs();
}

void Rx5808::sendRegisterAddress(uint8_t address) {
    for (int bit = 0; bit < 4; ++bit) writeBit((address >> bit) & 0x01);
}

uint32_t Rx5808::readRegister(uint8_t address) {
    setupDataPinForWrite();
    setSelect(false);

    sendRegisterAddress(address);
    writeBit(false);  // read

    setupDataPinForRead();
    uint32_t result = 0;
    for (int bit = 0; bit < 20; ++bit) {
        if (readBit()) result |= 1u << bit;
    }

    setSelect(true);
    return result;
}

void Rx5808::writeRegister(uint8_t address, uint32_t value) {
    setupDataPinForWrite();
    setSelect(false);

    sendRegisterAddress(address);
    writeBit(true);  // write

    for (int bit = 0; bit < 20; ++bit) writeBit((value >> bit) & 0x01);

    setSelect(true);
}
