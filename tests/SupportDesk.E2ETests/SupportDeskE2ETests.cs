using Microsoft.Playwright;
using Xunit;

namespace SupportDesk.E2ETests;

[Collection("e2e")]
public class SupportDeskE2ETests
{
    private readonly E2EFixture _fixture;

    public SupportDeskE2ETests(E2EFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Login_shows_dashboard()
    {
        var page = await _fixture.NewAuthenticatedPageAsync();
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Dashboard");
        await Assertions.Expect(page.Locator(".sd-kpi-label").First).ToBeVisibleAsync(new() { Timeout = 20000 });
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Consultant_login_hides_admin_navigation()
    {
        var page = await _fixture.NewAuthenticatedPageAsync("sara@supportdesk.local");
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Dashboard");
        Assert.Equal(0, await page.Locator("a[href='/admin/settings']").CountAsync());
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Full_ticket_journey_via_ui()
    {
        var page = await _fixture.NewAuthenticatedPageAsync();

        // 1. Create a ticket.
        await page.GotoAsync("/tickets/new");
        await E2EFixture.WaitForHydrationAsync(page);
        await page.WaitForSelectorAsync("input");
        await page.Locator("input").First.FillAsync("E2E billing question");
        await page.Locator("input[type=email]").FillAsync("erika@company.com");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create ticket" }).ClickAsync();
        await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex(".*/tickets/[0-9a-f-]{36}$"), new() { Timeout = 20000 });
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("E2E billing question");
        await Assertions.Expect(page.Locator(".badge", new() { HasTextString = "New" }).First).ToBeVisibleAsync();

        // 2. Assign to a team + consultant (moves New -> Open).
        await page.Locator("select").Nth(1).SelectOptionAsync(new SelectOptionValue { Label = "SAP FICO" });
        await page.Locator("select").Nth(2).SelectOptionAsync(new SelectOptionValue { Label = "Carlos FICO" });
        await page.GetByRole(AriaRole.Button, new() { Name = "Apply assignment" }).ClickAsync();
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Assignment updated", new() { Timeout = 20000 });
        await Assertions.Expect(page.Locator(".sd-card").First).ToContainTextAsync("Open");

        // 3. Change priority.
        await page.Locator("select").First.SelectOptionAsync(new SelectOptionValue { Label = "High" });
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Priority updated", new() { Timeout = 20000 });

        // 4. Reply with an added CC (Send & Keep -> stays Open, first response recorded).
        await page.Locator("input.form-control-sm").Nth(1).FillAsync("boss@company.com");
        await page.Locator("textarea").First.FillAsync("We are on it.\n\nRegards");
        await page.Locator("button:has-text('Send & Keep')").ClickAsync();
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Reply sent", new() { Timeout = 30000 });
        await Assertions.Expect(page.Locator(".sd-timeline-entry.outgoing").First).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".sd-timeline-entry.outgoing").First).ToContainTextAsync("boss@company.com");

        // 5. Internal note.
        await page.GetByRole(AriaRole.Button, new() { Name = "Internal Note" }).ClickAsync();
        await page.Locator("textarea[placeholder^='Internal note']").FillAsync("Internal-only investigation note");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add internal note" }).ClickAsync();
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Internal note added", new() { Timeout = 20000 });
        await Assertions.Expect(page.Locator(".sd-timeline-entry.note").First).ToContainTextAsync("Internal-only investigation note");

        // 6. Pending Customer, back to Open, then Resolve via status buttons.
        await page.GetByRole(AriaRole.Button, new() { Name = "Pending Customer", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Pending Customer", new() { Timeout = 20000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Open", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Open", new() { Timeout = 20000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Resolved", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".alert-success")).ToContainTextAsync("Resolved", new() { Timeout = 20000 });

        // 7. Search finds the ticket in the list.
        await page.GotoAsync("/tickets");
        await E2EFixture.WaitForHydrationAsync(page);
        await page.Locator("input[placeholder*='Search']").FillAsync("E2E billing");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("table tbody tr").First).ToContainTextAsync("E2E billing question", new() { Timeout = 20000 });

        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Ticket_list_views_render()
    {
        var page = await _fixture.NewAuthenticatedPageAsync();
        await page.GotoAsync("/tickets");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Tickets");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unassigned" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "SLA Breached" }).ClickAsync();
        // Either a table or the empty state must be shown — never an error.
        await Assertions.Expect(page.Locator(".sd-card").First).ToBeVisibleAsync(new() { Timeout = 20000 });
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Reports_render_and_offer_exports()
    {
        var page = await _fixture.NewAuthenticatedPageAsync();
        await page.GotoAsync("/reports");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Reports");
        await page.GetByRole(AriaRole.Button, new() { Name = "SLA Compliance" }).ClickAsync();
        await Assertions.Expect(page.Locator("h2")).ToContainTextAsync("SLA Compliance", new() { Timeout = 20000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "CSV" })).ToBeEnabledAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Excel" })).ToBeEnabledAsync();
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Admin_screens_render()
    {
        var page = await _fixture.NewAuthenticatedPageAsync();

        await page.GotoAsync("/admin/consultants");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Consultants");
        await Assertions.Expect(page.Locator("table")).ToContainTextAsync("Alice Admin", new() { Timeout = 20000 });

        await page.GotoAsync("/admin/teams");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("table")).ToContainTextAsync("SAP FICO", new() { Timeout = 20000 });

        await page.GotoAsync("/admin/routing");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("table")).ToContainTextAsync("FICO keywords", new() { Timeout = 20000 });

        await page.GotoAsync("/admin/sla");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("table")).ToContainTextAsync("Critical", new() { Timeout = 20000 });

        await page.GotoAsync("/admin/mailboxes");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("body")).ToContainTextAsync("support@company.com", new() { Timeout = 20000 });

        await page.GotoAsync("/admin/settings");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("table")).ToContainTextAsync("AutoCloseResolvedAfterDays", new() { Timeout = 20000 });

        await page.GotoAsync("/admin/audit");
        await E2EFixture.WaitForHydrationAsync(page);
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Audit Logs");

        await page.Context.CloseAsync();
    }
}
