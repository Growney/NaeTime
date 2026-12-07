using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.ActiveSession;

/// <summary>
/// Supplies the menu bar quick links for one type of session. Register an implementation for each
/// <see cref="SessionType"/> that should be reachable from the active session menu.
/// </summary>
public interface IActiveSessionLinkProvider
{
    SessionType SessionType { get; }

    /// <summary>
    /// A short, human readable name for the session type, e.g. "Open practice".
    /// </summary>
    string SessionTypeName { get; }

    /// <summary>
    /// The links for the given session. The first link is used when the session name itself is clicked.
    /// </summary>
    IReadOnlyList<ActiveSessionLink> GetLinks(Session session);
}
