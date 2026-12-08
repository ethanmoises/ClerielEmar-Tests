using ClerielEmar.Tests.Infrastructure;
using ClerielEmar.Tests.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Moises_Apostles_Cleriel_Emar.Models;

namespace ClerielEmar.Tests.Functional;

[TestFixture, Category("Functional"), Category("F-05")]
public class BillingManagementTests : PlaywrightTestBase
{
    public static IEnumerable<TestCaseData> UpperAmounts => new[]
    {
        999.99m,
        1000m,
        1000.01m
    }.Select(x => TestCases.Variant("TC-21", "FR-21,FR-22", "Amount_" + x.ToString(System.Globalization.CultureInfo.InvariantCulture).Replace('.', '_'), x));

    [TestCaseSource(nameof(UpperAmounts))]
    public async Task TC21_PaymentBalanceBoundary_AccuratelySettlesOrRejects(decimal amount)
    {
        var id = await Database.CreateReservationAsync(Fixture);
        await OpenPaymentFormAsync(id, amount);
        await SubmitPaymentAsync();
        if (amount > 1000)
        {
            await ExpectErrorAsync("exceeds");
        }
        else
        {
            await Page.WaitForURLAsync($"**/Billing/Details/{id}");
            await Assertions.Expect(Page.Locator("main")).ToContainTextAsync(amount == 1000 ? "Paid" : "Partially Paid");
        }

        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.Paid, Is.EqualTo(amount > 1000 ? 0 : amount));
            Assert.That(reservation.Balance, Is.EqualTo(amount > 1000 ? 1000 : 1000 - amount));
            Assert.That(reservation.Payments.Count, Is.EqualTo(amount > 1000 ? 0 : 1));
        });
    }

    public static IEnumerable<TestCaseData> LowerAmounts => new[]
    {
        -0.01m,
        0m,
        0.01m,
        0.001m
    }.Select(x => TestCases.Variant("TC-22", "FR-22", "Amount_" + x.ToString(System.Globalization.CultureInfo.InvariantCulture).Replace('.', '_').Replace('-', 'm'), x));

    [TestCaseSource(nameof(LowerAmounts))]
    public async Task TC22_PaymentMinimumAndPrecision_AreEnforced(decimal amount)
    {
        var id = await Database.CreateReservationAsync(Fixture);
        var before = await Database.ReadReservationAsync(id);
        await OpenPaymentFormAsync(id, amount);
        await SubmitPaymentAsync();
        if (amount == 0.01m)
        {
            await Page.WaitForURLAsync($"**/Billing/Details/{id}");
        }
        else
        {
            await Assertions.Expect(Page.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
        }

        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Payments.Count, Is.EqualTo(amount == 0.01m ? 1 : 0));
        Assert.That(reservation.Paid, Is.EqualTo(amount == 0.01m ? 0.01m : 0));
    }

    [Test, Property("TestCaseId", "TC-23"), Property("RequirementId", "FR-23")]
    public async Task TC23_FuturePaymentDate_IsRejected()
    {
        var id = await Database.CreateReservationAsync(Fixture);
        var before = await Database.ReadReservationAsync(id);
        await OpenPaymentFormAsync(id, 100);
        await FillFieldAsync("Payment date", DateOnly.FromDateTime(DateTime.Today.AddDays(1)).ToString("yyyy-MM-dd"));
        await SubmitPaymentAsync();
        await ExpectErrorAsync("future");
        var after = await Database.ReadReservationAsync(id);
        Assert.That(after.Payments, Is.Empty);
        Assert.That(after.Paid, Is.Zero);
        Assert.That(after.Balance, Is.EqualTo(before.Balance));
    }

    [Test, Property("TestCaseId", "TC-24"), Property("RequirementId", "FR-24")]
    public async Task TC24_FullRefund_PreservesOriginalPaymentAndShowsRefunded()
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.Cancelled, paid: 1000);
        var before = await Database.ReadReservationAsync(id);
        var original = before.Payments.Single().Id;
        await OpenPaymentFormAsync(id, 1000, "Refund", original);
        await SubmitPaymentAsync();
        await Page.WaitForURLAsync($"**/Billing/Details/{id}");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Refunded");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(reservation.Payments.Count, Is.EqualTo(2));
            Assert.That(reservation.Payments.Single(x => x.Kind == PaymentKind.Refund).OriginalPaymentId, Is.EqualTo(original));
            Assert.That(reservation.Paid, Is.Zero);
            Assert.That(reservation.Balance, Is.Zero);
        });
    }

    public static IEnumerable<TestCaseData> BadRefunds => new[]
    {
        "Excess",
        "MissingOriginal"
    }.Select(x => TestCases.Variant("TC-25", "FR-25", x, x));

    [TestCaseSource(nameof(BadRefunds))]
    public async Task TC25_InvalidRefund_IsRejectedWithoutLedgerChanges(string reason)
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.Cancelled, paid: 100);
        var before = await Database.ReadReservationAsync(id);
        var original = before.Payments.Single().Id;
        await OpenPaymentFormAsync(id, reason == "Excess" ? 100.01m : 100, "Refund", reason == "Excess" ? original : null);
        await SubmitPaymentAsync();
        await ExpectErrorAsync(reason == "Excess" ? "Refund exceeds" : "Select an original payment");
        var after = await Database.ReadReservationAsync(id);
        Assert.That(after.Payments.Count, Is.EqualTo(1));
        Assert.That(after.Paid, Is.EqualTo(100));
        Assert.That(after.Activities, Is.Empty);
    }

    [Test, Property("TestCaseId", "TC-35"), Property("RequirementId", "FR-33")]
    public async Task TC35_PaymentOnCancelledReservation_IsRejected()
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.Cancelled);
        await OpenPaymentFormAsync(id, 100);
        await SubmitPaymentAsync();
        await ExpectErrorAsync("cancelled");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Payments, Is.Empty);
        Assert.That(reservation.Status, Is.EqualTo(ReservationStatus.Cancelled));
    }

    [Test, Property("TestCaseId", "TC-36"), Property("RequirementId", "FR-34")]
    public async Task TC36_RefundOnCompletedStay_IsRejected()
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.CheckedOut, paid: 1000);
        var original = (await Database.ReadReservationAsync(id)).Payments.Single().Id;
        await OpenPaymentFormAsync(id, 100, "Refund", original);
        await SubmitPaymentAsync();
        await ExpectErrorAsync("Completed stays");
        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Payments.Count, Is.EqualTo(1));
        Assert.That(reservation.Paid, Is.EqualTo(1000));
    }

    public static IEnumerable<TestCaseData> RemainingRefunds => new[]
    {
        59.99m,
        60m,
        60.01m
    }.Select(amount => TestCases.Variant("TC-38", "FR-24,FR-25", "Amount_" + amount.ToString(System.Globalization.CultureInfo.InvariantCulture).Replace('.', '_'), amount));

    [TestCaseSource(nameof(RemainingRefunds))]
    public async Task TC38_RefundLimit_UsesRemainingOriginalAmount(decimal amount)
    {
        var id = await Database.CreateReservationAsync(Fixture, ReservationStatus.Cancelled, paid: 100);
        var original = (await Database.ReadReservationAsync(id)).Payments.Single().Id;
        await using (var db = Database.CreateContext())
        {
            db.Payments.Add(new Payment { ReservationId = id, Amount = 40, Kind = PaymentKind.Refund, OriginalPaymentId = original, Method = PaymentMethod.Cash, Date = DateOnly.FromDateTime(DateTime.Today) });
            await db.SaveChangesAsync();
        }

        await OpenPaymentFormAsync(id, amount, "Refund", original);
        await SubmitPaymentAsync();
        if (amount <= 60)
        {
            await Page.WaitForURLAsync($"**/Billing/Details/{id}");
        }
        else
        {
            await ExpectErrorAsync("Refund exceeds");
        }

        var reservation = await Database.ReadReservationAsync(id);
        Assert.That(reservation.Payments.Count, Is.EqualTo(amount <= 60 ? 3 : 2));
        Assert.That(reservation.Paid, Is.EqualTo(amount <= 60 ? 60 - amount : 60));
    }
}
