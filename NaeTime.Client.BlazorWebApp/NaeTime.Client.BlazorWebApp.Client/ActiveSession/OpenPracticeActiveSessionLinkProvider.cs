using MudBlazor;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.ActiveSession;

public class OpenPracticeActiveSessionLinkProvider : IActiveSessionLinkProvider
{
    public SessionType SessionType => SessionType.OpenPractice;

    public string SessionTypeName => "Open practice";

    public IReadOnlyList<ActiveSessionLink> GetLinks(Session session) =>
    [
        new("Marshalling", Icons.Material.Filled.SportsScore, $"/open-practice/{session.Id}/marshal"),
        new("Results", Icons.Material.Filled.Leaderboard, $"/open-practice/{session.Id}/results"),
    ];
}
