using Ganss.Xss;
using SupportDesk.Application.Abstractions;

namespace SupportDesk.Infrastructure.Security;

/// <summary>Sanitizes untrusted email HTML with an allow-list sanitizer. Scripts, event
/// handlers, iframes and other active content are removed; remote images are allowed
/// (they render in the ticket view) but can be tightened via CSP.</summary>
public sealed class HtmlSanitizerService : IHtmlSanitizerService
{
    private static readonly string[] RemovedTags = ["script", "iframe", "object", "embed", "form", "input", "button", "meta", "link", "base", "frame", "frameset"];

    private readonly HtmlSanitizer _sanitizer;

    public HtmlSanitizerService()
    {
        _sanitizer = new HtmlSanitizer();
        foreach (var tag in RemovedTags)
        {
            _sanitizer.AllowedTags.Remove(tag);
        }

        _sanitizer.AllowedSchemes.Remove("javascript");
        _sanitizer.AllowedSchemes.Add("cid");
        _sanitizer.AllowedSchemes.Add("data"); // inline images in email bodies
        _sanitizer.KeepChildNodes = true;
    }

    public string Sanitize(string html) => _sanitizer.Sanitize(html);
}
