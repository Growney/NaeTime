namespace NaeTime.Events.Domain;

// The frequency a timer lane listens on, and the band it's from if it's one of a band's channels
public record TimerLaneFrequency(byte? BandId, int FrequencyInMHz);
