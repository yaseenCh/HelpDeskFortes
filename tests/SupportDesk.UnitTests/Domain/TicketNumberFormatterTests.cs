using SupportDesk.Domain.Services;
using Xunit;

namespace SupportDesk.UnitTests.Domain;

public class TicketNumberFormatterTests
{
    [Fact]
    public void Formats_with_zero_padding()
        => Assert.Equal("SUP-2026-000001", TicketNumberFormatter.Format("SUP", 2026, 1));

    [Fact]
    public void Extracts_from_subject()
        => Assert.Equal(
            "SUP-2026-000421",
            TicketNumberFormatter.ExtractFromText("RE: Unable to post SAP invoice [SUP-2026-000421]", "SUP"));

    [Fact]
    public void Extraction_is_case_insensitive()
        => Assert.Equal("SUP-2026-000421", TicketNumberFormatter.ExtractFromText("re: sup-2026-000421 broken", "SUP"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no ticket here")]
    [InlineData("OTHER-2026-000001")]
    public void Returns_null_when_absent(string? text)
        => Assert.Null(TicketNumberFormatter.ExtractFromText(text, "SUP"));
}
