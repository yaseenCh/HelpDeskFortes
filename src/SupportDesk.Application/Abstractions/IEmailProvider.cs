namespace SupportDesk.Application.Abstractions;

public sealed record EmailAddress(string Address, string? Name = null);

public sealed record IncomingAttachmentInfo(
    string ProviderAttachmentId,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsInline);

/// <summary>Provider-neutral representation of an email fetched from the mailbox.</summary>
public sealed record IncomingEmail
{
    public required string ProviderMessageId { get; init; }
    public string? InternetMessageId { get; init; }
    public string? ConversationId { get; init; }
    public required EmailAddress From { get; init; }
    public IReadOnlyList<EmailAddress> To { get; init; } = [];
    public IReadOnlyList<EmailAddress> Cc { get; init; } = [];
    public string? Subject { get; init; }
    public string? HtmlBody { get; init; }
    public string? TextBody { get; init; }
    public string? InReplyTo { get; init; }
    public IReadOnlyList<string> References { get; init; } = [];
    public DateTimeOffset? ReceivedAtUtc { get; init; }
    public IReadOnlyList<IncomingAttachmentInfo> Attachments { get; init; } = [];

    /// <summary>Raw values of loop-detection headers (Auto-Submitted, X-Auto-Response-Suppress, Precedence...).</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
}

public sealed record OutgoingAttachment(string FileName, string ContentType, byte[] Content);

public sealed record OutgoingEmailRequest
{
    /// <summary>Shared mailbox address the email is sent from.</summary>
    public required string MailboxAddress { get; init; }

    public IReadOnlyList<EmailAddress> To { get; init; } = [];
    public IReadOnlyList<EmailAddress> Cc { get; init; } = [];
    public required string Subject { get; init; }
    public required string HtmlBody { get; init; }
    public IReadOnlyList<OutgoingAttachment> Attachments { get; init; } = [];

    /// <summary>Provider id of the message being replied to; preserves threading when set.</summary>
    public string? ReplyToProviderMessageId { get; init; }

    /// <summary>RFC 5322 message id being replied to; used for In-Reply-To when supported.</summary>
    public string? ReplyToInternetMessageId { get; init; }
}

public sealed record SentEmailResult(
    string? ProviderMessageId,
    string? InternetMessageId,
    string? ConversationId,
    DateTimeOffset SentAtUtc);

public sealed record FetchResult(IReadOnlyList<IncomingEmail> Messages, string? NextDeltaLink);

/// <summary>Email transport abstraction. The only production implementation is Microsoft Graph;
/// business logic must depend exclusively on this interface.</summary>
public interface IEmailProvider
{
    /// <summary>Incrementally fetches new inbox messages. Pass the previously persisted
    /// delta link (null on first sync) and persist the returned one.</summary>
    Task<FetchResult> FetchInboxAsync(string mailboxAddress, string? deltaLink, CancellationToken ct);

    Task<IncomingEmail?> GetMessageAsync(string mailboxAddress, string providerMessageId, CancellationToken ct);

    Task<byte[]> DownloadAttachmentAsync(string mailboxAddress, string providerMessageId, string providerAttachmentId, CancellationToken ct);

    Task<SentEmailResult> SendEmailAsync(OutgoingEmailRequest request, CancellationToken ct);

    Task<bool> TestConnectionAsync(string mailboxAddress, CancellationToken ct);
}
