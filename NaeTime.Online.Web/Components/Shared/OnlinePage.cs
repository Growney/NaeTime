using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using NaeTime.Online.Web.Domain;
using NaeTime.Online.Web.Identity;
using System.Security.Claims;

namespace NaeTime.Online.Web.Components.Shared;

/// <summary>A page that knows who's signed in, so it can show organisers of a club more than everyone else.</summary>
public abstract class OnlinePage : ComponentBase
{
    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationState { get; set; }

    protected ClaimsPrincipal User { get; private set; } = new();
    protected string? UserId => User.GetUserId();
    protected bool IsSignedIn => User.Identity?.IsAuthenticated == true;

    /// <summary>Why the last command was refused, shown on the page.</summary>
    protected string? Error { get; set; }

    protected override async Task OnInitializedAsync()
    {
        if (AuthenticationState != null)
        {
            User = (await AuthenticationState).User;
        }
        await OnPageInitializedAsync();
    }

    protected virtual Task OnPageInitializedAsync() => Task.CompletedTask;

    protected bool IsOrganiser(ClubView club) => club.IsOrganiser(UserId);

    /// <summary>Runs a command, putting why it was refused in <see cref="Error"/>.</summary>
    protected async Task<bool> TryRun(Func<Task> command)
    {
        Error = null;
        try
        {
            await command();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Error = ex is ArgumentException { ParamName: string name } ? ex.Message.Replace($" (Parameter '{name}')", string.Empty) : ex.Message;
            return false;
        }
    }
}
