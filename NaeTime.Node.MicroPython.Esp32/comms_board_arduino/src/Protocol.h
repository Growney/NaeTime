#pragma once
// Packet framing, escaping and CRC for the NaeTime node protocol.
// Byte-for-byte compatible with comms_board/comms.py.
//
// Wire format (before escaping), little-endian:
//   command_id(1) crc16(2) payload_length(2) payload(n)
// The CRC is calculated over the same bytes with the crc field set to 0.
// The packet is wrapped in PACKET_START ... PACKET_END, and any START, END,
// ESCAPE or 0x03 byte inside is sent as ESCAPE, byte + 0x40.

#include <stddef.h>
#include <stdint.h>

#include <functional>

namespace protocol {

// --- Command ids -----------------------------------------------------------
constexpr uint8_t TUNE_LANE = 0x01;
constexpr uint8_t CONFIGURE_NODE = 0x02;
// Payload: current_us(8) boot_id(4) lane_count(1) enabled_mask(1), then for each enabled lane: lane(1) read_us(8) rssi(2)
constexpr uint8_t NODE_STATUS = 0x03;
constexpr uint8_t CONFIGURE_LANE_ENTRY_THRESHOLD = 0x04;
constexpr uint8_t CONFIGURE_LANE_EXIT_THRESHOLD = 0x05;
constexpr uint8_t CONFIGURE_LANE_ENABLED = 0x06;
constexpr uint8_t REQUEST_LANE_CONFIGURATIONS = 0x07;
// Payload: lane(1) pass_count(2) start_us(8) end_us(8) boot_id(4)
//          pass_us(8) peak_us(8) peak(2) floor(2) typical(2)
// The fields after boot_id were added with automatic detection; pass_us is the pass time.
constexpr uint8_t LANE_PASS_EVENT = 0x08;
constexpr uint8_t CONFIGURE_LANE_PASS_COLOUR = 0x09;
constexpr uint8_t CONFIGURE_ADC_ATTENUATION = 0x0A;
constexpr uint8_t REQUEST_NODE_CONFIGURATION = 0x0B;
// Response payload: lane_count(1) module_count(1) lanes_per_module(module_count)
constexpr uint8_t REQUEST_MODULE_CONFIGURATION = 0x0C;
// Payload: module_count(1) lanes_per_module(module_count); ACK/ERROR echo it
constexpr uint8_t CONFIGURE_MODULE_LANES = 0x0D;
// Clock synchronisation. Payload: sequence(4). Answered straight away with RESPONSE:
//   TIME_SYNC(1) sequence(4) boot_id(4) received_us(8) sent_us(8)
// where received_us is esp_timer when the request was handled and sent_us just before the response was sent,
// so the server can take the time spent answering out of the round trip.
constexpr uint8_t TIME_SYNC = 0x0E;
// Pass detection settings for one lane (see DetectionSettings in PeakDetector.h). ACK/ERROR echo it.
// Payload: lane(1) automatic(1) entry_percent(1) exit_percent(1) accept_percent(1) timing_percent(1)
//          min_peak_height(2) powered_margin(2) flying_movement(2) merge_ms(2)
constexpr uint8_t CONFIGURE_LANE_DETECTION = 0x0F;
// Payload: lane_mask(1). RESPONSE: REQUEST_LANE_DETECTION(1) then for each existing lane in the mask:
//   lane(1) followed by the 13 setting bytes of CONFIGURE_LANE_DETECTION
constexpr uint8_t REQUEST_LANE_DETECTION = 0x10;
// Sent with every NODE_STATUS. Payload: current_us(8) boot_id(4) lane_count(1) then for each enabled lane:
//   lane(1) activity(1) flags(1) empty(2) floor(2) noise(2) movement(2) typical(2) entry(2) exit(2) peak(2)
// activity: 0 empty, 1 drone powered, 2 flying, 3 passing. flags: bit 0 learning (no typical pass height yet),
// bit 1 manual thresholds, bit 2 test detection running
constexpr uint8_t LANE_DETECTION_STATUS = 0x11;
// A peak that wasn't counted as a pass. Payload: lane(1) verdict(1) start_us(8) end_us(8) boot_id(4)
//   pass_us(8) peak_us(8) peak(2) floor(2) typical(2). verdict: see PeakVerdict.
constexpr uint8_t LANE_PEAK_REJECTED = 0x12;
// Payload: lane(1). Forgets what the lane's detector has learned. ACK/ERROR echo it.
constexpr uint8_t RESET_LANE_DETECTION = 0x13;

constexpr uint8_t RESPONSE = 0xFC;
constexpr uint8_t STATUS = 0xFD;
constexpr uint8_t ERROR = 0xFE;
constexpr uint8_t ACK = 0xFF;

// UI board <-> comms board (UART)
constexpr uint8_t QUERY_NETWORK_STATUS = 0x20;
constexpr uint8_t NETWORK_STATUS_RESPONSE = 0x21;
constexpr uint8_t CONFIGURE_NETWORK = 0x22;
constexpr uint8_t SET_LED_COLOUR = 0x23;
constexpr uint8_t TRIGGER_TEST_DETECTION = 0x24;

constexpr uint8_t PACKET_START = 0x5A;
constexpr uint8_t PACKET_END = 0x5B;
constexpr uint8_t ESCAPE_BYTE = 0x5C;
constexpr uint8_t ESCAPE_ADDER = 0x40;

constexpr size_t HEADER_SIZE = 5;          // id(1) crc(2) length(2)
constexpr size_t MAX_PAYLOAD_SIZE = 256;   // largest is LaneDetectionStatus: 13 + 8 * 19 = 165
constexpr size_t MAX_PACKET_SIZE = HEADER_SIZE + MAX_PAYLOAD_SIZE;
constexpr size_t MAX_ESCAPED_SIZE = 2 + MAX_PACKET_SIZE * 2;

uint16_t crc16(const uint8_t* data, size_t length);

// Builds an escaped, framed packet. Returns the number of bytes written to out
// (out must hold MAX_ESCAPED_SIZE bytes), or 0 if the payload is too large.
size_t buildPacket(uint8_t commandId, const uint8_t* payload, size_t payloadLength, uint8_t* out);

// A received, CRC-checked packet.
struct Packet {
    uint8_t commandId;
    uint16_t length;  // payload_length field from the header
    uint8_t payload[MAX_PAYLOAD_SIZE];
    size_t payloadSize;  // bytes actually received after the header
};

// Turns a byte stream into packets. Unlike the MicroPython version, every
// packet in a received chunk is delivered (comms.py returned after the first
// one and dropped the rest of that chunk).
class PacketDecoder {
public:
    using Handler = std::function<void(const Packet&)>;

    explicit PacketDecoder(Handler handler) : handler_(handler) {}

    void processBytes(const uint8_t* data, size_t length);

private:
    void processByte(uint8_t byte);
    void handleStart();
    void handleEnd();
    void push(uint8_t byte);

    Handler handler_;
    uint8_t buffer_[MAX_ESCAPED_SIZE];
    size_t bufferLength_ = 0;
};

// --- Little-endian helpers ---------------------------------------------------
class Writer {
public:
    Writer(uint8_t* buffer, size_t capacity) : buffer_(buffer), capacity_(capacity) {}

    void u8(uint8_t v) { put(&v, 1); }
    void u16(uint16_t v) {
        uint8_t b[2] = {uint8_t(v), uint8_t(v >> 8)};
        put(b, 2);
    }
    void u32(uint32_t v) {
        uint8_t b[4] = {uint8_t(v), uint8_t(v >> 8), uint8_t(v >> 16), uint8_t(v >> 24)};
        put(b, 4);
    }
    void u64(uint64_t v) {
        u32(uint32_t(v));
        u32(uint32_t(v >> 32));
    }
    void bytes(const uint8_t* data, size_t length) { put(data, length); }

    size_t size() const { return size_; }
    bool overflowed() const { return overflowed_; }

private:
    void put(const uint8_t* data, size_t length) {
        if (size_ + length > capacity_) {
            overflowed_ = true;
            return;
        }
        for (size_t i = 0; i < length; ++i) buffer_[size_ + i] = data[i];
        size_ += length;
    }

    uint8_t* buffer_;
    size_t capacity_;
    size_t size_ = 0;
    bool overflowed_ = false;
};

inline uint16_t readU16(const uint8_t* p) { return uint16_t(p[0] | (p[1] << 8)); }
inline int32_t readI32(const uint8_t* p) {
    return int32_t(uint32_t(p[0]) | (uint32_t(p[1]) << 8) | (uint32_t(p[2]) << 16) | (uint32_t(p[3]) << 24));
}

}  // namespace protocol
