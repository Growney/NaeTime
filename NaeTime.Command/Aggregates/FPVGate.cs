using EventDbLite.Aggregates;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;

namespace NaeTime.Command.Aggregates;

/// <summary>An FPVGate as a whole: how it's reached and how many lanes (receiver nodes) it has. Its lanes are <see cref="FPVGateLane"/>s.</summary>
public class FPVGate : AggregateRoot<Guid>
{
    private string? _name;
    private string? _address;
    private byte _lanes;

    public FPVGate() { }

    public FPVGate(Guid id, string name, string host, ushort port, byte lanes)
    {
        if (lanes == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lanes), "A gate has at least one lane");
        }

        Raise(new FPVGateNetworkDeviceRegistered(id, name, ValidHost(host), port, lanes));
        Raise(new TimerRenamed(id, name));
    }

    private void When(FPVGateNetworkDeviceRegistered e)
    {
        Id = e.TimerId;
        _name = e.Name;
        _address = $"{e.Host}:{e.Port}";
        _lanes = e.Lanes;
    }

    private void When(FPVGateNetworkConfigurationChanged e) => _address = $"{e.Host}:{e.Port}";
    private void When(FPVGateRenamed e) => _name = e.Name;
    private void When(FPVGateLaneCountChanged e) => _lanes = e.Lanes;

    public void ConfigureNetwork(string host, ushort port)
    {
        host = ValidHost(host);
        if (_address == $"{host}:{port}")
        {
            return;
        }
        Raise(new FPVGateNetworkConfigurationChanged(Id, host, port));
    }

    public void Rename(string name)
    {
        if (_name == name)
        {
            return;
        }
        Raise(new FPVGateRenamed(Id, name));
        Raise(new TimerRenamed(Id, name));
    }

    /// <summary>
    /// Records the number of nodes the gate reported. Returns true if it changed.
    /// </summary>
    public bool ConfirmLaneCount(byte lanes)
    {
        if (lanes == 0 || lanes == _lanes)
        {
            return false;
        }

        Raise(new FPVGateLaneCountChanged(Id, lanes));
        return true;
    }

    public void MarkAsConnected()
    {
        Raise(new FPVGateTimerConnected(Id));
        Raise(new FPVGateConfigurationUnconfirmed(Id, _lanes));
        Raise(new TimerConnected(Id));
    }

    public void MarkAsDisconnected()
    {
        Raise(new FPVGateTimerDisconnected(Id));
        Raise(new FPVGateConfigurationUnconfirmed(Id, _lanes));
        Raise(new TimerDisconnected(Id));
    }

    /// <summary>What the gate has is read from it again, as it is when it connects.</summary>
    public void MarkConfigurationUnconfirmed() => Raise(new FPVGateConfigurationUnconfirmed(Id, _lanes));

    // The host can be an IP address or a domain name
    private static string ValidHost(string host)
    {
        string? error = NetworkHost.GetValidationError(host);
        if (error != null)
        {
            throw new ArgumentException(error, nameof(host));
        }
        return NetworkHost.Normalize(host);
    }
}
