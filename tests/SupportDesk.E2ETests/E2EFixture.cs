using System.Diagnostics;
using Microsoft.Playwright;
using Testcontainers.PostgreSql;
using Xunit;

namespace SupportDesk.E2ETests;

/// <summary>Starts PostgreSQL (Testcontainers) and the real SupportDesk.Web server
/// (Kestrel, Development environment, development auth), then drives it with Playwright.</summary>
public sealed class E2EFixture : IAsyncLifetime
{
    private Process? _webProcess;
    private string? _storagePath;

    public PostgreSqlContainer Postgres { get; } = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    public string BaseUrl { get; private set; } = "";
    public IPlaywright Playwright { get; private set; } = null!;
    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Postgres.StartAsync();

        var port = GetFreePort();
        BaseUrl = $"http://127.0.0.1:{port}";
        _storagePath = Path.Combine(Path.GetTempPath(), $"sd-e2e-{Guid.NewGuid():N}");
        var repoRoot = FindRepoRoot();

        // Run the web app in the same configuration this test assembly was built with.
        var configuration = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"run --no-build --no-launch-profile -c {configuration} --project src/SupportDesk.Web",
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["ASPNETCORE_URLS"] = BaseUrl;
        startInfo.Environment["ConnectionStrings__DefaultConnection"] = Postgres.GetConnectionString();
        startInfo.Environment["Auth__Mode"] = "Development";
        startInfo.Environment["Storage__Provider"] = "Local";
        startInfo.Environment["Storage__LocalRootPath"] = _storagePath;
        startInfo.Environment["Mailbox__SupportMailbox"] = "support@company.com";
        startInfo.Environment["Security__TokenSigningKey"] = "e2e-test-signing-key";
        startInfo.Environment["Security__PublicBaseUrl"] = BaseUrl;

        _webProcess = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start web app");
        var logPath = Path.Combine(Path.GetTempPath(), "supportdesk-e2e-web.log");
        var logWriter = TextWriter.Synchronized(new StreamWriter(logPath, append: false) { AutoFlush = true });
        _webProcess.OutputDataReceived += (_, e) => { if (e.Data is not null) logWriter.WriteLine(e.Data); };
        _webProcess.ErrorDataReceived += (_, e) => { if (e.Data is not null) logWriter.WriteLine(e.Data); };
        _webProcess.BeginOutputReadLine();
        _webProcess.BeginErrorReadLine();

        using var http = new HttpClient();
        var ready = false;
        for (var i = 0; i < 90 && !ready; i++)
        {
            if (_webProcess.HasExited)
            {
                throw new InvalidOperationException($"Web app exited early with code {_webProcess.ExitCode}");
            }

            try
            {
                var response = await http.GetAsync($"{BaseUrl}/health/live");
                ready = response.IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
                await Task.Delay(1000);
            }
        }

        if (!ready)
        {
            throw new TimeoutException("Web app did not become healthy in time.");
        }

        Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        Browser = await Playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            ExecutablePath = FindChromium(),
        });
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        Playwright?.Dispose();

        if (_webProcess is not null && !_webProcess.HasExited)
        {
            _webProcess.Kill(entireProcessTree: true);
            _webProcess.WaitForExit(10000);
        }

        await Postgres.DisposeAsync();
        if (_storagePath is not null && Directory.Exists(_storagePath))
        {
            try
            {
                Directory.Delete(_storagePath, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Creates a page already signed in as the given seeded development user.</summary>
    public async Task<IPage> NewAuthenticatedPageAsync(string email = "admin@supportdesk.local")
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = BaseUrl });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/dev-login");
        await page.Locator($"form:has(input[value='{email}']) button").ClickAsync();
        await page.WaitForURLAsync($"{BaseUrl}/");
        await WaitForHydrationAsync(page);
        return page;
    }

    /// <summary>Waits until the Blazor interactive circuit is live so clicks are not lost.</summary>
    public static Task WaitForHydrationAsync(IPage page)
        => page.Locator("#hydration-marker[data-hydrated='true']")
            .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = 30000 });

    private static string? FindChromium()
    {
        var browsersPath = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH");
        if (browsersPath is not null && Directory.Exists(browsersPath))
        {
            var chromium = Directory.GetDirectories(browsersPath, "chromium-*")
                .Select(d => Path.Combine(d, "chrome-linux", "chrome"))
                .FirstOrDefault(File.Exists);
            if (chromium is not null)
            {
                return chromium;
            }
        }

        return null; // fall back to Playwright's default resolution
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SupportDesk.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static int GetFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

[CollectionDefinition("e2e")]
public sealed class E2ECollection : ICollectionFixture<E2EFixture>;
