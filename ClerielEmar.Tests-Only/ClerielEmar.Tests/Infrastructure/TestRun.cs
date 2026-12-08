using ClerielEmar.Tests.Infrastructure;
using Microsoft.Playwright;

namespace ClerielEmar.Tests;

[SetUpFixture]
public class TestRun
{
    public static TestDatabaseFixture Database { get; private set; } = null!;
    public static TestApplicationHost Host { get; private set; } = null!;
    private IPlaywright? playwright;
    public static IBrowser Browser { get; private set; } = null!;
    public static string Evidence { get; private set; } = "";

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        Database = new();
        await Database.InitializeAsync();
        Host = new(Database);
        await Host.StartAsync();
        playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        Browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true
        });
        Evidence = Environment.GetEnvironmentVariable("CLERIEL_TEST_EVIDENCE") ?? Path.Combine(TestContext.CurrentContext.WorkDirectory, "TestResults", "evidence-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(Evidence);
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (Browser != null)
        {
            await Browser.DisposeAsync();
        }

        playwright?.Dispose();
        if (Host != null)
        {
            await Host.DisposeAsync();
        }

        if (Database != null)
        {
            await Database.ResetAsync();
        }
    }
}
