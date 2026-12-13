using EventDbLite.Aggregates;

namespace NaeTime.Online.Web.Domain;

public class Club : AggregateRoot<Guid>
{
    private readonly HashSet<string> _organisers = [];

    public IReadOnlyCollection<string> Organisers => _organisers;

    public Club()
    {
    }

    public Club(Guid id, string name, string slug, string? description, string timeZoneId, string userId, string userName)
    {
        Raise(new ClubCreated(id, name, slug, description, timeZoneId, userId, userName, DateTime.UtcNow));
        Raise(new ClubOrganiserAdded(id, userId, userName));
    }

    public void ChangeDetails(string name, string? description, string timeZoneId) => Raise(new ClubDetailsChanged(Id, name, description, timeZoneId));

    public void AddOrganiser(string userId, string userName)
    {
        if (!_organisers.Contains(userId))
        {
            Raise(new ClubOrganiserAdded(Id, userId, userName));
        }
    }

    public void RemoveOrganiser(string userId)
    {
        if (!_organisers.Contains(userId))
        {
            return;
        }
        if (_organisers.Count == 1)
        {
            throw new InvalidOperationException("A club needs at least one organiser.");
        }
        Raise(new ClubOrganiserRemoved(Id, userId));
    }

    private void When(ClubCreated created) => Id = created.ClubId;
    private void When(ClubOrganiserAdded added) => _organisers.Add(added.UserId);
    private void When(ClubOrganiserRemoved removed) => _organisers.Remove(removed.UserId);
}
