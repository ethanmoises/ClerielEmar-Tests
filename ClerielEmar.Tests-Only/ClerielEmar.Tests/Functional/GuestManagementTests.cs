using ClerielEmar.Tests.Infrastructure;
using ClerielEmar.Tests.PageObjects;
using ClerielEmar.Tests.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace ClerielEmar.Tests.Functional;

[TestFixture, Category("Functional"), Category("F-01")]
public class GuestManagementTests : PlaywrightTestBase
{
    [Test, Property("TestCaseId", "TC-01"), Property("RequirementId", "FR-01")]
    public async Task TC01_CreateGuest_StoresAndDisplaysSubmittedInformation()
    {
        await OpenPageAsync("/Guests/Create");
        await new HotelForms(Page).FillGuestAsync();
        await SaveAsync();
        var id = await ReadCreatedIdAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Cora Santos",
            Exact = true
        })).ToBeVisibleAsync();
        await using var db = Database.CreateContext();
        var guest = await db.Guests.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Multiple(() =>
        {
            Assert.That(guest.FirstName, Is.EqualTo("Cora"));
            Assert.That(guest.LastName, Is.EqualTo("Santos"));
            Assert.That(guest.Phone, Is.EqualTo("09175550123"));
            Assert.That(guest.Nationality, Is.EqualTo("Filipino"));
            Assert.That(guest.Email, Is.EqualTo("cora@example.test"));
            Assert.That(guest.Address, Is.EqualTo("Quezon City"));
            Assert.That(guest.IdentificationNumber, Is.EqualTo("TEST-CORA"));
            Assert.That(db.Guests.Count(), Is.EqualTo(3));
        });
    }

    [Test, Property("TestCaseId", "TC-02"), Property("RequirementId", "FR-02")]
    public async Task TC02_EditGuest_PreservesIdentityAndPersistsChanges()
    {
        await OpenPageAsync($"/Guests/Edit/{Fixture.GuestId}");
        await FillFieldAsync("Contact number", "09179999999");
        await FillFieldAsync("Address", "Cebu City");
        await SaveAsync(true);
        await Page.WaitForURLAsync($"**/Guests/Details/{Fixture.GuestId}");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Cebu City");
        await using var db = Database.CreateContext();
        var guest = await db.Guests.FindAsync(Fixture.GuestId);
        Assert.Multiple(() =>
        {
            Assert.That(guest!.Phone, Is.EqualTo("09179999999"));
            Assert.That(guest.Address, Is.EqualTo("Cebu City"));
            Assert.That(db.Guests.Count(), Is.EqualTo(2));
        });
    }

    public static IEnumerable<TestCaseData> InvalidGuest => new[]
    {
        "First name",
        "Last name",
        "Email address",
        "Contact number",
        "Nationality",
        "Invalid email"
    }.Select(x => TestCases.Variant("TC-03", "FR-03", x.Replace(' ', '_'), x));

    [TestCaseSource(nameof(InvalidGuest))]
    public async Task TC03_InvalidGuest_IsRejectedWithoutInsert(string invalid)
    {
        await OpenPageAsync("/Guests/Create");
        await new HotelForms(Page).FillGuestAsync();
        await FillFieldAsync(invalid == "Invalid email" ? "Email address" : invalid, invalid == "Invalid email" ? "not-an-email" : "");
        await SaveAsync();
        if (invalid == "Invalid email")
        {
            Assert.That(await Page.GetByLabel("Email address", new()
            {
                Exact = true
            }).EvaluateAsync<bool>("el => !el.validity.valid"), Is.True, "Browser email validation must reject malformed input.");
        }
        else
        {
            await ExpectErrorAsync("required");
        }

        await using var db = Database.CreateContext();
        Assert.That(await db.Guests.CountAsync(), Is.EqualTo(2));
    }

    [Test, Property("TestCaseId", "TC-04"), Property("RequirementId", "FR-04")]
    public async Task TC04_SearchFilterAndReset_ShowAccurateGuestResults()
    {
        await OpenPageAsync("/Guests");
        await Page.GetByRole(AriaRole.Searchbox).FillAsync("Ada");
        await Assertions.Expect(Page.Locator("tbody tr:visible")).ToHaveCountAsync(1);
        await SelectOptionAsync("Filter by status or nationality", "British");
        await Assertions.Expect(Page.Locator("tbody tr:visible")).ToHaveCountAsync(0);
        await Assertions.Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "No matching records"
        })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = "Reset",
            Exact = true
        }).First.ClickAsync();
        await Assertions.Expect(Page.Locator("tbody tr:visible")).ToHaveCountAsync(2);
        await using var db = Database.CreateContext();
        Assert.That(await db.Guests.CountAsync(), Is.EqualTo(2));
    }

    public static IEnumerable<TestCaseData> DeleteGuests => new[]
    {
        false,
        true
    }.Select(x => TestCases.Variant("TC-05", "FR-05", x ? "Referenced" : "Unreferenced", x));

    [TestCaseSource(nameof(DeleteGuests))]
    public async Task TC05_DeleteGuest_RespectsReservationHistory(bool referenced)
    {
        if (referenced)
        {
            await Database.CreateReservationAsync(Fixture);
        }

        await OpenPageAsync("/Guests");
        await Page.GetByRole(AriaRole.Row).Filter(new()
        {
            HasText = "Ada Rivera"
        }).GetByRole(AriaRole.Button, new()
        {
            Name = "Delete",
            Exact = true
        }).ClickAsync();
        await ConfirmAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync(referenced ? "history" : "deleted");
        await using var db = Database.CreateContext();
        Assert.That(await db.Guests.AnyAsync(x => x.Id == Fixture.GuestId), Is.EqualTo(referenced));
        Assert.That(await db.Reservations.CountAsync(), Is.EqualTo(referenced ? 1 : 0));
    }

    public static IEnumerable<TestCaseData> NameLengths => new[]
    {
        79,
        80,
        81
    }.Select(length => TestCases.Variant("TC-26", "FR-26", "FirstName_" + length, length));

    [TestCaseSource(nameof(NameLengths))]
    public async Task TC26_GuestNameLength_RespectsMaximum(int length)
    {
        // Arrange
        await OpenPageAsync("/Guests/Create");
        await new HotelForms(Page).FillGuestAsync();
        var name = new string('A', length);
        await FillFieldAsync("First name", name);
        // Act
        await SaveAsync();
        if (length <= 80)
        {
            await ReadCreatedIdAsync();
        }
        else
        {
            await ExpectErrorAsync("maximum length");
        }

        // Assert
        await using var db = Database.CreateContext();
        Assert.That(await db.Guests.CountAsync(), Is.EqualTo(length <= 80 ? 3 : 2));
        if (length <= 80)
        {
            Assert.That(await db.Guests.AnyAsync(guest => guest.FirstName == name), Is.True);
        }
    }
}
