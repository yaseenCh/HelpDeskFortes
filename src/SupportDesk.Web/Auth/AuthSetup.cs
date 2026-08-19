using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SupportDesk.Application.Options;
using SupportDesk.Application.Services;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Web.Auth;

public static class AuthSetup
{
    public const string EntraScheme = "Entra";

    public static void AddSupportDeskAuthentication(this WebApplicationBuilder builder)
    {
        var authOptions = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        var developmentAuth = string.Equals(authOptions.Mode, "Development", StringComparison.OrdinalIgnoreCase);
        var localAuth = string.Equals(authOptions.Mode, "Local", StringComparison.OrdinalIgnoreCase);
        var entraAuth = !developmentAuth && !localAuth;

        // Development login must never be active outside the Development environment.
        if (developmentAuth && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "Auth:Mode=Development is only allowed in the Development environment. Use Auth:Mode=Local or Auth:Mode=Entra for production.");
        }

        if (entraAuth &&
            (string.IsNullOrWhiteSpace(authOptions.TenantId) || string.IsNullOrWhiteSpace(authOptions.ClientId)))
        {
            throw new InvalidOperationException(
                "Auth:Mode=Entra requires Auth:TenantId and Auth:ClientId. Use Auth:Mode=Local for email+password login.");
        }

        var authBuilder = builder.Services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = entraAuth
                    ? EntraScheme
                    : CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.LoginPath = developmentAuth ? "/dev-login" : localAuth ? "/login" : "/auth/challenge";
                options.AccessDeniedPath = "/access-denied";
                options.Cookie.Name = "SupportDesk.Auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest
                    : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromHours(10);
                options.SlidingExpiration = true;
            });

        if (entraAuth)
        {
            authBuilder.AddOpenIdConnect(EntraScheme, options =>
            {
                options.Authority = $"https://login.microsoftonline.com/{authOptions.TenantId}/v2.0";
                options.ClientId = authOptions.ClientId!;
                options.ClientSecret = authOptions.ClientSecret;
                options.CallbackPath = authOptions.CallbackPath;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.SaveTokens = false;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.TokenValidationParameters.NameClaimType = "name";
                options.TokenValidationParameters.RoleClaimType = "roles";
                options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;

                options.Events = new OpenIdConnectEvents
                {
                    // Provision the local user record and stamp SupportDesk claims onto the cookie.
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal!;
                        var provisioning = context.HttpContext.RequestServices.GetRequiredService<UserProvisioningService>();
                        var adminClaimValue = context.HttpContext.RequestServices
                            .GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value.AdminRoleClaimValue;

                        var oid = principal.FindFirstValue("oid")
                            ?? principal.FindFirstValue("http://schemas.microsoft.com/identity/claims/objectidentifier");
                        var email = principal.FindFirstValue("preferred_username")
                            ?? principal.FindFirstValue(ClaimTypes.Email)
                            ?? throw new InvalidOperationException("The Entra token contains no usable email/username claim.");
                        var name = principal.FindFirstValue("name") ?? email;
                        var isAdmin = principal.Claims.Any(c =>
                            (c.Type == "roles" || c.Type == ClaimTypes.Role) && c.Value == adminClaimValue);

                        var user = await provisioning.EnsureUserAsync(oid, email, name, isAdmin, context.HttpContext.RequestAborted);

                        var identity = new ClaimsIdentity();
                        identity.AddClaim(new Claim(SupportDeskClaims.UserId, user.Id.ToString()));
                        identity.AddClaim(new Claim(ClaimTypes.Email, user.Email));
                        identity.AddClaim(new Claim(ClaimTypes.Role, Role.Consultant));
                        if (isAdmin)
                        {
                            identity.AddClaim(new Claim(ClaimTypes.Role, Role.Admin));
                        }

                        principal.AddIdentity(identity);
                    },
                };
            });
        }

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("Admin", policy => policy.RequireRole(Role.Admin));
            options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
        });
    }

    /// <summary>Maps development-only login endpoints. Never mapped outside Development.</summary>
    public static void MapDevAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/auth/dev-login", async (HttpContext http, IServiceProvider services) =>
        {
            var form = await http.Request.ReadFormAsync();
            var email = form["email"].ToString().Trim().ToLowerInvariant();
            if (email.Length == 0)
            {
                return Results.Redirect("/dev-login");
            }

            var db = services.GetRequiredService<SupportDesk.Application.Abstractions.IApplicationDbContext>();
            var user = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .FirstOrDefaultAsync(db.Users, u => u.Email == email && u.IsActive && !u.IsDeleted);
            if (user is null)
            {
                return Results.Redirect("/dev-login?error=unknown");
            }

            var isAdmin = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .AnyAsync(db.UserRoles, r => r.UserId == user.Id && r.Role!.Name == Role.Admin);

            var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
            identity.AddClaim(new Claim(ClaimTypes.Name, user.DisplayName));
            identity.AddClaim(new Claim(ClaimTypes.Email, user.Email));
            identity.AddClaim(new Claim(SupportDeskClaims.UserId, user.Id.ToString()));
            identity.AddClaim(new Claim(ClaimTypes.Role, Role.Consultant));
            if (isAdmin)
            {
                identity.AddClaim(new Claim(ClaimTypes.Role, Role.Admin));
            }

            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            return Results.Redirect("/");
        }).AllowAnonymous().DisableAntiforgery();
    }

    public static void MapAuthEndpoints(this WebApplication app, string authMode)
    {
        if (string.Equals(authMode, "Entra", StringComparison.OrdinalIgnoreCase))
        {
            app.MapGet("/auth/challenge", (HttpContext http, string? returnUrl) =>
                Results.Challenge(
                    new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) },
                    [EntraScheme])).AllowAnonymous();
        }

        if (string.Equals(authMode, "Local", StringComparison.OrdinalIgnoreCase))
        {
            app.MapLocalLoginEndpoint();
        }

        app.MapPost("/auth/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/");
        }).DisableAntiforgery();
    }

    /// <summary>Email + password login against the local user table (PBKDF2 hashes).
    /// Roles come from the database; rate limited to slow down guessing.</summary>
    private static void MapLocalLoginEndpoint(this WebApplication app)
    {
        app.MapPost("/auth/login", async (HttpContext http, IServiceProvider services) =>
        {
            var form = await http.Request.ReadFormAsync();
            var email = form["email"].ToString().Trim().ToLowerInvariant();
            var password = form["password"].ToString();
            if (email.Length == 0 || password.Length == 0)
            {
                return Results.Redirect("/login?error=1");
            }

            var db = services.GetRequiredService<SupportDesk.Application.Abstractions.IApplicationDbContext>();
            var hasher = services.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<SupportDesk.Domain.Entities.User>>();

            var user = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                db.Users, u => u.Email == email && u.IsActive && !u.IsDeleted);
            if (user?.PasswordHash is null)
            {
                return Results.Redirect("/login?error=1");
            }

            var result = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
            if (result == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)
            {
                return Results.Redirect("/login?error=1");
            }

            if (result == Microsoft.AspNetCore.Identity.PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = hasher.HashPassword(user, password);
                await db.SaveChangesAsync();
            }

            var isAdmin = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .AnyAsync(db.UserRoles, r => r.UserId == user.Id && r.Role!.Name == Role.Admin);

            var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
            identity.AddClaim(new Claim(ClaimTypes.Name, user.DisplayName));
            identity.AddClaim(new Claim(ClaimTypes.Email, user.Email));
            identity.AddClaim(new Claim(SupportDeskClaims.UserId, user.Id.ToString()));
            identity.AddClaim(new Claim(ClaimTypes.Role, Role.Consultant));
            if (isAdmin)
            {
                identity.AddClaim(new Claim(ClaimTypes.Role, Role.Admin));
            }

            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            return Results.Redirect("/");
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("public");
    }

    private static string SafeReturnUrl(string? returnUrl)
        => !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            ? returnUrl
            : "/";
}
