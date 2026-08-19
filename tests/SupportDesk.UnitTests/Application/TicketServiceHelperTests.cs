using SupportDesk.Application.Services;
using SupportDesk.Domain.Entities;
using Xunit;

namespace SupportDesk.UnitTests.Application;

public class TicketServiceHelperTests
{
    [Fact]
    public void SafeFileName_strips_paths_and_invalid_chars()
    {
        Assert.Equal("evil.txt", TicketService.SafeFileName("../../etc/evil.txt"));
        Assert.Equal("evil.txt", TicketService.SafeFileName(@"..\..\windows\evil.txt"));
        Assert.False(TicketService.SafeFileName("a<b>c.txt").Contains('<'));
    }

    [Fact]
    public void HtmlToText_strips_tags_and_decodes()
    {
        var text = TicketService.HtmlToText("<p>Hello&nbsp;<b>World</b></p><br>Line2");
        Assert.Contains("Hello", text);
        Assert.Contains("World", text);
        Assert.DoesNotContain("<b>", text);
    }

    [Fact]
    public void Reply_subject_includes_ticket_marker_once()
    {
        var ticket = new Ticket
        {
            TicketNumber = "SUP-2026-000421",
            Subject = "Unable to post SAP invoice",
            RequesterEmail = "j@c.com",
        };

        Assert.Equal("RE: Unable to post SAP invoice [SUP-2026-000421]", TicketService.BuildReplySubject(ticket));
    }

    [Fact]
    public void Reply_subject_does_not_duplicate_marker_or_re_prefix()
    {
        var ticket = new Ticket
        {
            TicketNumber = "SUP-2026-000421",
            Subject = "RE: Unable to post SAP invoice [SUP-2026-000421]",
            RequesterEmail = "j@c.com",
        };

        Assert.Equal("RE: Unable to post SAP invoice [SUP-2026-000421]", TicketService.BuildReplySubject(ticket));
    }
}
