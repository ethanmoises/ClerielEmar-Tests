using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moises_Apostles_Cleriel_Emar.Data;
using Moises_Apostles_Cleriel_Emar.Models;
using MySql.Data.MySqlClient;

namespace ClerielEmar.Tests.Infrastructure;

public sealed class TestDatabaseFixture
{
    public string ConnectionString
    {
        get;
    }

    public TestDatabaseFixture()
    {
        var config = new ConfigurationBuilder().AddUserSecrets<ApplicationDbContextFactory>().AddEnvironmentVariables().Build();
        ConnectionString = DatabaseConfiguration.Connection(config, "Testing");
    }

    public ApplicationDbContext CreateContext() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseMySQL(ConnectionString).Options);
    public async Task VerifyDatabaseAsync(ApplicationDbContext db)
    {
        var cs = new MySqlConnectionStringBuilder(db.Database.GetConnectionString());
        if (cs.Database != "cleriel_emar_test")
        {
            throw new InvalidOperationException("REFUSED: test database must be cleriel_emar_test.");
        }

        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT DATABASE()";
        if ((string?)await command.ExecuteScalarAsync() != "cleriel_emar_test")
        {
            throw new InvalidOperationException("REFUSED: connected database is not the isolated test database.");
        }
    }

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await VerifyDatabaseAsync(db);
        await db.Database.MigrateAsync();
    }

    public async Task ResetAsync()
    {
        await using var db = CreateContext();
        await VerifyDatabaseAsync(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Payments.Where(x => x.Kind == PaymentKind.Refund).ExecuteDeleteAsync();
        await db.Payments.ExecuteDeleteAsync();
        await db.ReservationActivities.ExecuteDeleteAsync();
        await db.Reservations.ExecuteDeleteAsync();
        await db.Rooms.ExecuteDeleteAsync();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM `RoomTypeAmenities`");
        await db.RoomTypes.ExecuteDeleteAsync();
        await db.Amenities.ExecuteDeleteAsync();
        await db.Guests.ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    public async Task<TestRecords> CreateBaselineAsync()
    {
        await using var db = CreateContext();
        var guest = new GuestEntity
        {
            FirstName = "Ada",
            LastName = "Rivera",
            Email = "ada@example.test",
            Phone = "09170000001",
            Nationality = "Filipino",
            Address = "Manila",
            IdentificationType = "Passport",
            IdentificationNumber = "TEST-A"
        };
        var otherGuest = new GuestEntity
        {
            FirstName = "Ben",
            LastName = "Cruz",
            Email = "ben@example.test",
            Phone = "09170000002",
            Nationality = "British"
        };
        var type = new RoomType
        {
            Name = "Test Standard",
            Capacity = 2,
            NightlyRate = 1000,
            BedConfiguration = "King bed",
            Description = "Functional test accommodation"
        };
        var room = new RoomEntity
        {
            Number = "T-101",
            RoomType = type,
            Floor = 1
        };
        var second = new RoomEntity
        {
            Number = "T-102",
            RoomType = type,
            Floor = 2
        };
        db.AddRange(guest, otherGuest, room, second);
        await db.SaveChangesAsync();
        return new(guest.Id, otherGuest.Id, type.Id, room.Id);
    }

    public async Task<int> CreateReservationAsync(TestRecords seed, ReservationStatus status = ReservationStatus.Confirmed, decimal paid = 0, int offset = 0, int nights = 1, RoomCondition condition = RoomCondition.Ready)
    {
        await using var db = CreateContext();
        var day = DateOnly.FromDateTime(DateTime.Today).AddDays(offset);
        var reservation = new Reservation
        {
            GuestId = seed.GuestId,
            RoomId = seed.RoomId,
            Arrival = day,
            Departure = day.AddDays(nights),
            Adults = 1,
            NightlyRate = 1000,
            Status = status,
            SpecialRequests = "Baseline request"
        };
        if (status is ReservationStatus.CheckedIn or ReservationStatus.CheckedOut)
        {
            reservation.CheckedInAt = DateTime.UtcNow.AddHours(-2);
        }

        if (status == ReservationStatus.CheckedOut)
        {
            reservation.CheckedOutAt = DateTime.UtcNow.AddHours(-1);
        }

        if (paid > 0)
        {
            reservation.Payments.Add(new()
            {
                Amount = paid,
                Method = PaymentMethod.Cash,
                Date = DateOnly.FromDateTime(DateTime.Today),
                Reference = "FIXTURE"
            });
        }

        db.Reservations.Add(reservation);
        (await db.Rooms.FindAsync(seed.RoomId))!.Condition = condition;
        await db.SaveChangesAsync();
        return reservation.Id;
    }

    public async Task<Reservation> ReadReservationAsync(int id)
    {
        await using var db = CreateContext();
        return await db.Reservations.AsNoTracking().Include(x => x.Payments).Include(x => x.Activities).Include(x => x.Room).SingleAsync(x => x.Id == id);
    }
}

public record TestRecords(int GuestId, int OtherGuestId, int TypeId, int RoomId);
