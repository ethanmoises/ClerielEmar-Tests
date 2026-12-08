using ClerielEmar.Tests.Infrastructure;
using ClerielEmar.Tests.PageObjects;
using ClerielEmar.Tests.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Moises_Apostles_Cleriel_Emar.Models;

namespace ClerielEmar.Tests.Functional;

[TestFixture, Category("Functional"), Category("F-02")]
public class RoomManagementTests : PlaywrightTestBase
{
    [Test, Property("TestCaseId", "TC-06"), Property("RequirementId", "FR-06")]
    public async Task TC06_CreateRoom_LinksExistingRoomType()
    {
        await OpenPageAsync("/Rooms/Create");
        await new HotelForms(Page).FillRoomAsync(Fixture.TypeId);
        await SaveAsync();
        var id = await ReadCreatedIdAsync();
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("T-103");
        await using var db = Database.CreateContext();
        var room = await db.Rooms.FindAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(room!.RoomTypeId, Is.EqualTo(Fixture.TypeId));
            Assert.That(room.Floor, Is.EqualTo(3));
            Assert.That(db.Rooms.Count(), Is.EqualTo(3));
        });
    }

    [Test, Property("TestCaseId", "TC-07"), Property("RequirementId", "FR-07")]
    public async Task TC07_EditRoom_ChangesFloorAndReadiness()
    {
        await using (var db = Database.CreateContext())
        {
            (await db.Rooms.FindAsync(Fixture.RoomId))!.Condition = RoomCondition.Cleaning;
            await db.SaveChangesAsync();
        }

        await OpenPageAsync($"/Rooms/Edit/{Fixture.RoomId}");
        await FillFieldAsync("Floor", "4");
        await SelectOptionAsync("Room condition", "Ready");
        await SaveAsync(true);
        await Page.WaitForURLAsync($"**/Rooms/Details/{Fixture.RoomId}");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Available");
        await using var read = Database.CreateContext();
        var room = await read.Rooms.FindAsync(Fixture.RoomId);
        Assert.Multiple(() =>
        {
            Assert.That(room!.Floor, Is.EqualTo(4));
            Assert.That(room.Condition, Is.EqualTo(RoomCondition.Ready));
        });
    }

    [Test, Property("TestCaseId", "TC-08"), Property("RequirementId", "FR-08")]
    public async Task TC08_DuplicateRoomNumber_IsRejected()
    {
        await OpenPageAsync("/Rooms/Create");
        await new HotelForms(Page).FillRoomAsync(Fixture.TypeId, "T-101");
        await SaveAsync();
        await ExpectErrorAsync("already exists");
        await using var db = Database.CreateContext();
        Assert.That(await db.Rooms.CountAsync(), Is.EqualTo(2));
        Assert.That((await db.Rooms.FindAsync(Fixture.RoomId))!.Floor, Is.EqualTo(1));
    }

    public static IEnumerable<TestCaseData> TypeBoundaries
    {
        get
        {
            foreach (var cap in new[]
            {
                0,
                1,
                30,
                31
            }

            )
            {
                yield return TestCases.Variant("TC-09", "FR-09", "Capacity_" + cap, cap.ToString(), "1000", cap is >= 1 and <= 30);
            }

            foreach (var (rate, accepted) in new[]
            {
                ("-0.01", false), ("0", false), ("0.01", true), ("0.001", false),
                ("9999999999.98", true), ("9999999999.99", true), ("10000000000.00", false)
            })
            {
                yield return TestCases.Variant("TC-09", "FR-09", "Rate_" + rate.Replace('.', '_').Replace('-', 'm'), "2", rate, accepted);
            }
        }
    }

    [TestCaseSource(nameof(TypeBoundaries))]
    public async Task TC09_RoomTypeBoundaries_AreEnforced(string capacity, string rate, bool valid)
    {
        await OpenPageAsync("/RoomTypes/Create");
        await new HotelForms(Page).FillRoomTypeAsync(capacity, rate);
        await SaveAsync();
        if (valid)
        {
            await ReadCreatedIdAsync();
            await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Test Deluxe");
        }
        else
        {
            await ExpectErrorAsync("valid capacity and rate");
        }

        await using var db = Database.CreateContext();
        Assert.That(await db.RoomTypes.CountAsync(), Is.EqualTo(valid ? 2 : 1));
        if (valid)
        {
            var savedType = await db.RoomTypes.SingleAsync(type => type.Name == "Test Deluxe");
            Assert.That(savedType.Capacity, Is.EqualTo(int.Parse(capacity)));
            Assert.That(savedType.NightlyRate, Is.EqualTo(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    public static IEnumerable<TestCaseData> ProtectedAccommodation => new[]
    {
        "Rooms",
        "RoomTypes"
    }.Select(x => TestCases.Variant("TC-10", "FR-10", x, x));

    [TestCaseSource(nameof(ProtectedAccommodation))]
    public async Task TC10_ReferencedAccommodation_CannotBeDeleted(string section)
    {
        if (section == "Rooms")
        {
            await Database.CreateReservationAsync(Fixture);
        }

        await OpenPageAsync("/" + section);
        if (section == "Rooms")
        {
            await Page.Locator("#room-cards article").Filter(new()
            {
                HasText = "ROOM T-101"
            }).GetByRole(AriaRole.Button, new()
            {
                Name = "Delete",
                Exact = true
            }).ClickAsync();
        }
        else
        {
            await Page.Locator("#room-cards article").Filter(new()
            {
                HasText = "Test Standard"
            }).GetByRole(AriaRole.Button, new()
            {
                Name = "Delete",
                Exact = true
            }).ClickAsync();
        }

        await ConfirmAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync(section == "Rooms" ? "history" : "used by rooms");
        await using var db = Database.CreateContext();
        Assert.That(await db.Rooms.CountAsync(), Is.EqualTo(2));
        Assert.That(await db.RoomTypes.CountAsync(), Is.EqualTo(1));
    }

    public static IEnumerable<TestCaseData> Floors => new[]
    {
        -1,
        0,
        200,
        201
    }.Select(floor => TestCases.Variant("TC-27", "FR-27", "Floor_" + floor, floor));

    [TestCaseSource(nameof(Floors))]
    public async Task TC27_RoomFloor_RespectsAllowedRange(int floor)
    {
        await OpenPageAsync("/Rooms/Create");
        await new HotelForms(Page).FillRoomAsync(Fixture.TypeId);
        await FillFieldAsync("Floor", floor.ToString());
        await SaveAsync();
        if (floor is >= 0 and <= 200)
        {
            await ReadCreatedIdAsync();
        }
        else
        {
            await ExpectErrorAsync("valid floor");
        }

        await using var db = Database.CreateContext();
        Assert.That(await db.Rooms.CountAsync(), Is.EqualTo(floor is >= 0 and <= 200 ? 3 : 2));
    }

    [Test, Property("TestCaseId", "TC-28"), Property("RequirementId", "FR-28")]
    public async Task TC28_DeleteUnreferencedAccommodation_RemovesOnlySelectedRecords()
    {
        await OpenPageAsync("/RoomTypes/Create");
        await new HotelForms(Page).FillRoomTypeAsync();
        await SaveAsync();
        var typeId = await ReadCreatedIdAsync();
        await OpenPageAsync("/Rooms/Create");
        await new HotelForms(Page).FillRoomAsync(typeId, "T-DELETE");
        await SaveAsync();
        var roomId = await ReadCreatedIdAsync();
        await OpenPageAsync("/Rooms");
        await Page.Locator("#room-cards article").Filter(new()
        {
            HasText = "ROOM T-DELETE"
        }).GetByRole(AriaRole.Button, new()
        {
            Name = "Delete",
            Exact = true
        }).ClickAsync();
        await ConfirmAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("deleted");
        await OpenPageAsync("/RoomTypes");
        await Page.Locator("#room-cards article").Filter(new()
        {
            HasText = "Test Deluxe"
        }).GetByRole(AriaRole.Button, new()
        {
            Name = "Delete",
            Exact = true
        }).ClickAsync();
        await ConfirmAsync();
        await Assertions.Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("deleted");
        await using var db = Database.CreateContext();
        Assert.That(await db.Rooms.AnyAsync(room => room.Id == roomId), Is.False);
        Assert.That(await db.RoomTypes.AnyAsync(type => type.Id == typeId), Is.False);
        Assert.That(await db.Rooms.CountAsync(), Is.EqualTo(2));
    }

    [Test, Property("TestCaseId", "TC-29"), Property("RequirementId", "FR-29")]
    public async Task TC29_EditRoomType_PersistsAccommodationDetails()
    {
        await OpenPageAsync($"/RoomTypes/Edit/{Fixture.TypeId}");
        await FillFieldAsync("Room type name", "Updated Standard");
        await FillFieldAsync("Maximum capacity", "3");
        await FillFieldAsync("Nightly rate (PHP)", "1500.50");
        await FillFieldAsync("Bed configuration", "Two queen beds");
        await FillFieldAsync("Amenities (comma separated)", "Wi-Fi, Breakfast");
        await SaveAsync(true);
        await ReadCreatedIdAsync();
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("Updated Standard");
        await Assertions.Expect(Page.Locator("main")).ToContainTextAsync("\u20B11,500.50");
        await using var db = Database.CreateContext();
        var type = await db.RoomTypes.Include(type => type.Amenities).SingleAsync(type => type.Id == Fixture.TypeId);
        Assert.That(type.Capacity, Is.EqualTo(3));
        Assert.That(type.NightlyRate, Is.EqualTo(1500.50m));
        Assert.That(type.BedConfiguration, Is.EqualTo("Two queen beds"));
        Assert.That(type.Amenities.Select(amenity => amenity.Name), Is.EquivalentTo(new[] { "Wi-Fi", "Breakfast" }));
    }

    public static IEnumerable<TestCaseData> MissingAccommodationFields => new[]
    {
        "Room number",
        "Room type",
        "Room type name",
        "Bed configuration"
    }.Select(fieldName => TestCases.Variant("TC-37", "FR-35", fieldName.Replace(' ', '_'), fieldName));

    [TestCaseSource(nameof(MissingAccommodationFields))]
    public async Task TC37_RequiredAccommodationFields_AreValidated(string fieldName)
    {
        var roomForm = fieldName is "Room number" or "Room type";
        await OpenPageAsync(roomForm ? "/Rooms/Create" : "/RoomTypes/Create");
        if (roomForm)
        {
            await new HotelForms(Page).FillRoomAsync(Fixture.TypeId);
        }
        else
        {
            await new HotelForms(Page).FillRoomTypeAsync();
        }

        if (fieldName == "Room type")
        {
            await SelectOptionAsync(fieldName, "");
        }
        else
        {
            await FillFieldAsync(fieldName, "");
        }

        await SaveAsync();
        await ExpectErrorAsync(fieldName == "Room type" ? "invalid" : roomForm ? "room number" : "required");
        await using var db = Database.CreateContext();
        Assert.That(await db.Rooms.CountAsync(), Is.EqualTo(2));
        Assert.That(await db.RoomTypes.CountAsync(), Is.EqualTo(1));
    }

    [Test, Property("TestCaseId", "TC-39"), Property("RequirementId", "FR-36")]
    public async Task TC39_ReducingCapacityBelowActiveParty_IsRejected()
    {
        var id = await Database.CreateReservationAsync(Fixture);
        await using (var db = Database.CreateContext())
        {
            (await db.Reservations.FindAsync(id))!.Adults = 2;
            await db.SaveChangesAsync();
        }

        await OpenPageAsync($"/RoomTypes/Edit/{Fixture.TypeId}");
        await FillFieldAsync("Maximum capacity", "1");
        await SaveAsync(true);
        await ExpectErrorAsync("active reservation");
        await using var read = Database.CreateContext();
        Assert.That((await read.RoomTypes.FindAsync(Fixture.TypeId))!.Capacity, Is.EqualTo(2));
        Assert.That((await read.Reservations.FindAsync(id))!.Adults, Is.EqualTo(2));
    }

    [Test, Property("TestCaseId", "TC-40"), Property("RequirementId", "FR-37")]
    public async Task TC40_DuplicateRoomTypeName_IsRejected()
    {
        await OpenPageAsync("/RoomTypes/Create");
        await new HotelForms(Page).FillRoomTypeAsync();
        await FillFieldAsync("Room type name", "Test Standard");
        await SaveAsync();
        await ExpectErrorAsync("already exists");
        await using var db = Database.CreateContext();
        Assert.That(await db.RoomTypes.CountAsync(), Is.EqualTo(1));
    }

    public static IEnumerable<TestCaseData> ImageInputs => new[]
    {
        "BelowLimit",
        "AtLimit",
        "AboveLimit",
        "InvalidFile"
    }.Select(input => TestCases.Variant("TC-41", "FR-38", input, input));

    [TestCaseSource(nameof(ImageInputs))]
    public async Task TC41_RoomImage_EnforcesFormatAndSizeLimit(string input)
    {
        await OpenPageAsync("/RoomTypes/Create");
        await new HotelForms(Page).FillRoomTypeAsync();
        var image = await File.ReadAllBytesAsync(Path.Combine(TestRun.Host.Root, "wwwroot", "images", "room.jpg"));
        var bytes = input == "InvalidFile" ? new byte[]
        {
            1,
            2,
            3,
            4
        }

        : new byte[5 * 1024 * 1024 + (input == "BelowLimit" ? -1 : input == "AboveLimit" ? 1 : 0)];
        if (input != "InvalidFile")
        {
            Array.Copy(image, bytes, image.Length);
        }

        await Page.Locator("input[name='Image']").SetInputFilesAsync(new FilePayload { Name = "test-room.jpg", MimeType = "image/jpeg", Buffer = bytes });
        await SaveAsync();
        if (input is "BelowLimit" or "AtLimit")
        {
            var id = await ReadCreatedIdAsync();
            await using var db = Database.CreateContext();
            var type = await db.RoomTypes.FindAsync(id);
            Assert.That(type!.ImagePath, Does.StartWith("/uploads/"));
            Assert.That(File.Exists(Path.Combine(TestRun.Host.Storage, "wwwroot", type.ImagePath.TrimStart('/'))), Is.True);
        }
        else
        {
            await ExpectErrorAsync(input == "AboveLimit" ? "5 MB" : "JPEG or PNG");
            await using var db = Database.CreateContext();
            Assert.That(await db.RoomTypes.CountAsync(), Is.EqualTo(1));
        }
    }
}

