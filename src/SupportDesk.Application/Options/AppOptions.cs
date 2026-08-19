using System.ComponentModel.DataAnnotations;

namespace SupportDesk.Application.Options;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>When true the host applies pending EF migrations at startup.</summary>
    public bool ApplyMigrationsAtStartup { get; set; } = true;
}

public sealed class MicrosoftGraphOptions
{
    public const string SectionName = "MicrosoftGraph";

    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://graph.microsoft.com/v1.0";
    public string TokenEndpointTemplate { get; set; } = "https://login.microsoftonline.com/{0}/oauth2/v2.0/token";

    /// <summary>Public HTTPS url Graph posts change notifications to. Required only in GraphWebhook mode.</summary>
    public string? NotificationUrl { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(TenantId) &&
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);
}

public sealed class MailboxOptions
{
    public const string SectionName = "Mailbox";

    /// <summary>Default shared mailbox, e.g. support@company.com. Seeded into the database on first run.</summary>
    public string SupportMailbox { get; set; } = string.Empty;
    public string DisplayName { get; set; } = "Support";
}

public enum EmailProcessingMode
{
    Polling = 0,
    GraphWebhook = 1,
}

public sealed class EmailProcessingOptions
{
    public const string SectionName = "EmailProcessing";

    public EmailProcessingMode Mode { get; set; } = EmailProcessingMode.Polling;

    [Range(5, 3600)]
    public int PollingIntervalSeconds { get; set; } = 60;

    /// <summary>Reconciliation sweep interval; also runs in webhook mode as a safety net.</summary>
    [Range(30, 86400)]
    public int ReconciliationIntervalSeconds { get; set; } = 300;

    /// <summary>Renew Graph subscriptions when less than this many minutes remain.</summary>
    [Range(5, 4000)]
    public int SubscriptionRenewalLeadMinutes { get; set; } = 60;
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>"Local" or "S3".</summary>
    public string Provider { get; set; } = "Local";

    public string LocalRootPath { get; set; } = "data/attachments";

    public string? S3ServiceUrl { get; set; }
    public string? S3Bucket { get; set; }
    public string? S3AccessKey { get; set; }
    public string? S3SecretKey { get; set; }
    public bool S3ForcePathStyle { get; set; } = true;
}

public sealed class TicketOptions
{
    public const string SectionName = "Ticketing";

    [Required, RegularExpression("^[A-Za-z]{2,8}$")]
    public string TicketPrefix { get; set; } = "SUP";

    [Range(0, 365)]
    public int AutoCloseResolvedAfterDays { get; set; } = 5;

    public bool ReopenClosedTicketOnCustomerReply { get; set; } = true;

    public bool SendAutomaticAcknowledgement { get; set; } = true;
}

public sealed class SlaOptions
{
    public const string SectionName = "Sla";

    public bool PauseSlaWhenPendingCustomer { get; set; } = true;

    /// <summary>Tickets whose SLA due time is within this fraction of total target are "at risk".</summary>
    [Range(0.1, 1.0)]
    public double AtRiskThreshold { get; set; } = 0.8;
}

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>Key used to sign secure action tokens (HMAC). Must be set in production.</summary>
    public string TokenSigningKey { get; set; } = string.Empty;

    [Range(1, 90)]
    public int ResolveTokenValidityDays { get; set; } = 14;

    [Range(1, 500)]
    public int MaxAttachmentSizeMb { get; set; } = 25;

    /// <summary>Public base url of the web app used in email links, e.g. https://support.company.com.</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;

    public string[] BlockedAttachmentExtensions { get; set; } =
    [
        ".exe", ".dll", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".js", ".jar", ".msi", ".sh", ".reg", ".hta", ".lnk",
    ];
}

public sealed class BackgroundJobOptions
{
    public const string SectionName = "BackgroundJobs";

    [Range(1, 3600)]
    public int PollIntervalSeconds { get; set; } = 5;

    [Range(1, 20)]
    public int MaxAttempts { get; set; } = 8;

    /// <summary>Base delay for exponential backoff in seconds.</summary>
    [Range(1, 3600)]
    public int RetryBaseDelaySeconds { get; set; } = 30;
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>"Local" for email+password login, "Entra" for OpenID Connect against
    /// Microsoft Entra ID, "Development" for the seeded-user development login
    /// (refuses to start outside the Development environment).</summary>
    public string Mode { get; set; } = "Local";

    /// <summary>Initial password assigned to seeded local accounts. Users should change
    /// it (admins reset passwords on the Consultants page).</summary>
    public string SeedUserPassword { get; set; } = "ChangeMe@123";

    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public string CallbackPath { get; set; } = "/signin-oidc";

    /// <summary>Optional Entra group/app-role mapping to the Admin role.</summary>
    public string AdminRoleClaimValue { get; set; } = "SupportDesk.Admin";
}
