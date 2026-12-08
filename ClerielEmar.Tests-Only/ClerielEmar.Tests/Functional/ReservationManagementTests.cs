using ClerielEmar.Tests.Infrastructure;
using ClerielEmar.Tests.PageObjects;
using ClerielEmar.Tests.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Moises_Apostles_Cleriel_Emar.Models;

namespace ClerielEmar.Tests.Functional;

[TestFixture, Category("Functional"), Category("F-03")]
public class ReservationManagementTests : PlaywrightTestBase
{
    DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [Test, Property("TestCaseId", "TC-11"), Property("RequirementId", "FR-11")]
    public async Task TC11_AvailabilitySelection_CreatesAccurateReservation()
    {
        await OpenPageAsync("/Availability");
        await FillFieldAsync("Check-in", Today.ToString("yyyy-MM-dd"));
        await FillFieldAsync("Check-out", Today.AddDays(2).ToString("yyyy-MM-dd"));
        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = "Search availability"
        }).ClickAsync();
        await Page.Locator("#room-cards article").Filter(new()
        {
            HasText = "ROOM T-101"
        }).GetByRole(AriaRole.Link, new()
        {
            Name = "Select room",
            Exact = true
        }).ClickAsync();
        await Assertions.Expect(Page.GetByLabel("Check-out date", new()
        {
            Exact = true
        })).ToHaveValueAsync(Today.AddDays(2).ToString("yyyy-MM-dd"));
        await Assertions.Expect(Page.GetByLabel(new System.Text.RegularExpressions.Regex("^Room number"))).ToHaveValueAsync(Fixture.RoomId.ToString());
        await new HotelForms(Page).FillReservationAsync(Fixture.GuestId, Fixture.RoomId, Today, Today.AddDays(2));
        await SaveAsync();
        var id = await ReadCreatedIdAsync();
        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.GuestId, Is.EqualTo(Fixture.GuestId));
            Assert.That(reservation.RoomId, Is.EqualTo(Fixture.RoomId));
            Assert.That(reservation.Arrival, Is.EqualTo(Today));
            Assert.That(reservation.Departure, Is.EqualTo(Today.AddDays(2)));
            Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.Confirmed));
            Assert.That(reservation.Adults, Is.EqualTo(1));
            Assert.That(reservation.Children, Is.Zero);
            Assert.That(reservation.NightlyRate, Is.EqualTo(1000));
            Assert.That(reservation.Total, Is.EqualTo(2000));
            Assert.That(reservation.SpecialRequests, Is.EqualTo("Quiet room requested"));
        });
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("\u20B12,000.00");
    }

    public static IEnumerable<TestCaseData> DateBoundaries => new[]
    {
        -1,
        0,
        1
    }.Select(x => TestCases.Variant("TC-12", "FR-12", "Nights_" + (x < 0 ? "m1" : x), x));

    [TestCaseSource(nameof(DateBoundaries))]
    public async Task TC12_DepartureBoundary_RequiresPositiveStay(int nights)
    {
        await OpenPageAsync("/Reservations/Create");
        await new HotelForms(Page).FillReservationAsync(Fixture.GuestId, Fixture.RoomId, Today, Today.AddDays(nights));
        await SaveAsync();
        if (nights > 0)
        {
            await ReadCreatedIdAsync();
        }
        else
        {
            await ExpectErrorAsync("after arrival");
        }

        await using var db = Database.CreateContext();
        Assert.That(await db.Reservations.CountAsync(), Is.EqualTo(nights > 0 ? 1 : 0));
    }

    public static IEnumerable<TestCaseData> CapacityBoundaries => new[]
    {
        1,
        2,
        3
    }.Select(x => TestCases.Variant("TC-13", "FR-13", "Adults_" + x, x));

    [TestCaseSource(nameof(CapacityBoundaries))]
    public async Task TC13_PartySize_RespectsRoomCapacity(int adults)
    {
        await OpenPageAsync("/Reservations/Create");
        await new HotelForms(Page).FillReservationAsync(Fixture.GuestId, Fixture.RoomId, Today, Today.AddDays(1), adults);
        await SaveAsync();
        if (adults <= 2)
        {
            await ReadCreatedIdAsync();
        }
        else
        {
            await ExpectErrorAsync("capacity");
        }

        await using var db = Database.CreateContext();
        Assert.That(await db.Reservations.CountAsync(), Is.EqualTo(adults <= 2 ? 1 : 0));
    }

    public static IEnumerable<TestCaseData> Intervals => new[]
    {
        0,
        1
    }.Select(x => TestCases.Variant("TC-14", "FR-14", x == 0 ? "Overlap" : "Adjacent", x));

    [TestCaseSource(nameof(Intervals))]
    public async Task TC14_StayIntervals_RejectOverlapAndAllowAdjacency(int offset)
    {
        var existing = await Database.CreateReservationAsync(Fixture);
        await OpenPageAsync("/Reservations/Create");
        await new HotelForms(Page).FillReservationAsync(Fixture.OtherGuestId, Fixture.RoomId, Today.AddDays(offset), Today.AddDays(offset + 1));
        await SaveAsync();
        if (offset == 1)
        {
            await ReadCreatedIdAsync();
        }
        else
        {
            await ExpectErrorAsync("already reserved");
        }

        await using var db = Database.CreateContext();
        Assert.That(await db.Reservations.CountAsync(), Is.EqualTo(offset == 1 ? 2 : 1));
        Assert.That((await db.Reservations.FindAsync(existing))!.Status, Is.EqualTo(ReservationStatus.Confirmed));
    }

    [Test, Property("TestCaseId", "TC-15"), Property("RequirementId", "FR-15")]
    public async Task TC15_CancelReservation_PreservesHistoryAndReleasesAvailability()
    {
        var id = await Database.CreateReservationAsync(Fixture);
        await OpenPageAsync($"/Reservations/Details/{id}");
        await Page.GetByRole(AriaRole.Button, new()
        {
            Name = "Cancel reservation",
            Exact = true
        }).ClickAsync();
        await ConfirmAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("cancelled");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.Cancelled));
        Assert.That(reservation.Activities.Any(x => x.EventType == "Cancel"), Is.True);
        await OpenPageAsync("/Availability");
        await Assertions.Expect(Page.Locator("#room-cards article").Filter(new()
        {
            HasText = "ROOM T-101"
        })).ToHaveCountAsync(1);
    }

    [Test, Property("TestCaseId", "TC-30"), Property("RequirementId", "FR-30")]
    public async Task TC30_EditReservation_PreservesAgreedRateAndUpdatesStay()
    {
        var id = await Database.CreateReservationAsync(Fixture);
        await using (var db = Database.CreateContext())
        {
            (await db.RoomTypes.FindAsync(Fixture.TypeId))!.NightlyRate = 1500;
            await db.SaveChangesAsync();
        }

        await OpenPageAsync($"/Reservations/Edit/{id}");
        await SelectOptionAsync("Select existing guest", Fixture.OtherGuestId.ToString());
        await FillFieldAsync("Check-out date", Today.AddDays(2).ToString("yyyy-MM-dd"));
        await FillFieldAsync("Special requests", "Updated arrival request");
        await SaveAsync(true);
        await ReadCreatedIdAsync();
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Ben Cruz");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Updated arrival request");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.GuestId, Is.EqualTo(Fixture.OtherGuestId));
        Assert.That(reservation.NightlyRate, Is.EqualTo(1000));
        Assert.That(reservation.Total, Is.EqualTo(2000));
        Assert.That(reservation.SpecialRequests, Is.EqualTo("Updated arrival request"));
    }

    public static IEnumerable<TestCaseData> InvalidParties => new[]
    {
        TestCases.Variant("TC-31", "FR-13", "ZeroAdults", 0, 0),
        TestCases.Variant("TC-31", "FR-13", "NegativeChildren", 1, -1),
        TestCases.Variant("TC-31", "FR-13", "ChildrenOverCapacity", 1, 2)
    };

    [TestCaseSource(nameof(InvalidParties))]
    public async Task TC31_InvalidGuestCounts_AreRejected(int adults, int children)
    {
        await OpenPageAsync("/Reservations/Create");
        await new HotelForms(Page).FillReservationAsync(Fixture.GuestId, Fixture.RoomId, Today, Today.AddDays(1), adults, children);
        await SaveAsync();
        await ExpectErrorAsync("capacity");
        await using var db = Database.CreateContext();
        Assert.That(await db.Reservations.CountAsync(), Is.Zero);
    }

    public static IEnumerable<TestCaseData> UnavailableConditions => new[]
    {
        RoomCondition.Cleaning,
        RoomCondition.Maintenance
    }.Select(condition => TestCases.Variant("TC-32", "FR-31", condition.ToString(), condition));

    [TestCaseSource(nameof(UnavailableConditions))]
    public async Task TC32_UnavailableRoom_CannotBeBooked(RoomCondition condition)
    {
        await using (var db = Database.CreateContext())
        {
            (await db.Rooms.FindAsync(Fixture.RoomId))!.Condition = condition;
            await db.SaveChangesAsync();
        }

        await OpenPageAsync("/Reservations/Create");
        await new HotelForms(Page).FillReservationAsync(Fixture.GuestId, Fixture.RoomId, Today, Today.AddDays(1));
        await SaveAsync();
        await ExpectErrorAsync("unavailable");
        await using var read = Database.CreateContext();
        Assert.That(await read.Reservations.CountAsync(), Is.Zero);
        Assert.That((await read.Rooms.FindAsync(Fixture.RoomId))!.Condition, Is.EqualTo(condition));
    }

    public static IEnumerable<TestCaseData> ClosedReservations => new[]
    {
        ReservationStatus.CheckedIn,
        ReservationStatus.CheckedOut,
        ReservationStatus.Cancelled
    }.Select(status => TestCases.Variant("TC-33", "FR-30", status.ToString(), status));

    [TestCaseSource(nameof(ClosedReservations))]
    public async Task TC33_IneligibleReservationEdit_IsRejected(ReservationStatus status)
    {
        var id = await Database.CreateReservationAsync(Fixture, status, paid: status == ReservationStatus.CheckedOut ? 1000 : 0);
        await OpenPageAsync($"/Reservations/Edit/{id}");
        await SelectOptionAsync("Reservation status", "Confirmed");
        await FillFieldAsync("Special requests", "Should not persist");
        await SaveAsync(true);
        await ExpectErrorAsync("Only pending or confirmed");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Status, Is.EqualTo(status));
        Assert.That(reservation.SpecialRequests, Is.EqualTo("Baseline request"));
    }
}
