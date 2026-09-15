namespace NaeTime.Announcer.Models;
public record class Announcement(string Message, IDictionary<string,object> Data);
