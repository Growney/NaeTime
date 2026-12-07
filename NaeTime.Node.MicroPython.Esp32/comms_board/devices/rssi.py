import machine
from devices import filters

# Indexed by the attenuation value sent over the protocol. Higher attenuation
# widens the input voltage range (roughly 0-0.95V, 0-1.25V, 0-1.75V, 0-3V) so a
# strong RX5808 RSSI signal doesn't saturate the ADC, at the cost of resolution.
ADC_ATTENUATIONS = (
    machine.ADC.ATTN_0DB,
    machine.ADC.ATTN_2_5DB,
    machine.ADC.ATTN_6DB,
    machine.ADC.ATTN_11DB,
)
DEFAULT_ADC_ATTENUATION = 3  # 11dB, widest range so strong indoor signals don't saturate

def is_valid_attenuation(attenuation):
    return 0 <= attenuation < len(ADC_ATTENUATIONS)

class ADCReader:
    def __init__(self, pin, sample_rate, cutoff_frequency, attenuation=DEFAULT_ADC_ATTENUATION):
        self.pin = pin
        self.adc = machine.ADC(machine.Pin(pin))
        self.set_attenuation(attenuation)
        self.adc.width(machine.ADC.WIDTH_12BIT)
        self.filter = filters.LowPassFilter(cutoff_frequency, sample_rate)
        self._injected = []
        self._last_raw = 0

    @property
    def attenuation(self):
        return self._attenuation

    def set_attenuation(self, attenuation):
        if not is_valid_attenuation(attenuation):
            raise ValueError("Invalid ADC attenuation: " + str(attenuation))
        self.adc.atten(ADC_ATTENUATIONS[attenuation])
        self._attenuation = attenuation

    @property
    def last_raw_value(self):
        """The most recent raw (pre-filter) reading."""
        return self._last_raw

    @property
    def is_simulating(self):
        return len(self._injected) > 0

    def inject_raw_values(self, values):
        """Replace the next len(values) ADC samples with the given raw values.
        They go through the same filter as real samples, so the rest of the
        pipeline can't tell them apart from hardware readings."""
        self._injected = list(values)

    def read_value(self):
        if self._injected:
            raw_value = self._injected.pop(0)
        else:
            raw_value = self.adc.read_u16()
        self._last_raw = raw_value
        filtered = self.filter.get_value(raw_value)
        return filtered


class Peak:
    def __init__(self, start, end):
        self.start = start
        self.end = end

    def __repr__(self):
        return f"Peak(start={self.start}, end={self.end})"

class PeakDetector:
    def __init__(self, entry_threshold, exit_threshold):
        """
        Initialize the Peak Detector.

        :param entry_threshold: The threshold to detect the start of a peak.
        :param exit_threshold: The threshold to detect the end of a peak.
        """
        self._entry_threshold = entry_threshold
        self._exit_threshold = exit_threshold
        self.in_peak = False
        self.peak_start_time = None

    @property 
    def entry_threshold(self):
        return self._entry_threshold
    
    @entry_threshold.setter
    def entry_threshold(self, value):
        self._entry_threshold = value
    
    @property
    def exit_threshold(self):
        return self._exit_threshold
    
    @exit_threshold.setter
    def exit_threshold(self, value):
        self._exit_threshold = value
    
    def add_reading(self, rssi, time):
        """
        Add an RSSI reading and check for peaks.

        :param rssi: The current RSSI reading.
        :param time: The time of the RSSI reading.
        :return: 0 if outside a peak, 1 if a peak is entered, 2 if inside a peak, 3 if a value leaves a peak.
        """

        if not self.in_peak and rssi > self._entry_threshold:
            self.in_peak = True
            self.peak_start_time = time
            return 1

        if self.in_peak:
            if rssi < self._exit_threshold:
                self.in_peak = False
                return 3
            else:
                return 2
            
        return 0