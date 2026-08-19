using System.Net;
using System.Text.RegularExpressions;

namespace SupportDesk.Application.Services;

/// <summary>Renders email templates with {{Variable}} placeholders. Values are
/// HTML-encoded to prevent injection through ticket/customer data.</summary>
public static partial class TemplateRenderer
{
    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    /// <param name="htmlEncode">Encode substituted values (true for HTML bodies, false for subjects).</param>
    public static string Render(string template, IReadOnlyDictionary<string, string?> variables, bool htmlEncode = true)
        => PlaceholderRegex().Replace(template, match =>
        {
            var key = match.Groups[1].Value;
            if (!variables.TryGetValue(key, out var value) || value is null)
            {
                return string.Empty;
            }

            return htmlEncode ? WebUtility.HtmlEncode(value) : value;
        });
}
