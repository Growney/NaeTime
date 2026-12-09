public enum RecordType : ushort
{
    TUNE_LANE = 0x01,
    CONFIGURE_NODE = 0x02,
    NODE_STATUS = 0x03,
    CONFIGURE_LANE_ENTRY_THRESHOLD = 0x04,
    CONFIGURE_LANE_EXIT_THRESHOLD = 0x05,
    CONFIGURE_LANE_ENABLED = 0x06,
    REQUEST_LANE_CONFIGURATIONS = 0x07,
    LANE_PASS_EVENT = 0x08,
    CONFIGURE_LANE_PASS_COLOUR = 0x09,
    CONFIGURE_ADC_ATTENUATION = 0x0A,
    REQUEST_NODE_CONFIGURATION = 0x0B,
    REQUEST_MODULE_CONFIGURATION = 0x0C,
    CONFIGURE_MODULE_LANES = 0x0D,
    // Payload: sequence(4). RESPONSE: sequence(4) boot_id(4) received_us(8) sent_us(8)
    TIME_SYNC = 0x0E,
    // Payload: lane(1) settings(13), see NaeTimeNodeDetectionProtocol. ACK/ERROR echo it.
    CONFIGURE_LANE_DETECTION = 0x0F,
    // Payload: lane_mask(1). RESPONSE: for each existing lane in the mask: lane(1) settings(13)
    REQUEST_LANE_DETECTION = 0x10,
    // Sent by the node with every status: current_us(8) boot_id(4) lane_count(1) then for each enabled lane:
    // lane(1) activity(1) flags(1) empty(2) floor(2) noise(2) movement(2) typical(2) entry(2) exit(2) peak(2)
    LANE_DETECTION_STATUS = 0x11,
    // A peak the node didn't count as a pass: lane(1) verdict(1) start_us(8) end_us(8) boot_id(4) pass_us(8) peak_us(8) peak(2) floor(2) typical(2)
    LANE_PEAK_REJECTED = 0x12,
    // Payload: lane(1). ACK/ERROR echo it.
    RESET_LANE_DETECTION = 0x13,

    RESPONSE = 0xFC,
    STATUS = 0xFD,
    ERROR = 0xFE,
    ACK = 0xFF
};