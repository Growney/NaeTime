#include "Transport.h"

#include <driver/gpio.h>

#include "NodeConfig.h"

void Transport::sendPacket(uint8_t commandId, const uint8_t* payload, size_t payloadLength) {
    uint8_t buffer[protocol::MAX_ESCAPED_SIZE];
    const size_t length = protocol::buildPacket(commandId, payload, payloadLength, buffer);
    if (length == 0) {
        log_e("Payload too large for command 0x%02X", commandId);
        return;
    }
    send(buffer, length);
}

// --- TCP ---------------------------------------------------------------------

TcpTransport::TcpTransport(uint16_t port, protocol::PacketDecoder::Handler handler)
    : Transport(handler), server_(port) {}

void TcpTransport::begin() {
    server_.begin();
    server_.setNoDelay(true);
    started_ = true;
    log_i("TCP server listening on port %u", unsigned(node::TCP_PORT));
}

void TcpTransport::poll() {
    if (!started_) return;

    NetworkClient incoming = server_.accept();
    if (incoming) {
        if (client_.connected()) {
            Serial.printf("Rejecting connection from %s - client already connected\n",
                          incoming.remoteIP().toString().c_str());
            incoming.stop();
        } else {
            client_ = incoming;
            client_.setNoDelay(true);
            Serial.printf("Client connected from: %s\n", client_.remoteIP().toString().c_str());
        }
    }

    if (!client_) return;
    if (!client_.connected()) {
        dropClient();
        return;
    }

    uint8_t buffer[1024];
    int available = client_.available();
    while (available > 0) {
        const int count = client_.read(buffer, min(available, int(sizeof(buffer))));
        if (count <= 0) break;
        decoder_.processBytes(buffer, size_t(count));
        available = client_.available();
    }
}

void TcpTransport::send(const uint8_t* data, size_t length) {
    if (!client_ || !client_.connected()) return;
    if (client_.write(data, length) != length) {
        Serial.println("Failed to send to client");
        dropClient();
    }
}

void TcpTransport::dropClient() {
    Serial.println("Client disconnected");
    client_.stop();
    client_ = NetworkClient();
}

// --- UART ----------------------------------------------------------------------

UartTransport::UartTransport(HardwareSerial& serial, protocol::PacketDecoder::Handler handler)
    : Transport(handler), serial_(serial) {}

void UartTransport::begin(uint32_t baud, int rxPin, int txPin) {
    serial_.begin(baud, SERIAL_8N1, rxPin, txPin);
    // The MicroPython node pulled RX down so a disconnected UI board reads idle-low
    gpio_pulldown_en(gpio_num_t(rxPin));
}

void UartTransport::poll() {
    uint8_t buffer[256];
    int available = serial_.available();
    while (available > 0) {
        const size_t count = serial_.read(buffer, min(available, int(sizeof(buffer))));
        if (count == 0) break;
        if (node::DEBUG_UART_BYTES) {
            Serial.print("UART received:");
            for (size_t i = 0; i < count; ++i) Serial.printf(" %02X", buffer[i]);
            Serial.println();
        }
        decoder_.processBytes(buffer, count);
        available = serial_.available();
    }
}

void UartTransport::send(const uint8_t* data, size_t length) {
    if (node::DEBUG_UART_BYTES) {
        Serial.print("UART sending:");
        for (size_t i = 0; i < length; ++i) Serial.printf(" %02X", data[i]);
        Serial.println();
    }
    serial_.write(data, length);
    serial_.flush();
}
