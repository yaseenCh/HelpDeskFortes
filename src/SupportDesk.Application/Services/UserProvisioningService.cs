using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Finds or creates the local user record for an authenticated principal
/// (Entra ID or development login) and keeps role membership in sync.</summary>
public class UserProvisioningService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;

    public UserProvisioningService(IApplicationDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<User> EnsureUserAsync(string? externalObjectId, string email, string displayName, bool isAdmin, CancellationToken ct)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await _db.Users
            .Include(u => u.Roles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u =>
                (externalObjectId != null && u.ExternalObjectId == externalObjectId) ||
                u.Email == normalizedEmail, ct);

        if (user is null)
        {
            user = new User
            {
                ExternalObjectId = externalObjectId,
                Email = normalizedEmail,
                DisplayName = displayName,
                IsActive = true,
                CreatedAtUtc = _clock.UtcNow,
                CreatedBy = "auth",
            };
            _db.Users.Add(user);
        }
        else
        {
            user.ExternalObjectId ??= externalObjectId;
            user.DisplayName = displayName;
        }

        var consultantRole = await GetOrCreateRoleAsync(Role.Consultant, ct);
        if (!user.Roles.Any(r => r.Role?.Name == Role.Consultant || r.RoleId == consultantRole.Id))
        {
            _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = consultantRole.Id });
        }

        var adminRole = await GetOrCreateRoleAsync(Role.Admin, ct);
        var hasAdmin = user.Roles.Any(r => r.Role?.Name == Role.Admin || r.RoleId == adminRole.Id);
        if (isAdmin && !hasAdmin)
        {
            _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = adminRole.Id });
        }

        await _db.SaveChangesAsync(ct);
        return user;
    }

    public async Task<bool> IsAdminAsync(Guid userId, CancellationToken ct)
        => await _db.UserRoles.AsNoTracking()
            .AnyAsync(r => r.UserId == userId && r.Role!.Name == Role.Admin, ct);

    private async Task<Role> GetOrCreateRoleAsync(string name, CancellationToken ct)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Name == name, ct);
        if (role is null)
        {
            role = new Role { Name = name };
            _db.Roles.Add(role);
        }

        return role;
    }
}
