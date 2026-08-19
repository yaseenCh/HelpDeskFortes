using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SupportDesk.Application.Abstractions;

namespace SupportDesk.Infrastructure.Graph;

/// <summary>IEmailProvider implementation on top of the Microsoft Graph REST API.
/// Uses application permissions against a shared mailbox; replies are created with
/// createReply so Exchange preserves conversation threading headers.</summary>
public class MicrosoftGraphEmailProvider : IEmailProvider
{
    private const string MessageSelect =
        "$select=id,subject,body,from,toRecipients,ccRecipients,conversationId,internetMessageId,receivedDateTime,hasAttachments,internetMessageHeaders";

    private static readonly string[] InterestingHeaders =
    [
        "In-Reply-To", "References", "Auto-Submitted", "Precedence", "X-Auto-Response-Suppress", "X-Failed-Recipients", "X-Autoreply", "X-Autorespond",
    ];

    private readonly GraphApiClient _client;
    private readonly ILogger<MicrosoftGraphEmailProvider> _logger;

    public MicrosoftGraphEmailProvider(GraphApiClient client, ILogger<MicrosoftGraphEmailProvider> logger)
    {
        _client = client;
        _logger = logger;
    }

    public async Task<FetchResult> FetchInboxAsync(string mailboxAddress, string? deltaLink, CancellationToken ct)
    {
        var isInitialSync = deltaLink is null;
        // On the very first sync only recent mail is imported so that onboarding an
        // existing mailbox does not turn its whole history into tickets.
        var initialCutoff = DateTimeOffset.UtcNow.AddHours(-24);

        var url = deltaLink ??
            $"users/{Uri.EscapeDataString(mailboxAddress)}/mailFolders/Inbox/messages/delta?$select=id,receivedDateTime&$top=50";

        var ids = new List<string>();
        string? nextDeltaLink = null;
        for (var page = 0; page < 100; page++)
        {
            using var doc = await _client.GetJsonAsync(url, ct);
            var root = doc.RootElement;
            if (root.TryGetProperty("value", out var value))
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (item.TryGetProperty("@removed", out _))
                    {
                        continue;
                    }

                    if (isInitialSync &&
                        item.TryGetProperty("receivedDateTime", out var received) &&
                        received.ValueKind == JsonValueKind.String &&
                        DateTimeOffset.TryParse(received.GetString(), out var receivedAt) &&
                        receivedAt < initialCutoff)
                    {
                        continue;
                    }

                    var id = item.GetProperty("id").GetString();
                    if (id is not null)
                    {
                        ids.Add(id);
                    }
                }
            }

            if (root.TryGetProperty("@odata.nextLink", out var nextLink))
            {
                url = nextLink.GetString()!;
                continue;
            }

            nextDeltaLink = root.TryGetProperty("@odata.deltaLink", out var delta) ? delta.GetString() : null;
            break;
        }

        var messages = new List<IncomingEmail>();
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var message = await GetMessageAsync(mailboxAddress, id, ct);
            if (message is not null)
            {
                messages.Add(message);
            }
        }

        return new FetchResult(messages, nextDeltaLink);
    }

    public async Task<IncomingEmail?> GetMessageAsync(string mailboxAddress, string providerMessageId, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = await _client.GetJsonAsync(
                $"users/{Uri.EscapeDataString(mailboxAddress)}/messages/{Uri.EscapeDataString(providerMessageId)}?{MessageSelect}", ct);
        }
        catch (GraphApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var headers = ParseHeaders(root);
            var attachments = new List<IncomingAttachmentInfo>();
            if (root.TryGetProperty("hasAttachments", out var has) && has.GetBoolean())
            {
                attachments.AddRange(await ListAttachmentsAsync(mailboxAddress, providerMessageId, ct));
            }

            var (htmlBody, textBody) = ParseBody(root);
            return new IncomingEmail
            {
                ProviderMessageId = root.GetProperty("id").GetString()!,
                InternetMessageId = GetString(root, "internetMessageId"),
                ConversationId = GetString(root, "conversationId"),
                From = ParseAddress(root, "from") ?? new EmailAddress("unknown@unknown"),
                To = ParseAddressList(root, "toRecipients"),
                Cc = ParseAddressList(root, "ccRecipients"),
                Subject = GetString(root, "subject"),
                HtmlBody = htmlBody,
                TextBody = textBody,
                InReplyTo = headers.GetValueOrDefault("In-Reply-To"),
                References = SplitReferences(headers.GetValueOrDefault("References")),
                ReceivedAtUtc = GetString(root, "receivedDateTime") is { } received && DateTimeOffset.TryParse(received, out var dt) ? dt : null,
                Attachments = attachments,
                Headers = headers,
            };
        }
    }

    public async Task<byte[]> DownloadAttachmentAsync(string mailboxAddress, string providerMessageId, string providerAttachmentId, CancellationToken ct)
        => await _client.GetBytesAsync(
            $"users/{Uri.EscapeDataString(mailboxAddress)}/messages/{Uri.EscapeDataString(providerMessageId)}/attachments/{Uri.EscapeDataString(providerAttachmentId)}/$value", ct);

    public async Task<SentEmailResult> SendEmailAsync(OutgoingEmailRequest request, CancellationToken ct)
    {
        var mailbox = Uri.EscapeDataString(request.MailboxAddress);
        string draftId;

        if (request.ReplyToProviderMessageId is not null)
        {
            using var replyDoc = await _client.PostJsonAsync(
                $"users/{mailbox}/messages/{Uri.EscapeDataString(request.ReplyToProviderMessageId)}/createReply", null, ct)
                ?? throw new InvalidOperationException("createReply returned no body.");
            draftId = replyDoc.RootElement.GetProperty("id").GetString()!;
        }
        else
        {
            using var draftDoc = await _client.PostJsonAsync($"users/{mailbox}/messages", new { subject = request.Subject }, ct)
                ?? throw new InvalidOperationException("Draft creation returned no body.");
            draftId = draftDoc.RootElement.GetProperty("id").GetString()!;
        }

        var patch = new
        {
            subject = request.Subject,
            body = new { contentType = "HTML", content = request.HtmlBody },
            toRecipients = request.To.Select(ToGraphRecipient).ToArray(),
            ccRecipients = request.Cc.Select(ToGraphRecipient).ToArray(),
        };
        (await _client.PatchJsonAsync($"users/{mailbox}/messages/{Uri.EscapeDataString(draftId)}", patch, ct))?.Dispose();

        foreach (var attachment in request.Attachments)
        {
            var payload = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.fileAttachment",
                ["name"] = attachment.FileName,
                ["contentType"] = attachment.ContentType,
                ["contentBytes"] = Convert.ToBase64String(attachment.Content),
            };
            (await _client.PostJsonAsync($"users/{mailbox}/messages/{Uri.EscapeDataString(draftId)}/attachments", payload, ct))?.Dispose();
        }

        // Read threading identifiers from the draft before sending; ids remain valid afterwards.
        string? internetMessageId = null;
        string? conversationId = null;
        using (var draftInfo = await _client.GetJsonAsync(
                   $"users/{mailbox}/messages/{Uri.EscapeDataString(draftId)}?$select=internetMessageId,conversationId", ct))
        {
            internetMessageId = GetString(draftInfo.RootElement, "internetMessageId");
            conversationId = GetString(draftInfo.RootElement, "conversationId");
        }

        (await _client.PostJsonAsync($"users/{mailbox}/messages/{Uri.EscapeDataString(draftId)}/send", null, ct))?.Dispose();
        _logger.LogInformation("Sent email from {Mailbox} to {Count} recipients", request.MailboxAddress, request.To.Count + request.Cc.Count);

        return new SentEmailResult(draftId, internetMessageId, conversationId, DateTimeOffset.UtcNow);
    }

    public async Task<bool> TestConnectionAsync(string mailboxAddress, CancellationToken ct)
    {
        try
        {
            (await _client.GetJsonAsync($"users/{Uri.EscapeDataString(mailboxAddress)}/mailFolders/Inbox?$select=id", ct)).Dispose();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Graph connection test failed for {Mailbox}", mailboxAddress);
            return false;
        }
    }

    private async Task<List<IncomingAttachmentInfo>> ListAttachmentsAsync(string mailboxAddress, string messageId, CancellationToken ct)
    {
        var result = new List<IncomingAttachmentInfo>();
        using var doc = await _client.GetJsonAsync(
            $"users/{Uri.EscapeDataString(mailboxAddress)}/messages/{Uri.EscapeDataString(messageId)}/attachments?$select=id,name,contentType,size,isInline", ct);
        if (doc.RootElement.TryGetProperty("value", out var value))
        {
            foreach (var item in value.EnumerateArray())
            {
                result.Add(new IncomingAttachmentInfo(
                    item.GetProperty("id").GetString()!,
                    GetString(item, "name") ?? "attachment",
                    GetString(item, "contentType") ?? "application/octet-stream",
                    item.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : 0,
                    item.TryGetProperty("isInline", out var inline) && inline.ValueKind == JsonValueKind.True));
            }
        }

        return result;
    }

    private static object ToGraphRecipient(EmailAddress address)
        => new { emailAddress = new { address = address.Address, name = address.Name } };

    private static Dictionary<string, string> ParseHeaders(JsonElement root)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("internetMessageHeaders", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var header in array.EnumerateArray())
            {
                var name = GetString(header, "name");
                var value = GetString(header, "value");
                if (name is not null && value is not null &&
                    InterestingHeaders.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                    !headers.ContainsKey(name))
                {
                    headers[name] = value;
                }
            }
        }

        return headers;
    }

    private static (string? Html, string? Text) ParseBody(JsonElement root)
    {
        if (!root.TryGetProperty("body", out var body))
        {
            return (null, null);
        }

        var content = GetString(body, "content");
        var contentType = GetString(body, "contentType");
        return string.Equals(contentType, "html", StringComparison.OrdinalIgnoreCase)
            ? (content, null)
            : (null, content);
    }

    private static EmailAddress? ParseAddress(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var element) ||
            !element.TryGetProperty("emailAddress", out var emailAddress))
        {
            return null;
        }

        var address = GetString(emailAddress, "address");
        return address is null ? null : new EmailAddress(address, GetString(emailAddress, "name"));
    }

    private static List<EmailAddress> ParseAddressList(JsonElement root, string property)
    {
        var result = new List<EmailAddress>();
        if (root.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                if (item.TryGetProperty("emailAddress", out var emailAddress) &&
                    GetString(emailAddress, "address") is { } address)
                {
                    result.Add(new EmailAddress(address, GetString(emailAddress, "name")));
                }
            }
        }

        return result;
    }

    internal static IReadOnlyList<string> SplitReferences(string? references)
        => string.IsNullOrWhiteSpace(references)
            ? []
            : references.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
