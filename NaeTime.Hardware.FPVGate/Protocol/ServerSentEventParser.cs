using System.Text;

namespace NaeTime.Hardware.FPVGate.Protocol;

/// <summary>A server-sent event: its name ("message" if it doesn't have one) and its data.</summary>
internal readonly record struct ServerSentEvent(string Event, string Data);

/// <summary>
/// Puts server-sent events (text/event-stream) back together from the lines of the stream. Each event is its "event:" and "data:"
/// lines, ended by a blank line; comments (lines starting ':') and other fields (id, retry) are ignored.
/// </summary>
internal sealed class ServerSentEventParser
{
    private string? _event;
    private StringBuilder? _data;

    /// <param name="line">A line of the stream, without its line ending.</param>
    /// <returns>The event the line ends, if it ends one.</returns>
    public ServerSentEvent? AddLine(string line)
    {
        if (line.Length == 0)
        {
            ServerSentEvent? completed = _data is null ? null : new ServerSentEvent(_event ?? "message", _data.ToString());
            _event = null;
            _data = null;
            return completed;
        }

        if (line[0] == ':')
        {
            return null;
        }

        int colon = line.IndexOf(':');
        string field = colon < 0 ? line : line[..colon];
        string value = colon < 0 ? string.Empty : line[(colon + 1)..];
        if (value.StartsWith(' '))
        {
            value = value[1..];
        }

        switch (field)
        {
            case "event":
                _event = value;
                break;
            case "data":
                if (_data is null)
                {
                    _data = new StringBuilder(value);
                }
                else
                {
                    _data.Append('\n').Append(value);
                }
                break;
        }
        return null;
    }
}
