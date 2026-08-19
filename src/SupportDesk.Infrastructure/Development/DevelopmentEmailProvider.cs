using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SupportDesk.Application.Abstractions;

namespace SupportDesk.Infrastructure.Development;

/// <summary>Local email transport used ONLY when Microsoft Graph is not configured
/// (development and automated tests). Outgoing mail is recorded in memory and logged;
/// incoming mail can be injected by tests/dev tools via <see cref="Deliver"/>.
/// Never registered when Graph credentials are configured.</summary>
public class DevelopmentEmailProvider : IEmailProvider
{
    private readonly ConcurrentQueue<IncomingEmail> _inbox = new();
    private readonly ConcurrentBag<OutgoingEmailRequest> _sent = new();
    private readonly ConcurrentDictionary<string, byte[]> _attachmentStore = new();
    private readonly ILogger<DevelopmentEmailProvider> _logger;
    private int _messageCounter;

    public DevelopmentEmailProvider(ILogger<DevelopmentEmailProvider> logger)
    {
        _logger = logger;
    }

    public IReadOnlyCollection<OutgoingEmailRequest> SentEmails => _sent;

    /// <summary>Queues an email as if it had arrived in the shared mailbox.</summary>
    public void Deliver(IncomingEmail email, IReadOnlyDictionary<string, byte[]>? attachmentContents = null)
    {
        if (attachmentContents is not null)
        {
            foreach (var (id, bytes) in attachmentContents)
            {
                _attachmentStore[$"{email.ProviderMessageId}:{id}"] = bytes;
            }
        }

        _inbox.Enqueue(email);
    }

    public Task<FetchResult> FetchInboxAsync(string mailboxAddress, string? deltaLink, CancellationToken ct)
    {
        var messages = new List<IncomingEmail>();
        while (_inbox.TryDequeue(out var email))
        {
            messages.Add(email);
        }

        return Task.FromResult(new FetchResult(messages, $"dev-delta-{DateTimeOffset.UtcNow.Ticks}"));
    }

    public Task<IncomingEmail?> GetMessageAsync(string mailboxAddress, string providerMessageId, CancellationToken ct)
        => Task.FromResult<IncomingEmail?>(null);

    public Task<byte[]> DownloadAttachmentAsync(string mailboxAddress, string providerMessageId, string providerAttachmentId, CancellationToken ct)
        => Task.FromResult(_attachmentStore.TryGetValue($"{providerMessageId}:{providerAttachmentId}", out var bytes)
            ? bytes
            : []);

    public Task<SentEmailResult> SendEmailAsync(OutgoingEmailRequest request, CancellationToken ct)
    {
        _sent.Add(request);
        var n = Interlocked.Increment(ref _messageCounter);
        _logger.LogInformation(
            "DEV EMAIL (not actually sent) from {Mailbox} to {To} cc {Cc}: {Subject}",
            request.MailboxAddress,
            string.Join(",", request.To.Select(t => t.Address)),
            string.Join(",", request.Cc.Select(c => c.Address)),
            request.Subject);
        return Task.FromResult(new SentEmailResult(
            $"dev-msg-{n}",
            $"<dev-{n}-{Guid.NewGuid():N}@supportdesk.local>",
            $"dev-conv-{n}",
            DateTimeOffset.UtcNow));
    }

    public Task<bool> TestConnectionAsync(string mailboxAddress, CancellationToken ct) => Task.FromResult(true);
}

/// <summary>Subscription manager stand-in for development (no public webhook available).</summary>
public class DevelopmentSubscriptionManager : IGraphSubscriptionManager
{
    public Task<GraphSubscriptionInfo> CreateAsync(string mailboxAddress, string clientState, CancellationToken ct)
        => Task.FromResult(new GraphSubscriptionInfo($"dev-sub-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.AddDays(3)));

    public Task<GraphSubscriptionInfo> RenewAsync(string subscriptionId, CancellationToken ct)
        => Task.FromResult(new GraphSubscriptionInfo(subscriptionId, DateTimeOffset.UtcNow.AddDays(3)));

    public Task DeleteAsync(string subscriptionId, CancellationToken ct) => Task.CompletedTask;
}
