using SupportDesk.Application.Abstractions;

namespace SupportDesk.Application.Services;

/// <summary>Detects auto-replies, out-of-office and delivery failure messages so
/// SupportDesk never answers them (mail loop protection).</summary>
public static class AutomatedEmailDetector
{
    private static readonly string[] AutomatedFromPrefixes =
    [
        "mailer-daemon@", "postmaster@", "no-reply@", "noreply@", "donotreply@", "do-not-reply@", "bounce@", "bounces@",
    ];

    private static readonly string[] AutomatedSubjectMarkers =
    [
        "out of office", "automatic reply", "auto-reply", "autoreply", "auto reply",
        "delivery status notification", "undeliverable", "delivery failure", "mail delivery failed",
        "abwesenheitsnotiz", "réponse automatique",
    ];

    public static bool IsAutomated(IncomingEmail email)
    {
        if (email.Headers.TryGetValue("Auto-Submitted", out var autoSubmitted) &&
            !string.Equals(autoSubmitted.Trim(), "no", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (email.Headers.ContainsKey("X-Autoreply") || email.Headers.ContainsKey("X-Autorespond"))
        {
            return true;
        }

        if (email.Headers.TryGetValue("Precedence", out var precedence) &&
            (precedence.Contains("bulk", StringComparison.OrdinalIgnoreCase) ||
             precedence.Contains("auto_reply", StringComparison.OrdinalIgnoreCase) ||
             precedence.Contains("junk", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (email.Headers.TryGetValue("X-Failed-Recipients", out _))
        {
            return true;
        }

        var from = email.From.Address.ToLowerInvariant();
        if (AutomatedFromPrefixes.Any(p => from.StartsWith(p, StringComparison.Ordinal)))
        {
            return true;
        }

        var subject = email.Subject?.ToLowerInvariant() ?? string.Empty;
        return AutomatedSubjectMarkers.Any(m => subject.Contains(m, StringComparison.Ordinal));
    }
}
