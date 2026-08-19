using SupportDesk.Application.Services;
using Xunit;

namespace SupportDesk.UnitTests.Application;

public class TemplateRendererTests
{
    [Fact]
    public void Replaces_placeholders()
    {
        var result = TemplateRenderer.Render(
            "Ticket {{TicketNumber}} for {{CustomerName}}",
            new Dictionary<string, string?> { ["TicketNumber"] = "SUP-2026-000124", ["CustomerName"] = "John" });
        Assert.Equal("Ticket SUP-2026-000124 for John", result);
    }

    [Fact]
    public void Html_encodes_values_by_default()
    {
        var result = TemplateRenderer.Render(
            "Hello {{Name}}",
            new Dictionary<string, string?> { ["Name"] = "<script>alert(1)</script>" });
        Assert.DoesNotContain("<script>", result);
        Assert.Contains("&lt;script&gt;", result);
    }

    [Fact]
    public void Missing_variables_render_empty()
    {
        var result = TemplateRenderer.Render("A{{Missing}}B", new Dictionary<string, string?>());
        Assert.Equal("AB", result);
    }

    [Fact]
    public void Whitespace_in_placeholder_is_tolerated()
    {
        var result = TemplateRenderer.Render("{{ TicketNumber }}", new Dictionary<string, string?> { ["TicketNumber"] = "X" });
        Assert.Equal("X", result);
    }
}
