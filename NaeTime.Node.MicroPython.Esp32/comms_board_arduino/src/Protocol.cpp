#include "Protocol.h"

#include <Arduino.h>

namespace protocol {

namespace {

// Same table and algorithm as the CRC16 class in comms.py
// (polynomial 0x8005, initial 0xFFFF, reflected input bytes, reflected result).
struct CrcTable {
    uint16_t values[256];
    CrcTable() {
        for (int b = 0; b < 256; ++b) {
            uint32_t byte = b;
            uint32_t crc = 0;
            for (int bit = 0; bit < 8; ++bit) {
                if ((byte ^ crc) & 0x01) {
                    crc = (crc >> 1) ^ 0x8005;
                } else {
                    crc >>= 1;
                }
                byte >>= 1;
            }
            values[b] = uint16_t(crc);
        }
    }
};

const CrcTable& crcTable() {
    static const CrcTable table;
    return table;
}

uint32_t reflect(uint32_t data, int width) {
    uint32_t reflection = 0;
    for (int i = 0; i < width; ++i) {
        if (data & (1u << i)) reflection |= 1u << (width - 1 - i);
    }
    return reflection;
}

bool needsEscape(uint8_t byte) {
    return byte == PACKET_START || byte == PACKET_END || byte == ESCAPE_BYTE || byte == 0x03;
}

}  // namespace

uint16_t crc16(const uint8_t* data, size_t length) {
    const CrcTable& table = crcTable();
    uint32_t crc = 0xFFFF;
    for (size_t i = 0; i < length; ++i) {
        uint32_t byte = reflect(data[i], 8);
        crc = (crc >> 8) ^ table.values[(crc ^ byte) & 0xFF];
    }
    return uint16_t(reflect(crc, 16));
}

size_t buildPacket(uint8_t commandId, const uint8_t* payload, size_t payloadLength, uint8_t* out) {
    if (payloadLength > MAX_PAYLOAD_SIZE) return 0;

    uint8_t packet[MAX_PACKET_SIZE];
    packet[0] = commandId;
    packet[1] = 0;
    packet[2] = 0;
    packet[3] = uint8_t(payloadLength);
    packet[4] = uint8_t(payloadLength >> 8);
    for (size_t i = 0; i < payloadLength; ++i) packet[HEADER_SIZE + i] = payload[i];
    const size_t packetLength = HEADER_SIZE + payloadLength;

    const uint16_t crc = crc16(packet, packetLength);
    packet[1] = uint8_t(crc);
    packet[2] = uint8_t(crc >> 8);

    size_t n = 0;
    out[n++] = PACKET_START;
    for (size_t i = 0; i < packetLength; ++i) {
        const uint8_t byte = packet[i];
        if (needsEscape(byte)) {
            out[n++] = ESCAPE_BYTE;
            out[n++] = uint8_t(byte + ESCAPE_ADDER);
        } else {
            out[n++] = byte;
        }
    }
    out[n++] = PACKET_END;
    return n;
}

void PacketDecoder::processBytes(const uint8_t* data, size_t length) {
    for (size_t i = 0; i < length; ++i) processByte(data[i]);
}

void PacketDecoder::processByte(uint8_t byte) {
    if (byte == PACKET_START) {
        handleStart();
    } else if (byte == PACKET_END) {
        handleEnd();
    } else {
        push(byte);
    }
}

void PacketDecoder::push(uint8_t byte) {
    if (bufferLength_ >= sizeof(buffer_)) {
        // Too long to be a valid packet; drop it and wait for the next start byte
        bufferLength_ = 0;
        return;
    }
    buffer_[bufferLength_++] = byte;
}

void PacketDecoder::handleStart() {
    if (bufferLength_ > 0 && buffer_[bufferLength_ - 1] != ESCAPE_BYTE) {
        bufferLength_ = 0;
    }
    push(PACKET_START);
}

void PacketDecoder::handleEnd() {
    if (bufferLength_ == 0) return;

    const uint8_t previous = buffer_[bufferLength_ - 1];
    push(PACKET_END);
    if (previous == ESCAPE_BYTE) return;

    // Unescape the buffered bytes
    uint8_t packet[MAX_ESCAPED_SIZE];
    size_t packetLength = 0;
    for (size_t i = 0; i < bufferLength_; ++i) {
        const uint8_t b = buffer_[i];
        if (b == ESCAPE_BYTE) {
            if (i + 1 < bufferLength_) {
                packet[packetLength++] = uint8_t(buffer_[++i] - ESCAPE_ADDER);
            }
        } else if (b != PACKET_START && b != PACKET_END) {
            packet[packetLength++] = b;
        }
    }
    bufferLength_ = 0;

    if (packetLength < HEADER_SIZE) {
        log_w("Packet too short (%u bytes)", unsigned(packetLength));
        return;
    }
    const size_t payloadSize = packetLength - HEADER_SIZE;
    if (payloadSize > MAX_PAYLOAD_SIZE) {
        log_w("Packet payload too large (%u bytes)", unsigned(payloadSize));
        return;
    }

    Packet result;
    result.commandId = packet[0];
    const uint16_t receivedCrc = readU16(&packet[1]);
    result.length = readU16(&packet[3]);
    result.payloadSize = payloadSize;
    memcpy(result.payload, &packet[HEADER_SIZE], payloadSize);

    // CRC is calculated with the crc field zeroed
    packet[1] = 0;
    packet[2] = 0;
    if (crc16(packet, packetLength) != receivedCrc) {
        log_w("CRC mismatch on command 0x%02X", result.commandId);
        return;
    }

    if (handler_) handler_(result);
}

}  // namespace protocol
