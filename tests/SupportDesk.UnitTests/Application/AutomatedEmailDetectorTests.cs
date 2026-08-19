using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Services;
using Xunit;

namespace SupportDesk.UnitTests.Application;

public class AutomatedEmailDetectorTests
{
    private static IncomingEmail Email(
        string from = "john@company.com",
        string? subject = "Help",
        Dictionary<string, string>? headers = null) => new()
    {
        ProviderMessageId = "m1",
        From = new EmailAddress(from),
        Subject = subject,
        Headers = headers ?? new Dictionary<string, string>(),
    };

    [Fact]
    public void Normal_email_is_not_automated()
        => Assert.False(AutomatedEmailDetector.IsAutomated(Email()));

    [Theory]
    [InlineData("auto-replied")]
    [InlineData("auto-generated")]
    public void AutoSubmitted_header_flags_automated(string value)
        => Assert.True(AutomatedEmailDetector.IsAutomated(
            Email(headers: new Dictionary<string, string> { ["Auto-Submitted"] = value })));

    [Fact]
    public void AutoSubmitted_no_is_not_automated()
        => Assert.False(AutomatedEmailDetector.IsAutomated(
            Email(headers: new Dictionary<string, string> { ["Auto-Submitted"] = "no" })));

    [Theory]
    [InlineData("mailer-daemon@server.com")]
    [InlineData("no-reply@vendor.com")]
    [InlineData("postmaster@company.com")]
    public void Automated_senders_are_detected(string from)
        => Assert.True(AutomatedEmailDetector.IsAutomated(Email(from: from)));

    [Theory]
    [InlineData("Automatic reply: Vacation")]
    [InlineData("Out of Office - back Monday")]
    [InlineData("Undeliverable: Your message")]
    public void Automated_subjects_are_detected(string subject)
        => Assert.True(AutomatedEmailDetector.IsAutomated(Email(subject: subject)));

    [Fact]
    public void Precedence_bulk_is_detected()
        => Assert.True(AutomatedEmailDetector.IsAutomated(
            Email(headers: new Dictionary<string, string> { ["Precedence"] = "bulk" })));
}
