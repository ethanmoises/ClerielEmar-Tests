using Microsoft.Playwright;

namespace ClerielEmar.Tests.PageObjects;

public sealed class HotelForms(IPage page)
{
    async Task Input(string name, string value) => await page.GetByLabel(name, new() { Exact = true }).FillAsync(value);
    async Task Pick(string name, string value) => await page.GetByLabel(new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?:\s|$)")).SelectOptionAsync(value);
    public async Task FillGuestAsync(string first = "Cora", string last = "Santos", string email = "cora@example.test")
    {
        await Input("First name", first);
        await Input("Last name", last);
        await Input("Email address", email);
        await Input("Contact number", "09175550123");
        await Input("Nationality", "Filipino");
        await Input("Address", "Quezon City");
        await Input("Identification type", "Passport");
        await Input("Identification number", "TEST-CORA");
    }

    public async Task FillRoomAsync(int type, string number = "T-103")
    {
        await Pick("Room type", type.ToString());
        await Input("Room number", number);
        await Input("Floor", "3");
        await Pick("Room condition", "Ready");
    }

    public async Task FillRoomTypeAsync(string capacity = "2", string rate = "1000.00")
    {
        await Input("Room type name", "Test Deluxe");
        await Input("Maximum capacity", capacity);
        await Input("Nightly rate (PHP)", rate);
        await Input("Bed configuration", "King bed");
        await Input("Amenities (comma separated)", "Wi-Fi, Breakfast");
        await Input("Description", "Test Deluxe description");
    }

    public async Task FillReservationAsync(int guest, int room, DateOnly arrival, DateOnly departure, int adults = 1, int children = 0)
    {
        await Pick("Select existing guest", guest.ToString());
        await Pick("Room number", room.ToString());
        await Pick("Reservation status", "Confirmed");
        await Input("Check-in date", arrival.ToString("yyyy-MM-dd"));
        await Input("Check-out date", departure.ToString("yyyy-MM-dd"));
        await Input("Adults", adults.ToString());
        await Input("Children", children.ToString());
        await Input("Special requests", "Quiet room requested");
    }
}
