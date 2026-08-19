using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Issues and validates signed, expiring, single-use action tokens used in
/// customer-facing email links (e.g. "mark as resolved"). The raw token is
/// HMAC-signed and only its SHA-256 hash is persisted.</summary>
public class SecureTokenService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly SecurityOptions _options;

    public SecureTokenService(IApplicationDbContext db, IClock clock, IOptions<SecurityOptions> options)
    {
        _db = db;
        _clock = clock;
        _options = options.Value;
    }

    /// <summary>Creates a token for the given ticket action. Returned value goes into the email
    /// link; it is never stored in clear text. Caller owns SaveChanges.</summary>
    public string CreateToken(Guid ticketId, SecureActionType action)
    {
        var payload = $"{ticketId:N}.{(int)action}.{Guid.NewGuid():N}";
        var signature = Sign(payload);
        var token = Base64UrlEncode(Encoding.UTF8.GetBytes(payload)) + "." + signature;

        _db.SecureActionTokens.Add(new SecureActionToken
        {
            TicketId = ticketId,
            Action = action,
            TokenHash = Hash(token),
            CreatedAtUtc = _clock.UtcNow,
            ExpiresAtUtc = _clock.UtcNow.AddDays(_options.ResolveTokenValidityDays),
        });

        return token;
    }

    /// <summary>Validates signature, expiry and single-use; marks the token used on success.
    /// Returns the ticket id the token authorizes, or null when invalid.</summary>
    public async Task<Guid?> ConsumeAsync(string token, SecureActionType expectedAction, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 512)
        {
            return null;
        }

        var lastDot = token.LastIndexOf('.');
        if (lastDot <= 0)
        {
            return null;
        }

        var payloadPart = token[..lastDot];
        var signaturePart = token[(lastDot + 1)..];

        byte[] payloadBytes;
        try
        {
            payloadBytes = Base64UrlDecode(payloadPart);
        }
        catch (FormatException)
        {
            return null;
        }

        var payload = Encoding.UTF8.GetString(payloadBytes);
        var expectedSignature = Sign(payload);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(signaturePart),
                Encoding.UTF8.GetBytes(expectedSignature)))
        {
            return null;
        }

        var parts = payload.Split('.');
        if (parts.Length != 3 ||
            !Guid.TryParseExact(parts[0], "N", out var ticketId) ||
            !int.TryParse(parts[1], out var actionValue) ||
            (SecureActionType)actionValue != expectedAction)
        {
            return null;
        }

        var hash = Hash(token);
        var stored = await _db.SecureActionTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.TicketId == ticketId, ct);
        if (stored is null || stored.UsedAtUtc is not null || stored.ExpiresAtUtc < _clock.UtcNow)
        {
            return null;
        }

        stored.UsedAtUtc = _clock.UtcNow;
        return ticketId;
    }

    public async Task<int> DeleteExpiredAsync(CancellationToken ct)
    {
        var cutoff = _clock.UtcNow;
        return await _db.SecureActionTokens
            .Where(t => t.ExpiresAtUtc < cutoff)
            .ExecuteDeleteAsync(ct);
    }

    private string Sign(string payload)
    {
        if (string.IsNullOrWhiteSpace(_options.TokenSigningKey))
        {
            throw new InvalidOperationException("Security:TokenSigningKey is not configured.");
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.TokenSigningKey));
        return Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
    }

    private static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
