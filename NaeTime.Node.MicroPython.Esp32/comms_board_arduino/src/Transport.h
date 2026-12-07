#pragma once
// Byte transports for the node protocol (ports of TCPServerSocketRadio and
// UARTRadio in comms.py). Both are polled from the main loop, so no locking.

#include <Arduino.h>
#include <HardwareSerial.h>
#include <Network.h>
#include <NetworkClient.h>
#include <NetworkServer.h>

#include "Protocol.h"

class Transport {
public:
    explicit Transport(protocol::PacketDecoder::Handler handler) : decoder_(handler) {}
    virtual ~Transport() = default;

    virtual const char* name() const = 0;
    // Reads any waiting bytes and passes complete packets to the handler
    virtual void poll() = 0;
    virtual void send(const uint8_t* data, size_t length) = 0;

    // Frames, escapes and sends one packet
    void sendPacket(uint8_t commandId, const uint8_t* payload, size_t payloadLength);

protected:
    protocol::PacketDecoder decoder_;
};

// Single-client TCP server. A second client is rejected while one is connected.
class TcpTransport : public Transport {
public:
    TcpTransport(uint16_t port, protocol::PacketDecoder::Handler handler);

    const char* name() const override { return "tcp"; }
    void begin();
    void poll() override;
    void send(const uint8_t* data, size_t length) override;
    bool isClientConnected() { return client_.connected(); }
    // Closes the connection to the current client, if there is one
    void disconnectClient() {
        if (client_) dropClient();
    }

private:
    void dropClient();

    NetworkServer server_;
    NetworkClient client_;
    bool started_ = false;
};

class UartTransport : public Transport {
public:
    UartTransport(HardwareSerial& serial, protocol::PacketDecoder::Handler handler);

    const char* name() const override { return "uart"; }
    void begin(uint32_t baud, int rxPin, int txPin);
    void poll() override;
    void send(const uint8_t* data, size_t length) override;

private:
    HardwareSerial& serial_;
};
