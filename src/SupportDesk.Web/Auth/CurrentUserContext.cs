using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using SupportDesk.Application.Abstractions;

namespace SupportDesk.Web.Auth;

/// <summary>Claim types used by SupportDesk cookies.</summary>
public static class SupportDeskClaims
{
    public const string UserId = "sd_uid";
}

/// <summary>Scoped holder for the current principal. Populated from HttpContext for
/// regular requests (SSR, APIs) and from the circuit for interactive Blazor.</summary>
public class CurrentUserContext : ICurrentUser
{
    public ClaimsPrincipal? Principal { get; set; }

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId =>
        Guid.TryParse(Principal?.FindFirstValue(SupportDeskClaims.UserId), out var id) ? id : null;

    public string? Email => Principal?.FindFirstValue(ClaimTypes.Email)
        ?? Principal?.FindFirstValue("preferred_username");

    public string DisplayName => Principal?.FindFirstValue(ClaimTypes.Name)
        ?? Principal?.Identity?.Name
        ?? "Unknown";

    public bool IsAdmin => Principal?.IsInRole("Admin") == true;

    public string AuditName => Email ?? DisplayName;
}

/// <summary>Captures the authenticated user when an interactive Blazor circuit opens,
/// so scoped application services see the same identity as during SSR.</summary>
public class UserCircuitHandler : CircuitHandler
{
    private readonly AuthenticationStateProvider _authenticationStateProvider;
    private readonly CurrentUserContext _currentUser;

    public UserCircuitHandler(AuthenticationStateProvider authenticationStateProvider, CurrentUserContext currentUser)
    {
        _authenticationStateProvider = authenticationStateProvider;
        _currentUser = currentUser;
    }

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await _authenticationStateProvider.GetAuthenticationStateAsync();
        _currentUser.Principal = state.User;
        _authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    private async void OnAuthenticationStateChanged(Task<AuthenticationState> task)
    {
        var state = await task;
        _currentUser.Principal = state.User;
    }
}
