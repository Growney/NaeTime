// NaeTime comms board - Arduino port of comms_board/main.py
//
// Tasks:
//   rssi  (RssiSampler, high priority, core 1): continuous ADC -> filter -> pass detection
//   loop  (Arduino loop): TCP + UART commands, NodeStatus/pass sending, UI LEDs, settings
//
// The TCP and UART protocols match the MicroPython node, except that the network
// status and CONFIGURE_NETWORK packets carry an optional hostname at the end.

#include <Arduino.h>
#include <ESPmDNS.h>
#include <ETH.h>
#include <esp_ldo_regulator.h>
#include <esp_mac.h>
#include <esp_random.h>
#include <esp_timer.h>

#include <vector>

#include "ModuleLayout.h"
#include "NodeConfig.h"
#include "Protocol.h"
#include "RadioManager.h"
#include "RssiSampler.h"
#include "Rx5808.h"
#include "Settings.h"
#include "Transport.h"

namespace {

void handleCommand(Transport& transport, const protocol::Packet& packet);

TcpTransport tcp(node::TCP_PORT, [](const protocol::Packet& packet) { handleCommand(tcp, packet); });
UartTransport uart(Serial1, [](const protocol::Packet& packet) { handleCommand(uart, packet); });

RssiSampler sampler;
RadioManager radio(sampler);

// Which lanes each RX5808 module serves. Lanes from layout.laneCount up don't exist.
ModuleLayout layout;
LaneSettings lanes[node::LANE_COUNT];
DetectionSettings detection[node::LANE_COUNT];
bool dhcpEnabled = false;
char hostname[node::MAX_HOSTNAME_LENGTH + 1] = "";
bool mdnsStarted = false;
uint8_t nodeId = 1;
// Identifies this boot (see chooseBootId). Sent with every esp_timer time so the server knows when the clock started again.
uint32_t bootId = 0;
uint32_t transmitDelayMs = node::DEFAULT_TRANSMIT_DELAY_MS;

bool laneSavePending = false;
uint32_t laneSaveRequestedAt = 0;

uint32_t lastTransmitAt = 0;
uint32_t lastLedCheckAt = 0;
uint32_t ledLastSent = 0;
bool ledStateKnown = false;
bool ledWasConnected = false;
uint32_t lastStatsAt = 0;

esp_ldo_channel_handle_t rfLdo = nullptr;

// --- Helpers -------------------------------------------------------------------

IPAddress toIp(const uint8_t b[4]) { return IPAddress(b[0], b[1], b[2], b[3]); }

void fromIp(const IPAddress& ip, uint8_t out[4]) {
    for (int i = 0; i < 4; ++i) out[i] = ip[i];
}

bool isZero(const uint8_t b[4]) { return b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0; }

bool lanConnected() { return ETH.linkUp() && ETH.hasIP(); }

// The lane exists in the current module layout
bool validLane(int lane) { return layout.laneExists(lane); }

// The lane exists and is enabled, so it is sampled and reported
bool laneActive(int lane) { return validLane(lane) && lanes[lane].enabled; }

uint8_t activeLaneMask() {
    uint8_t mask = 0;
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) {
        if (laneActive(lane)) mask |= 1 << lane;
    }
    return mask;
}

void applyLaneEnables() {
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) sampler.setLaneEnabled(lane, laneActive(lane));
}

void printLayout() {
    Serial.printf("Module layout: %u lane(s)\n", layout.laneCount);
    for (int module = 0; module < node::MODULE_COUNT; ++module) {
        if (layout.lanesPerModule[module] == 0) continue;
        Serial.printf("  module %d: lanes", module);
        for (int i = 0; i < layout.lanesPerModule[module]; ++i) Serial.printf(" %u", layout.moduleLanes[module][i]);
        Serial.println();
    }
}

void applyLayout(const ModuleLayout& newLayout) {
    layout = newLayout;
    printLayout();
    uint16_t frequencies[node::LANE_COUNT];
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) frequencies[lane] = lanes[lane].frequencyMhz;
    radio.applyLayout(layout, frequencies);
    applyLaneEnables();
    // Lane numbers may now be on different modules: what each lane learned no longer applies
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) sampler.resetDetection(lane);
}

// Lane settings can change quickly (e.g. dragging a threshold slider), so
// they are written once no change has arrived for LANE_SAVE_DELAY_MS.
void requestLaneSave() {
    laneSavePending = true;
    laneSaveRequestedAt = millis();
}

void sendEcho(Transport& transport, uint8_t responseType, const protocol::Packet& packet) {
    uint8_t payload[1 + protocol::MAX_PAYLOAD_SIZE];
    payload[0] = packet.commandId;
    memcpy(&payload[1], packet.payload, packet.payloadSize);
    transport.sendPacket(responseType, payload, 1 + packet.payloadSize);
}

// ACK / ERROR echo the command id and its payload back, as in comms.py
void sendAck(Transport& transport, const protocol::Packet& packet) { sendEcho(transport, protocol::ACK, packet); }
void sendError(Transport& transport, const protocol::Packet& packet) { sendEcho(transport, protocol::ERROR, packet); }

void setUiLeds(const uint8_t colour[3], uint32_t durationMs) {
    uint8_t payload[7];
    protocol::Writer w(payload, sizeof(payload));
    w.u8(colour[0]);
    w.u8(colour[1]);
    w.u8(colour[2]);
    w.u32(durationMs);
    uart.sendPacket(protocol::SET_LED_COLOUR, payload, w.size());
}

void flashPassColour(const LaneSettings& lane) {
    if (!lane.flashesOnPass()) return;
    setUiLeds(lane.passColour, lane.passFlashMs);
    // While waiting for a connection, hold off the yellow resend until the
    // flash has finished, then restore yellow straight away.
    ledLastSent = millis() + lane.passFlashMs - node::LED_WAITING_RESEND_MS;
}

// --- Network -------------------------------------------------------------------

// ESP-IDF rejects a DNS server of 0.0.0.0, so fall back to the gateway or a public DNS
void usableDns(const uint8_t dns[4], const uint8_t gateway[4], uint8_t out[4]) {
    const uint8_t* source = !isZero(dns) ? dns : (!isZero(gateway) ? gateway : node::DEFAULT_DNS);
    memcpy(out, source, 4);
}

bool applyNetwork(const NetworkSettings& network) {
    if (network.dhcp) {
        dhcpEnabled = true;
        return ETH.config();  // no address = DHCP
    }
    dhcpEnabled = false;
    uint8_t dns[4];
    usableDns(network.dns, network.gateway, dns);
    return ETH.config(toIp(network.ip), toIp(network.gateway), toIp(network.subnet), toIp(dns));
}

// RFC 1123 label: 1..MAX_HOSTNAME_LENGTH of a-z, 0-9 and '-', not starting or ending with '-'
bool isValidHostname(const char* name, size_t length) {
    if (length == 0 || length > node::MAX_HOSTNAME_LENGTH) return false;
    if (name[0] == '-' || name[length - 1] == '-') return false;
    for (size_t i = 0; i < length; ++i) {
        const char c = name[i];
        if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) return false;
    }
    return true;
}

// naetimenode-xxxx, where xxxx is the last 2 bytes of the Ethernet MAC
void defaultHostname(char out[node::MAX_HOSTNAME_LENGTH + 1]) {
    uint8_t mac[6] = {};
    esp_read_mac(mac, ESP_MAC_ETH);
    snprintf(out, node::MAX_HOSTNAME_LENGTH + 1, "%s%02x%02x", node::HOSTNAME_PREFIX, mac[4], mac[5]);
}

void loadHostname() {
    char saved[node::MAX_HOSTNAME_LENGTH + 1] = "";
    if (settings::loadHostname(saved, sizeof(saved)) && isValidHostname(saved, strlen(saved))) {
        strcpy(hostname, saved);
    } else {
        defaultHostname(hostname);
    }
    Serial.printf("Hostname: %s\n", hostname);
}

// Advertises <hostname>.local and the node's TCP service. Restarted when the hostname changes.
void startMdns() {
    if (mdnsStarted) MDNS.end();
    mdnsStarted = MDNS.begin(hostname);
    if (!mdnsStarted) {
        Serial.println("mDNS failed to start");
        return;
    }
    MDNS.addService("naetime", "tcp", node::TCP_PORT);
    Serial.printf("mDNS: %s.local\n", hostname);
}

NetworkSettings defaultNetwork() {
    NetworkSettings network = {};
    network.dhcp = false;
    memcpy(network.ip, node::DEFAULT_IP, 4);
    memcpy(network.subnet, node::DEFAULT_SUBNET, 4);
    memcpy(network.gateway, node::DEFAULT_GATEWAY, 4);
    memcpy(network.dns, node::DEFAULT_DNS, 4);
    return network;
}

void onNetworkEvent(arduino_event_id_t event) {
    switch (event) {
        case ARDUINO_EVENT_ETH_START:
            ETH.setHostname(hostname);
            Serial.println("Ethernet started");
            break;
        case ARDUINO_EVENT_ETH_CONNECTED:
            Serial.println("Ethernet link up");
            break;
        case ARDUINO_EVENT_ETH_GOT_IP:
            Serial.printf("Ethernet IP: %s\n", ETH.localIP().toString().c_str());
            break;
        case ARDUINO_EVENT_ETH_DISCONNECTED:
            Serial.println("Ethernet link down");
            break;
        default:
            break;
    }
}

void startNetwork() {
    loadHostname();
    Network.onEvent(onNetworkEvent);
    if (!ETH.begin(ETH_PHY_IP101, node::ETH_PHY_ADDRESS, node::ETH_MDC_PIN, node::ETH_MDIO_PIN,
                   node::ETH_RESET_PIN, EMAC_CLK_EXT_IN)) {
        Serial.println("Ethernet failed to start");
        return;
    }

    NetworkSettings network;
    if (settings::loadNetwork(network)) {
        Serial.printf("Applying saved network configuration dhcp=%d ip=%s\n", network.dhcp,
                      toIp(network.ip).toString().c_str());
        if (!applyNetwork(network)) {
            // Never let a bad saved config stop the node from booting
            Serial.println("Failed to apply saved network config, using defaults");
            applyNetwork(defaultNetwork());
        }
    } else {
        Serial.println("No saved network config, using defaults");
        applyNetwork(defaultNetwork());
    }

    startMdns();
}

// --- Test detection ------------------------------------------------------------

// Raw samples that look like a quad flying past: rise from the current level to
// above the entry level, hold, then fall below the exit level.
// Returns an empty vector if the levels can't be crossed.
std::vector<uint16_t> buildTestSpike(int lane) {
    const int64_t baseline = sampler.lastRawValue(lane);
    const DetectorStatus status = sampler.detectionStatus(lane);
    const DetectionSettings& settings = detection[lane];

    int64_t peak;
    int64_t end;
    if (settings.automatic) {
        // As high as a typical pass (so it's accepted), then back to the floor.
        // The exit level is part way down from the peak, so the floor is below it.
        const int64_t height = max<int64_t>(status.typical, settings.minPeakHeight);
        peak = min<int64_t>(node::ADC_MAX, max<int64_t>(status.entry, int64_t(status.floor) + height) +
                                               int64_t(node::TEST_SPIKE_MARGIN));
        end = min<int64_t>(baseline, status.floor);
        if (peak <= status.entry) return {};
    } else {
        const int64_t entry = sampler.entryThreshold(lane);
        const int64_t exit = sampler.exitThreshold(lane);
        // A pass ends below both the exit and entry thresholds
        const int64_t leave = min(entry, exit);
        peak = min<int64_t>(node::ADC_MAX, max(entry, exit) + node::TEST_SPIKE_MARGIN);
        end = max<int64_t>(0, min<int64_t>(baseline, leave - int64_t(node::TEST_SPIKE_MARGIN)));
        if (peak <= entry || end >= leave) return {};
    }

    const uint32_t periodMs = max<uint32_t>(1, 1000 / node::LANE_SAMPLE_HZ);
    auto samples = [&](uint32_t durationMs) { return max<uint32_t>(2, durationMs / periodMs); };

    std::vector<uint16_t> values;
    const uint32_t rise = samples(node::TEST_SPIKE_RISE_MS);
    for (uint32_t i = 1; i <= rise; ++i) values.push_back(uint16_t(baseline + (peak - baseline) * int64_t(i) / int64_t(rise)));
    values.insert(values.end(), samples(node::TEST_SPIKE_HOLD_MS), uint16_t(peak));
    const uint32_t fall = samples(node::TEST_SPIKE_FALL_MS);
    for (uint32_t i = 1; i <= fall; ++i) values.push_back(uint16_t(peak + (end - peak) * int64_t(i) / int64_t(fall)));
    values.insert(values.end(), samples(node::TEST_SPIKE_TAIL_MS), uint16_t(end));
    return values;
}

// --- Commands ------------------------------------------------------------------

bool expectPayload(const protocol::Packet& packet, size_t size, const char* name) {
    if (packet.payloadSize == size) return true;
    Serial.printf("%s: expected %u payload bytes, got %u - ignored\n", name, unsigned(size),
                  unsigned(packet.payloadSize));
    return false;
}

void handleTuneLane(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 4, "TUNE_LANE")) return;
    const uint8_t lane = p.payload[0];
    const uint8_t bandId = p.payload[1];
    const uint16_t frequency = protocol::readU16(&p.payload[2]);
    Serial.printf("Tune command received Lane: %u Frequency: %u MHz Band: %u\n", lane, frequency, bandId);

    if (validLane(lane) && radio.tuneLane(lane, frequency)) {
        lanes[lane].bandId = bandId;
        lanes[lane].frequencyMhz = frequency;
        // Levels differ from frequency to frequency (and so do the drones on them)
        sampler.resetDetection(lane);
        requestLaneSave();
        Serial.println("Tune Successful");
        sendAck(t, p);
    } else {
        Serial.println("Tune Failed");
        sendError(t, p);
    }
}

void handleThreshold(Transport& t, const protocol::Packet& p, bool entry) {
    if (!expectPayload(p, 3, entry ? "CONFIGURE_LANE_ENTRY_THRESHOLD" : "CONFIGURE_LANE_EXIT_THRESHOLD")) return;
    const uint8_t lane = p.payload[0];
    const uint16_t threshold = protocol::readU16(&p.payload[1]);
    Serial.printf("Configure %s Threshold Lane: %u Threshold: %u\n", entry ? "Entry" : "Exit", lane, threshold);

    if (!validLane(lane)) {
        sendError(t, p);
        return;
    }
    if (entry) {
        sampler.setEntryThreshold(lane, threshold);
        lanes[lane].entryThreshold = threshold;
    } else {
        sampler.setExitThreshold(lane, threshold);
        lanes[lane].exitThreshold = threshold;
    }
    requestLaneSave();
    sendAck(t, p);
}

void handleLaneEnabled(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 2, "CONFIGURE_LANE_ENABLED")) return;
    const uint8_t lane = p.payload[0];
    const uint8_t enabled = p.payload[1];
    Serial.printf("Configure Lane Enabled Lane: %u Enabled: %u\n", lane, enabled);

    if (!validLane(lane)) {
        sendError(t, p);
        return;
    }
    lanes[lane].enabled = enabled == 1;
    sampler.setLaneEnabled(lane, laneActive(lane));
    requestLaneSave();
    sendAck(t, p);
}

void handlePassColour(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 6, "CONFIGURE_LANE_PASS_COLOUR")) return;
    const uint8_t lane = p.payload[0];
    const uint16_t flashMs = protocol::readU16(&p.payload[4]);
    Serial.printf("Configure Pass Colour Lane: %u RGB: (%u, %u, %u) Flash: %u ms\n", lane, p.payload[1], p.payload[2],
                  p.payload[3], flashMs);

    if (!validLane(lane)) {
        sendError(t, p);
        return;
    }
    lanes[lane].passColour[0] = p.payload[1];
    lanes[lane].passColour[1] = p.payload[2];
    lanes[lane].passColour[2] = p.payload[3];
    lanes[lane].passFlashMs = flashMs;
    requestLaneSave();
    sendAck(t, p);
}

void handleAdcAttenuation(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 1, "CONFIGURE_ADC_ATTENUATION")) return;
    const uint8_t attenuation = p.payload[0];
    Serial.printf("Configure ADC Attenuation: %u\n", attenuation);

    if (sampler.setAttenuation(attenuation)) {
        settings::saveAdcAttenuation(attenuation);
        sendAck(t, p);
    } else {
        sendError(t, p);
    }
}

void handleRequestNodeConfiguration(Transport& t) {
    Serial.println("Node Configuration Request Received");
    const uint8_t payload[2] = {protocol::REQUEST_NODE_CONFIGURATION, sampler.attenuation()};
    t.sendPacket(protocol::RESPONSE, payload, sizeof(payload));
}

void handleRequestLaneConfigurations(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 1, "REQUEST_LANE_CONFIGURATIONS")) return;
    Serial.println("Lane Configuration Request Received");
    const uint8_t laneMask = p.payload[0];

    uint8_t payload[2 + node::LANE_COUNT * 12];
    protocol::Writer w(payload, sizeof(payload));
    w.u8(protocol::REQUEST_LANE_CONFIGURATIONS);
    w.u8(activeLaneMask());
    // Only lanes that exist in the module layout are reported
    for (int lane = 0; lane < layout.laneCount; ++lane) {
        if (!(laneMask & (1 << lane))) continue;

        // Report what the receiver is actually tuned to if it differs from the saved value
        const uint16_t hardwareFrequency = radio.laneFrequency(lane);
        uint16_t frequency = lanes[lane].frequencyMhz;
        if (!Rx5808::registerFrequenciesMatch(frequency, hardwareFrequency)) frequency = hardwareFrequency;

        // 12 bytes per lane: band, frequency, entry, exit, pass colour r/g/b, pass flash ms
        w.u8(lanes[lane].bandId);
        w.u16(frequency);
        w.u16(lanes[lane].entryThreshold);
        w.u16(lanes[lane].exitThreshold);
        w.u8(lanes[lane].passColour[0]);
        w.u8(lanes[lane].passColour[1]);
        w.u8(lanes[lane].passColour[2]);
        w.u16(lanes[lane].passFlashMs);
    }
    t.sendPacket(protocol::RESPONSE, payload, w.size());
}

// The 13 setting bytes of CONFIGURE_LANE_DETECTION / REQUEST_LANE_DETECTION
constexpr size_t DETECTION_SETTINGS_SIZE = 13;

DetectionSettings readDetectionSettings(const uint8_t* p) {
    DetectionSettings settings;
    settings.automatic = p[0];
    settings.entryPercent = p[1];
    settings.exitPercent = p[2];
    settings.acceptPercent = p[3];
    settings.timingPercent = p[4];
    settings.minPeakHeight = protocol::readU16(&p[5]);
    settings.poweredMargin = protocol::readU16(&p[7]);
    settings.flyingMovement = protocol::readU16(&p[9]);
    settings.mergeMs = protocol::readU16(&p[11]);
    return settings;
}

void writeDetectionSettings(protocol::Writer& w, const DetectionSettings& settings) {
    w.u8(settings.automatic);
    w.u8(settings.entryPercent);
    w.u8(settings.exitPercent);
    w.u8(settings.acceptPercent);
    w.u8(settings.timingPercent);
    w.u16(settings.minPeakHeight);
    w.u16(settings.poweredMargin);
    w.u16(settings.flyingMovement);
    w.u16(settings.mergeMs);
}

void handleConfigureLaneDetection(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 1 + DETECTION_SETTINGS_SIZE, "CONFIGURE_LANE_DETECTION")) return;
    const uint8_t lane = p.payload[0];
    const DetectionSettings settings = readDetectionSettings(&p.payload[1]);
    Serial.printf(
        "Configure Detection Lane: %u %s entry %u%% exit %u%% accept %u%% timing %u%% min peak %u powered %u flying %u "
        "merge %u ms\n",
        lane, settings.automatic ? "automatic" : "manual", settings.entryPercent, settings.exitPercent,
        settings.acceptPercent, settings.timingPercent, settings.minPeakHeight, settings.poweredMargin,
        settings.flyingMovement, settings.mergeMs);

    if (!validLane(lane) || !settings.isValid()) {
        sendError(t, p);
        return;
    }
    detection[lane] = settings;
    sampler.setDetectionSettings(lane, settings);
    requestLaneSave();
    sendAck(t, p);
}

// Payload: lane_mask(1). Response: lane(1) settings(13) for each existing lane in the mask
void handleRequestLaneDetection(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 1, "REQUEST_LANE_DETECTION")) return;
    const uint8_t laneMask = p.payload[0];

    uint8_t payload[1 + node::LANE_COUNT * (1 + DETECTION_SETTINGS_SIZE)];
    protocol::Writer w(payload, sizeof(payload));
    w.u8(protocol::REQUEST_LANE_DETECTION);
    for (int lane = 0; lane < layout.laneCount; ++lane) {
        if (!(laneMask & (1 << lane))) continue;
        w.u8(uint8_t(lane));
        writeDetectionSettings(w, detection[lane]);
    }
    t.sendPacket(protocol::RESPONSE, payload, w.size());
}

void handleResetLaneDetection(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 1, "RESET_LANE_DETECTION")) return;
    const uint8_t lane = p.payload[0];
    Serial.printf("Reset Detection Lane: %u\n", lane);
    if (!validLane(lane)) {
        sendError(t, p);
        return;
    }
    sampler.resetDetection(lane);
    sendAck(t, p);
}

// Response: lane_count(1) module_count(1) lanes_per_module(module_count)
void handleRequestModuleConfiguration(Transport& t) {
    Serial.println("Module Configuration Request Received");
    uint8_t payload[3 + node::MODULE_COUNT];
    protocol::Writer w(payload, sizeof(payload));
    w.u8(protocol::REQUEST_MODULE_CONFIGURATION);
    w.u8(layout.laneCount);
    w.u8(node::MODULE_COUNT);
    w.bytes(layout.lanesPerModule, node::MODULE_COUNT);
    t.sendPacket(protocol::RESPONSE, payload, w.size());
}

// Payload: module_count(1) lanes_per_module(module_count). Modules past
// module_count have no lanes. Lane numbers are reassigned (see ModuleLayout.h).
void handleConfigureModuleLanes(Transport& t, const protocol::Packet& p) {
    if (p.payloadSize < 1 || p.payloadSize != size_t(1 + p.payload[0]) || p.payload[0] > node::MODULE_COUNT) {
        Serial.printf("CONFIGURE_MODULE_LANES: bad payload (%u bytes) - ignored\n", unsigned(p.payloadSize));
        sendError(t, p);
        return;
    }

    uint8_t lanesPerModule[node::MODULE_COUNT] = {};
    for (int module = 0; module < p.payload[0]; ++module) lanesPerModule[module] = p.payload[1 + module];

    if (!ModuleLayout::isValid(lanesPerModule)) {
        Serial.printf("CONFIGURE_MODULE_LANES: need 1 to %d lanes in total - ignored\n", node::LANE_COUNT);
        sendError(t, p);
        return;
    }
    if (!settings::saveModuleLanes(lanesPerModule)) {
        Serial.println("CONFIGURE_MODULE_LANES: failed to save to flash");
        sendError(t, p);
        return;
    }

    applyLayout(ModuleLayout::build(lanesPerModule));
    sendAck(t, p);

    // Lane numbers may now be on different modules and the lane count may have
    // changed. Dropping the server's connection makes it reconnect and read the
    // new layout, as it does on every connection.
    if (tcp.isClientConnected()) {
        Serial.println("Module layout changed - disconnecting the server so it reads the new lanes");
        tcp.disconnectClient();
    }
}

void handleTriggerTestDetection(Transport& t, const protocol::Packet& p) {
    if (!expectPayload(p, 1, "TRIGGER_TEST_DETECTION")) return;
    const uint8_t lane = p.payload[0];
    Serial.printf("Test detection requested on lane %u\n", lane);

    std::vector<uint16_t> spike;
    if (validLane(lane) && lanes[lane].enabled && !sampler.isSimulating(lane)) {
        spike = buildTestSpike(lane);
    }
    if (spike.empty()) {
        // Lane out of range, disabled, already simulating, or levels that
        // can't be crossed within the ADC range
        Serial.printf("Test detection rejected for lane %u\n", lane);
        sendError(t, p);
        return;
    }

    Serial.printf("Injecting %u sample spike into lane %u\n", unsigned(spike.size()), lane);
    if (sampler.injectRawValues(lane, std::move(spike))) {
        sendAck(t, p);
    } else {
        sendError(t, p);
    }
}

void handleConfigureNode(const protocol::Packet& p) {
    if (!expectPayload(p, 9, "CONFIGURE_NODE")) return;
    const int32_t transmitHz = protocol::readI32(&p.payload[1]);
    const int32_t pollingHz = protocol::readI32(&p.payload[5]);
    Serial.printf("Configure command received node=%u transmit=%d Hz polling=%d Hz\n", p.payload[0], int(transmitHz),
                  int(pollingHz));
    if (transmitHz <= 0 || pollingHz <= 0) {
        Serial.println("command error: Frequency must be greater than 0");
        return;
    }
    nodeId = p.payload[0];
    transmitDelayMs = max<uint32_t>(1, 1000 / uint32_t(transmitHz));
    // The ADC is paced by hardware at LANE_SAMPLE_HZ, so the polling rate is not used
    Serial.printf("Polling rate is fixed at %u Hz per lane by the ADC; requested %d Hz ignored\n",
                  unsigned(node::LANE_SAMPLE_HZ), int(pollingHz));
}

void handleQueryNetworkStatus(Transport& t) {
    const bool connected = lanConnected();
    Serial.printf("query: network status connected=%d dhcp=%d ip=%s\n", connected, dhcpEnabled,
                  ETH.localIP().toString().c_str());

    uint8_t ip[4], subnet[4], gateway[4];
    fromIp(ETH.localIP(), ip);
    fromIp(ETH.subnetMask(), subnet);
    fromIp(ETH.gatewayIP(), gateway);

    const size_t hostnameLength = strlen(hostname);
    uint8_t payload[16 + node::MAX_HOSTNAME_LENGTH];
    protocol::Writer w(payload, sizeof(payload));
    w.u8(protocol::QUERY_NETWORK_STATUS);
    w.u8(connected ? 1 : 0);
    w.u8(dhcpEnabled ? 1 : 0);
    w.bytes(ip, 4);
    w.bytes(subnet, 4);
    w.bytes(gateway, 4);
    w.u8(uint8_t(hostnameLength));
    w.bytes(reinterpret_cast<const uint8_t*>(hostname), hostnameLength);
    t.sendPacket(protocol::RESPONSE, payload, w.size());
}

// Payload: dhcp(1) ip(4) subnet(4) gateway(4) [hostname_length(1) hostname(n)]
// Without the hostname part (older UI boards) the hostname is left unchanged.
void handleConfigureNetwork(Transport& t, const protocol::Packet& p) {
    const bool hasHostname = p.payloadSize > 13;
    if (hasHostname) {
        const size_t length = p.payload[13];
        if (p.payloadSize != 14 + length) {
            Serial.printf("CONFIGURE_NETWORK: hostname length %u doesn't match payload %u - ignored\n",
                          unsigned(length), unsigned(p.payloadSize));
            sendError(t, p);
            return;
        }
        if (!isValidHostname(reinterpret_cast<const char*>(&p.payload[14]), length)) {
            Serial.println("CONFIGURE_NETWORK: invalid hostname - ignored");
            sendError(t, p);
            return;
        }
    } else if (!expectPayload(p, 13, "CONFIGURE_NETWORK")) {
        return;
    }

    char newHostname[node::MAX_HOSTNAME_LENGTH + 1];
    if (hasHostname) {
        memcpy(newHostname, &p.payload[14], p.payload[13]);
        newHostname[p.payload[13]] = '\0';
    } else {
        strcpy(newHostname, hostname);
    }
    const bool hostnameChanged = strcmp(newHostname, hostname) != 0;
    if (hostnameChanged) {
        Serial.printf("command: hostname %s -> %s\n", hostname, newHostname);
        if (!settings::saveHostname(newHostname)) {
            Serial.println("Failed to configure network while saving hostname to flash");
            sendError(t, p);
            return;
        }
        strcpy(hostname, newHostname);
        // Set before applying the network config, so a new DHCP request carries the new name
        ETH.setHostname(hostname);
    }

    NetworkSettings network = {};
    network.dhcp = p.payload[0] != 0;
    memcpy(network.ip, &p.payload[1], 4);
    memcpy(network.subnet, &p.payload[5], 4);
    memcpy(network.gateway, &p.payload[9], 4);
    uint8_t currentDns[4];
    fromIp(ETH.dnsIP(0), currentDns);
    usableDns(currentDns, network.gateway, network.dns);

    Serial.printf("command: configure network dhcp=%d ip=%s subnet=%s gateway=%s\n", network.dhcp,
                  toIp(network.ip).toString().c_str(), toIp(network.subnet).toString().c_str(),
                  toIp(network.gateway).toString().c_str());

    if (!applyNetwork(network)) {
        Serial.println("Failed to configure network while applying settings");
        sendError(t, p);
        return;
    }
    if (!settings::saveNetwork(network)) {
        Serial.println("Failed to configure network while saving to flash");
        sendError(t, p);
        return;
    }
    if (hostnameChanged) startMdns();
    Serial.println("Network configuration applied and saved");
    sendAck(t, p);
}

// Answered straight away with esp_timer when the request was handled and just before the answer is sent, so the server
// can map esp_timer onto its own clock to within half the round trip (see TIME_SYNC in Protocol.h).
void handleTimeSync(Transport& t, const protocol::Packet& p) {
    const uint64_t receivedUs = uint64_t(esp_timer_get_time());
    if (!expectPayload(p, 4, "TIME_SYNC")) return;

    uint8_t payload[1 + 4 + 4 + 8 + 8];
    protocol::Writer w(payload, sizeof(payload));
    w.u8(protocol::TIME_SYNC);
    w.bytes(p.payload, 4);  // sequence, echoed back as sent
    w.u32(bootId);
    w.u64(receivedUs);
    w.u64(uint64_t(esp_timer_get_time()));
    t.sendPacket(protocol::RESPONSE, payload, w.size());
}

void handleCommand(Transport& t, const protocol::Packet& p) {
    switch (p.commandId) {
        case protocol::TUNE_LANE: handleTuneLane(t, p); break;
        case protocol::CONFIGURE_NODE: handleConfigureNode(p); break;
        case protocol::CONFIGURE_LANE_ENTRY_THRESHOLD: handleThreshold(t, p, true); break;
        case protocol::CONFIGURE_LANE_EXIT_THRESHOLD: handleThreshold(t, p, false); break;
        case protocol::CONFIGURE_LANE_ENABLED: handleLaneEnabled(t, p); break;
        case protocol::CONFIGURE_LANE_PASS_COLOUR: handlePassColour(t, p); break;
        case protocol::CONFIGURE_ADC_ATTENUATION: handleAdcAttenuation(t, p); break;
        case protocol::REQUEST_NODE_CONFIGURATION: handleRequestNodeConfiguration(t); break;
        case protocol::REQUEST_LANE_CONFIGURATIONS: handleRequestLaneConfigurations(t, p); break;
        case protocol::REQUEST_MODULE_CONFIGURATION: handleRequestModuleConfiguration(t); break;
        case protocol::CONFIGURE_MODULE_LANES: handleConfigureModuleLanes(t, p); break;
        case protocol::QUERY_NETWORK_STATUS: handleQueryNetworkStatus(t); break;
        case protocol::CONFIGURE_NETWORK: handleConfigureNetwork(t, p); break;
        case protocol::TRIGGER_TEST_DETECTION: handleTriggerTestDetection(t, p); break;
        case protocol::TIME_SYNC: handleTimeSync(t, p); break;
        case protocol::CONFIGURE_LANE_DETECTION: handleConfigureLaneDetection(t, p); break;
        case protocol::REQUEST_LANE_DETECTION: handleRequestLaneDetection(t, p); break;
        case protocol::RESET_LANE_DETECTION: handleResetLaneDetection(t, p); break;
        default: Serial.printf("Unknown command received 0x%02X on %s\n", p.commandId, t.name()); break;
    }
}

// --- Periodic work -------------------------------------------------------------

void sendNodeStatus() {
    uint8_t payload[14 + node::LANE_COUNT * 11];
    protocol::Writer w(payload, sizeof(payload));

    w.u64(uint64_t(esp_timer_get_time()));
    w.u32(bootId);
    w.u8(layout.laneCount);
    w.u8(activeLaneMask());
    for (int lane = 0; lane < layout.laneCount; ++lane) {
        if (!laneActive(lane)) continue;
        const LaneReading reading = sampler.takeReport(lane);
        w.u8(uint8_t(lane));
        w.u64(reading.timeUs);
        w.u16(reading.rssi);
    }
    tcp.sendPacket(protocol::NODE_STATUS, payload, w.size());
}

// What each enabled lane's detector sees, so the server can show it (see LANE_DETECTION_STATUS)
void sendDetectionStatus() {
    uint8_t payload[13 + node::LANE_COUNT * 19];
    protocol::Writer w(payload, sizeof(payload));
    // The levels are as of each lane's latest sample, so close enough to now to be placed at it
    w.u64(uint64_t(esp_timer_get_time()));
    w.u32(bootId);
    w.u8(layout.laneCount);
    for (int lane = 0; lane < layout.laneCount; ++lane) {
        if (!laneActive(lane)) continue;
        const DetectorStatus status = sampler.detectionStatus(lane);
        uint8_t flags = 0;
        if (status.learning) flags |= 0x01;
        if (!detection[lane].automatic) flags |= 0x02;
        if (sampler.isSimulating(lane)) flags |= 0x04;
        w.u8(uint8_t(lane));
        w.u8(uint8_t(status.activity));
        w.u8(flags);
        w.u16(status.empty);
        w.u16(status.floor);
        w.u16(status.noise);
        w.u16(status.movement);
        w.u16(status.typical);
        w.u16(status.entry);
        w.u16(status.exit);
        w.u16(status.peak);
    }
    tcp.sendPacket(protocol::LANE_DETECTION_STATUS, payload, w.size());
}

const char* verdictName(PeakVerdict verdict) {
    switch (verdict) {
        case PeakVerdict::Accepted: return "accepted";
        case PeakVerdict::TooSmall: return "too small";
        case PeakVerdict::BelowTypical: return "below typical";
        case PeakVerdict::TooLong: return "too long";
    }
    return "unknown";
}

// Passes go out as LANE_PASS_EVENT, other peaks as LANE_PEAK_REJECTED
void processPeakEvents() {
    PeakEvent event;
    while (sampler.popPeakEvent(event)) {
        const PeakResult& r = event.result;
        const bool accepted = r.verdict == PeakVerdict::Accepted;
        Serial.printf("Peak Lane: %u %s Pass Count: %u Start: %llu End: %llu Pass: %llu Peak: %u (%llu) Floor: %u "
                      "Typical: %u\n",
                      event.lane, verdictName(r.verdict), event.passCount, r.startUs, r.endUs, r.passUs, r.peak,
                      r.peakUs, r.floor, r.typical);
        if (accepted && validLane(event.lane)) flashPassColour(lanes[event.lane]);

        uint8_t payload[45];
        protocol::Writer w(payload, sizeof(payload));
        w.u8(event.lane);
        if (accepted) {
            w.u16(event.passCount);
        } else {
            w.u8(uint8_t(r.verdict));
        }
        w.u64(r.startUs);
        w.u64(r.endUs);
        w.u32(bootId);
        w.u64(r.passUs);
        w.u64(r.peakUs);
        w.u16(r.peak);
        w.u16(r.floor);
        w.u16(r.typical);
        tcp.sendPacket(accepted ? protocol::LANE_PASS_EVENT : protocol::LANE_PEAK_REJECTED, payload, w.size());
    }
}

// Yellow while waiting for a TCP client, green for 3 s on connect, then off
void updateConnectionLeds(uint32_t now) {
    const bool connected = lanConnected() && tcp.isClientConnected();
    if (!ledStateKnown || connected != ledWasConnected) {
        if (connected) {
            Serial.printf("Client connected - LEDs green for %u ms\n", unsigned(node::LED_CONNECTED_DURATION_MS));
            setUiLeds(node::LED_GREEN, node::LED_CONNECTED_DURATION_MS);
        } else {
            Serial.println("Waiting for connection - LEDs yellow");
            setUiLeds(node::LED_YELLOW, 0);
        }
        ledStateKnown = true;
        ledWasConnected = connected;
        ledLastSent = now;
    } else if (!connected && int32_t(now - ledLastSent) >= int32_t(node::LED_WAITING_RESEND_MS)) {
        setUiLeds(node::LED_YELLOW, 0);
        ledLastSent = now;
    }
}

void printStats(uint32_t elapsedMs) {
    const SamplerStats stats = sampler.takeStats();
    Serial.printf("rssi: %u frames, busy %.2f%%, max frame %u us, overflows %u | lane Hz:",
                  unsigned(stats.frames), elapsedMs ? (stats.busyUs / 10.0) / elapsedMs : 0.0,
                  unsigned(stats.maxFrameUs), unsigned(stats.poolOverflows));
    for (int lane = 0; lane < node::LANE_COUNT; ++lane) {
        if (laneActive(lane)) {
            Serial.printf(" L%d=%u", lane, unsigned(stats.laneSamples[lane] * 1000ULL / max<uint32_t>(1, elapsedMs)));
        }
    }
    Serial.println();
}

void startRfPower() {
    esp_ldo_channel_config_t config = {};
    config.chan_id = node::RF_LDO_CHANNEL;
    config.voltage_mv = node::RF_LDO_MILLIVOLTS;
    const esp_err_t err = esp_ldo_acquire_channel(&config, &rfLdo);
    if (err != ESP_OK) {
        Serial.printf("Failed to enable LDO%d for the RF modules: %s\n", node::RF_LDO_CHANNEL, esp_err_to_name(err));
    }
}

// The boot id tells the server esp_timer started again, so times from before and after a restart are never compared.
// The P4 has no radio to feed the RNG, so the saved boot count is mixed in to make it different every boot.
void chooseBootId() {
    uint32_t bootCount = 0;
    const bool counted = settings::nextBootCount(bootCount);
    bootId = esp_random() ^ (bootCount * 2654435761u) ^ uint32_t(esp_timer_get_time());
    Serial.printf("Boot id: %08lx (boot count %lu%s)\n", (unsigned long)bootId, (unsigned long)bootCount,
                  counted ? "" : ", not saved");
}

}  // namespace

void setup() {
    Serial.begin(115200);
    delay(200);
    Serial.println("NaeTime comms board (Arduino)");

    startRfPower();
    chooseBootId();
    uart.begin(node::UI_UART_BAUD, node::UI_UART_RX_PIN, node::UI_UART_TX_PIN);
    startNetwork();

    Serial.println("Initializing Devices");
    if (settings::loadLanes(lanes)) {
        Serial.println("Applying saved lane configurations");
    } else {
        Serial.println("No saved lane config, using defaults");
        settings::defaultLanes(lanes);
    }

    uint8_t attenuation = node::DEFAULT_ADC_ATTENUATION;
    if (!settings::loadAdcAttenuation(attenuation) || !RssiSampler::isValidAttenuation(attenuation)) {
        attenuation = node::DEFAULT_ADC_ATTENUATION;
    }
    Serial.printf("ADC attenuation: %u\n", attenuation);

    if (!settings::loadDetection(detection)) {
        Serial.println("No saved detection settings, using automatic detection");
        for (DetectionSettings& settings : detection) settings = DetectionSettings::defaults();
    }

    for (int lane = 0; lane < node::LANE_COUNT; ++lane) {
        sampler.setEntryThreshold(lane, lanes[lane].entryThreshold);
        sampler.setExitThreshold(lane, lanes[lane].exitThreshold);
        sampler.setDetectionSettings(lane, detection[lane]);
    }

    Serial.println("Tuning Modules");
    if (!radio.begin()) {
        Serial.println("Radio task failed to start");
    }
    uint8_t lanesPerModule[node::MODULE_COUNT];
    if (settings::loadModuleLanes(lanesPerModule)) {
        applyLayout(ModuleLayout::build(lanesPerModule));
    } else {
        Serial.println("No saved module layout, using one lane per module");
        applyLayout(ModuleLayout::defaults());
    }

    if (!sampler.begin(attenuation)) {
        Serial.println("RSSI sampler failed to start");
    }
    Serial.println("Devices Initialized");

    tcp.begin();

    const uint32_t now = millis();
    lastTransmitAt = now;
    lastLedCheckAt = now;
    lastStatsAt = now;
    ledLastSent = now;
}

void loop() {
    tcp.poll();
    uart.poll();
    processPeakEvents();

    const uint32_t now = millis();

    if (now - lastTransmitAt >= transmitDelayMs) {
        lastTransmitAt = now;
        if (lanConnected()) {
            sendNodeStatus();
            sendDetectionStatus();
        }
    }

    if (now - lastLedCheckAt >= node::LED_LOOP_INTERVAL_MS) {
        lastLedCheckAt = now;
        updateConnectionLeds(now);
    }

    if (laneSavePending && now - laneSaveRequestedAt >= node::LANE_SAVE_DELAY_MS) {
        laneSavePending = false;
        Serial.println(settings::saveLanes(lanes) ? "Lane config saved" : "Failed to save lane config");
        Serial.println(settings::saveDetection(detection) ? "Detection settings saved"
                                                          : "Failed to save detection settings");
    }

    if (now - lastStatsAt >= node::STATS_PRINT_INTERVAL_MS) {
        printStats(now - lastStatsAt);
        lastStatsAt = now;
    }

    delay(1);
}
