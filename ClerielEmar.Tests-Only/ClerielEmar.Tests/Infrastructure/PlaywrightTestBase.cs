using Microsoft.Playwright;

namespace ClerielEmar.Tests.Infrastructure;

[NonParallelizable]
public abstract class PlaywrightTestBase
{
    protected IPage Page = null!;
    protected IBrowserContext Context = null!;
    protected TestRecords Fixture = null!;
    protected TestDatabaseFixture Database => TestRun.Database;

    protected static string Url(string path) => TestRun.Host.BaseUrl + path;
    [SetUp]
    public async Task SetUpAsync()
    {
        await Database.ResetAsync();
        Fixture = await Database.CreateBaselineAsync();
        Context = await TestRun.Browser.NewContextAsync(new()
        {
            ViewportSize = new()
            {
                Width = 1440,
                Height = 1000
            }
        });
        Page = await Context.NewPageAsync();
        Page.SetDefaultTimeout(10000);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        if (Context == null)
        {
            return;
        }

        var name = System.Text.RegularExpressions.Regex.Replace(TestContext.CurrentContext.Test.Name, "[^a-zA-Z0-9_.-]", "_");
        var dir = Path.Combine(TestRun.Evidence, name);
        Directory.CreateDirectory(dir);
        if (Page != null && !Page.IsClosed && Page.Url.StartsWith(TestRun.Host.BaseUrl))
        {
            var shot = Path.Combine(dir, "outcome.png");
            await Page.ScreenshotAsync(new()
            {
                Path = shot,
                FullPage = true
            });
            TestContext.AddTestAttachment(shot, "Observed browser outcome");
        }

        await Context.DisposeAsync();
    }

    protected async Task OpenPageAsync(string path) => await Page.GotoAsync(Url(path));
    protected async Task FillFieldAsync(string name, string value) => await Page.GetByLabel(new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(name))).FillAsync(value);
    protected async Task SelectOptionAsync(string name, string value) => await Page.GetByLabel(new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(name))).SelectOptionAsync(value);
    protected async Task SaveAsync(bool edit = false)
    {
        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = edit ? "Save changes" : "Save",
            Exact = true
        }).ClickAsync();
    }

    protected async Task ExpectErrorAsync(string text) => await Assertions.Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync(text);
    protected async Task<int> ReadCreatedIdAsync()
    {
        await Page.WaitForURLAsync("**/Details/*");
        return int.Parse(new Uri(Page.Url).Segments.Last());
    }

    protected async Task ConfirmAsync()
    {
        await Page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new()
        {
            Name = "Confirm",
            Exact = true
        }).ClickAsync();
    }

    protected async Task OpenPaymentFormAsync(int id, decimal amount, string kind = "Payment", int? original = null)
    {
        await OpenPageAsync($"/Billing/RecordPayment/{id}");
        await FillFieldAsync("Amount (PHP)", amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await SelectOptionAsync("Transaction kind", kind);
        await SelectOptionAsync("Payment method", "Cash");
        if (original.HasValue)
        {
            await SelectOptionAsync("Original payment (refunds only)", original.ToString()!);
        }
    }

    protected async Task SubmitPaymentAsync() => await Page.GetByRole(AriaRole.Button, new() { Name = "Record transaction", Exact = true }).ClickAsync();
}
