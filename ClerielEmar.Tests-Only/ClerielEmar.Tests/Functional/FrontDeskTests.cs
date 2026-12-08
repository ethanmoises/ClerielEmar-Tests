using ClerielEmar.Tests.Infrastructure;
using ClerielEmar.Tests.TestData;
using Microsoft.Playwright;
using Moises_Apostles_Cleriel_Emar.Models;

namespace ClerielEmar.Tests.Functional;

[TestFixture, Category("Functional"), Category("F-04")]
public class FrontDeskTests : PlaywrightTestBase
{
    async Task SubmitCheckInAsync(int id, bool verified = true, DateTime? time = null)
    {
        await OpenPageAsync($"/FrontDesk/CheckIn/{id}");
        await FillFieldAsync("Actual arrival time", (time ?? DateTime.Now.AddMinutes(-1)).ToString("yyyy-MM-ddTHH:mm"));
        if (verified)
        {
            await Page.GetByLabel("Guest identification verified", new()
            {
                Exact = true
            }).CheckAsync();
        }

        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = "Confirm check-in",
            Exact = true
        }).ClickAsync();
    }

    async Task SubmitCheckOutAsync(int id, DateTime? time = null)
    {
        await OpenPageAsync($"/FrontDesk/CheckOut/{id}");
        await FillFieldAsync("Actual departure time", (time ?? DateTime.Now).ToString("yyyy-MM-ddTHH:mm"));
        await Page.GetByLabel("Billing summary reviewed", new()
        {
            Exact = true
        }).CheckAsync();
        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = "Confirm check-out",
            Exact = true
        }).ClickAsync();
    }

    public static IEnumerable<TestCaseData> Eligible => new[]
    {
        ReservationStatus.Pending,
        ReservationStatus.Confirmed
    }.Select(x => TestCases.Variant("TC-16", "FR-16", x.ToString(), x));

    [TestCaseSource(nameof(Eligible))]
    public async Task TC16_EligibleCheckIn_RecordsArrivalAndOccupancy(ReservationStatus status)
    {
        var id = await Database.CreateReservationAsync(Fixture, status);
        var actual = DateTime.ParseExact(DateTime.Now.AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm"), "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
        await SubmitCheckInAsync(id, time: actual);
        await Page.WaitForURLAsync("**/FrontDesk");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.CheckedIn));
            Assert.That(reservation.CheckedInAt, Is.EqualTo(actual.ToUniversalTime()));
            Assert.That(reservation.Activities.Any(x => x.EventType == "CheckIn"), Is.True);
        });
        await OpenPageAsync($"/Rooms/Details/{Fixture.RoomId}");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Occupied");
    }

    public static IEnumerable<TestCaseData> Ineligible => new[]
    {
        "Unverified",
        "Cleaning",
        "Occupied",
        "Cancelled",
        "Duplicate",
        "OutsideDates"
    }.Select(x => TestCases.Variant("TC-17", "FR-17", x, x));

    [TestCaseSource(nameof(Ineligible))]
    public async Task TC17_IneligibleCheckIn_DoesNotChangeRecords(string reason)
    {
        var status = reason == "Cancelled" ? ReservationStatus.Cancelled : reason == "Duplicate" ? ReservationStatus.CheckedIn : ReservationStatus.Confirmed;
        var id = await Database.CreateReservationAsync(Fixture, status, condition: reason == "Cleaning" ? RoomCondition.Cleaning : RoomCondition.Ready);
        if (reason == "Occupied")
        {
            await Database.CreateReservationAsync(Fixture, ReservationStatus.CheckedIn, offset: -2, nights: 1);
        }

        var before = await Database.ReadReservationAsync(id);
        await SubmitCheckInAsync(id, reason != "Unverified", reason == "OutsideDates" ? DateTime.Today.AddDays(-1).AddHours(12) : null);
        await ExpectErrorAsync(reason switch
        {
            "Unverified" => "checkbox",
            "Cleaning" => "not ready",
            "Occupied" => "occupied",
            "OutsideDates" => "booked stay",
            _ => "not eligible"
        });
        var after = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(after.Status, Is.EqualTo(before.Status));
            Assert.That(after.CheckedInAt, Is.EqualTo(before.CheckedInAt));
            Assert.That(after.Activities, Is.Empty);
            Assert.That(after.Room.Condition, Is.EqualTo(before.Room.Condition));
        });
    }

    [Test, Property("TestCaseId", "TC-18"), Property("RequirementId", "FR-18")]
    public async Task TC18_SettledCheckout_RecordsDepartureAndCleaning()
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.CheckedIn, paid: 1000);
        var actual = DateTime.ParseExact(DateTime.Now.ToString("yyyy-MM-ddTHH:mm"), "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
        await SubmitCheckOutAsync(id, actual);
        await Page.WaitForURLAsync("**/FrontDesk");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.CheckedOut));
            Assert.That(reservation.CheckedOutAt, Is.EqualTo(actual.ToUniversalTime()));
            Assert.That(reservation.CheckedOutAt, Is.GreaterThanOrEqualTo(reservation.CheckedInAt!.Value));
            Assert.That(reservation.Room.Condition, Is.EqualTo(RoomCondition.Cleaning));
        });
        await OpenPageAsync($"/Rooms/Details/{Fixture.RoomId}");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Cleaning");
    }

    [Test, Property("TestCaseId", "TC-19"), Property("RequirementId", "FR-19")]
    public async Task TC19_OneCentBalance_BlocksCheckout()
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.CheckedIn, paid: 999.99m);
        await SubmitCheckOutAsync(id);
        await ExpectErrorAsync("outstanding balance");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.CheckedIn));
            Assert.That(reservation.CheckedOutAt, Is.Null);
            Assert.That(reservation.Room.Condition, Is.EqualTo(RoomCondition.Ready));
        });
    }

    public static IEnumerable<TestCaseData> BadCheckout => new[]
    {
        "NotCheckedIn",
        "AlreadyCheckedOut",
        "BeforeArrival"
    }.Select(x => TestCases.Variant("TC-20", "FR-20", x, x));

    [TestCaseSource(nameof(BadCheckout))]
    public async Task TC20_InvalidCheckout_PreservesStateAndTimes(string reason)
    {
        var status = reason == "NotCheckedIn" ? ReservationStatus.Confirmed : reason == "AlreadyCheckedOut" ? ReservationStatus.CheckedOut : ReservationStatus.CheckedIn;
        var id = await Database.CreateReservationAsync(Fixture, status, paid: 1000);
        var before = await Database.ReadReservationAsync(id);
        await SubmitCheckOutAsync(id, reason == "BeforeArrival" ? DateTime.Now.AddHours(-3) : null);
        await ExpectErrorAsync(reason == "BeforeArrival" ? "precede check-in" : "not checked in");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.Status, Is.EqualTo(before.Status));
            Assert.That(reservation.CheckedOutAt, Is.EqualTo(before.CheckedOutAt));
            Assert.That(reservation.Room.Condition, Is.EqualTo(before.Room.Condition));
        });
    }

    [Test, Property("TestCaseId", "TC-34"), Property("RequirementId", "FR-32")]
    public async Task TC34_CheckoutWithoutBillingReview_IsRejected()
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.CheckedIn, paid: 1000);
        await OpenPageAsync($"/FrontDesk/CheckOut/{id}");
        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = "Confirm check-out",
            Exact = true
        }).ClickAsync();
        await ExpectErrorAsync("checkbox");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.CheckedIn));
        Assert.That(reservation.CheckedOutAt, Is.Null);
        Assert.That(reservation.Room.Condition, Is.EqualTo(RoomCondition.Ready));
    }
}
