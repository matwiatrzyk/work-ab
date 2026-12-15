using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Seeded rooms: 1 Wisla (WAW, projektor/wideokonferencja/tablica), 5 Pilica (WAW, no equipment),
    // 6 Bzura (WAW, inactive), 7 Tejo (LIS), 8 Douro (LIS).
    // Fixed week (October 2026, before the factory default date of 2026-12-01).
    // Warsaw is UTC+2 and Lisbon UTC+1 until 2026-10-25.
    // Week of Mon 2026-10-12: WAW 04:00Z .. next Mon 2026-10-19 04:00Z; LIS 05:00Z .. 2026-10-19 05:00Z.
    private static readonly DateTimeOffset Wednesday = DateTimeOffset.Parse("2026-10-14T10:00:00Z");

    private static ApiFactory Start(DateTimeOffset now, out HttpClient client)
    {
        var app = new ApiFactory();
        client = app.CreateClient(); // starts the host and seeds data using the default clock
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        app.Clock.AdjustTime(now);
        // Isolate from seeded bookings so that the counts below are exact.
        using var c = app.Services.GetRequiredService<Db>().Open();
        c.Execute("DELETE FROM bookings");
        return app;
    }

    private static void Add(ApiFactory app, int room, string startsUtc, string status = "confirmed")
    {
        using var c = app.Services.GetRequiredService<Db>().Open();
        var start = DateTime.SpecifyKind(DateTime.Parse(startsUtc).ToUniversalTime(), DateTimeKind.Utc);
        c.Execute(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc) "
                + "VALUES(@room,1,1,'t',1,@start,@end,@status,0,0,@created)",
            new
            {
                room,
                start,
                end = start.AddHours(1),
                status,
                created = start.AddDays(-2),
            }
        );
    }

    private static async Task<Dictionary<int, int>> Counts(HttpClient client, string query = "")
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms" + query);
        return rooms!.ToDictionary(
            r => r.GetProperty("id").GetInt32(),
            r => r.GetProperty("weekly_booking_count").GetInt32()
        );
    }

    [Test]
    public async Task Counts_confirmed_bookings_from_start_inclusive_to_end_exclusive_in_warsaw()
    {
        using var app = Start(Wednesday, out var client);
        Add(app, 1, "2026-10-12T03:59:59Z"); // before the start: previous week
        Add(app, 1, "2026-10-12T04:00:00Z"); // start, included
        Add(app, 1, "2026-10-14T08:00:00Z"); // inside
        Add(app, 1, "2026-10-19T03:59:59Z"); // last second, included
        Add(app, 1, "2026-10-19T04:00:00Z"); // end, excluded
        Add(app, 1, "2026-10-13T08:00:00Z", "cancelled"); // cancelled, excluded
        var counts = await Counts(client);
        Assert.That(counts[1], Is.EqualTo(3));
    }

    [Test]
    public async Task Counts_confirmed_bookings_with_lisbon_boundaries_shifted_by_one_hour()
    {
        using var app = Start(Wednesday, out var client);
        Add(app, 7, "2026-10-12T04:59:59Z"); // before the Lisbon start
        Add(app, 7, "2026-10-12T05:00:00Z"); // Lisbon start, included
        Add(app, 7, "2026-10-19T04:59:59Z"); // included
        Add(app, 7, "2026-10-19T05:00:00Z"); // Lisbon end, excluded
        // 04:00Z is Warsaw's start but still the previous week in Lisbon.
        Add(app, 8, "2026-10-12T04:00:00Z");
        var counts = await Counts(client);
        Assert.That(counts[7], Is.EqualTo(2));
        Assert.That(counts[8], Is.EqualTo(0));
    }

    [Test]
    public async Task Same_instant_belongs_to_different_weeks_in_warsaw_and_lisbon()
    {
        // Mon 2026-10-12 04:30Z: Warsaw week started at 04:00Z, Lisbon week starts only at 05:00Z.
        using var app = Start(DateTimeOffset.Parse("2026-10-12T04:30:00Z"), out var client);
        Add(app, 1, "2026-10-12T05:00:00Z"); // WAW: current week (started 04:00Z)
        Add(app, 7, "2026-10-12T05:00:00Z"); // LIS: next week (current one ends 05:00Z)
        Add(app, 1, "2026-10-12T03:00:00Z"); // WAW: previous week
        Add(app, 7, "2026-10-12T04:10:00Z"); // LIS: still the current week
        var counts = await Counts(client);
        Assert.That(counts[1], Is.EqualTo(1));
        Assert.That(counts[7], Is.EqualTo(1));
    }

    [Test]
    public async Task Before_monday_six_local_time_the_current_week_started_the_previous_monday()
    {
        // Mon 2026-10-19 03:30Z = 05:30 in Warsaw: the week of 2026-10-12 is still current.
        using var app = Start(DateTimeOffset.Parse("2026-10-19T03:30:00Z"), out var client);
        Add(app, 1, "2026-10-12T04:00:00Z");
        Add(app, 1, "2026-10-19T04:00:00Z"); // starts next week
        var counts = await Counts(client);
        Assert.That(counts[1], Is.EqualTo(1));
    }

    [Test]
    public async Task Week_end_is_seven_local_days_after_start_across_dst_change()
    {
        // Week of Mon 2026-10-19 06:00 CEST (04:00Z) ends Mon 2026-10-26 06:00 CET (05:00Z): 169 hours.
        using var app = Start(DateTimeOffset.Parse("2026-10-21T10:00:00Z"), out var client);
        Add(app, 1, "2026-10-19T04:00:00Z"); // start, included
        Add(app, 1, "2026-10-26T04:30:00Z"); // 168 h after start, still this week
        Add(app, 1, "2026-10-26T05:00:00Z"); // end, excluded
        var counts = await Counts(client);
        Assert.That(counts[1], Is.EqualTo(2));
    }

    [Test]
    public async Task Overlapping_booking_that_started_before_the_week_is_not_counted()
    {
        using var app = Start(Wednesday, out var client);
        using (var c = app.Services.GetRequiredService<Db>().Open())
            c.Execute(
                "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                    + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc) "
                    + "VALUES(1,1,1,'t',1,@s,@e,'confirmed',0,0,@s)",
                new { s = new DateTime(2026, 10, 12, 3, 0, 0, DateTimeKind.Utc), e = new DateTime(2026, 10, 12, 5, 0, 0, DateTimeKind.Utc) }
            );
        var counts = await Counts(client);
        Assert.That(counts[1], Is.EqualTo(0));
    }

    [Test]
    public async Task Active_rooms_without_bookings_are_listed_with_zero_and_inactive_rooms_are_not()
    {
        using var app = Start(Wednesday, out var client);
        Add(app, 2, "2026-10-14T08:00:00Z");
        var counts = await Counts(client);
        Assert.That(counts.Keys, Is.EquivalentTo(new[] { 1, 2, 3, 4, 5, 7, 8, 9 }));
        Assert.That(counts[2], Is.EqualTo(1));
        Assert.That(counts.Where(kv => kv.Key != 2).Select(kv => kv.Value), Is.All.EqualTo(0));
    }

    [Test]
    public async Task Office_and_equipment_filters_still_work_and_return_counts()
    {
        using var app = Start(Wednesday, out var client);
        Add(app, 1, "2026-10-14T08:00:00Z");
        Add(app, 7, "2026-10-14T08:00:00Z");
        Add(app, 7, "2026-10-15T08:00:00Z");

        var lisbon = await Counts(client, "?officeId=2");
        Assert.That(lisbon, Is.EquivalentTo(new Dictionary<int, int> { [7] = 2, [8] = 0, [9] = 0 }));

        var projector = await Counts(client, "?equipment=PROJEKTOR");
        Assert.That(projector, Is.EquivalentTo(new Dictionary<int, int> { [1] = 1, [7] = 2 }));

        var both = await Counts(client, "?officeId=1&equipment=Projektor");
        Assert.That(both, Is.EquivalentTo(new Dictionary<int, int> { [1] = 1 }));
    }

    [Test]
    public async Task Admin_and_availability_responses_do_not_get_the_new_field()
    {
        using var app = Start(Wednesday, out var client);
        var availability = await client.GetStringAsync("/rooms/1/availability?date=2026-10-14");
        Assert.That(availability, Does.Not.Contain("weekly_booking_count"));
    }

    private static void AddRaw(ApiFactory app, int room, string rawStart)
    {
        using var c = app.Services.GetRequiredService<Db>().Open();
        c.Execute(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc) "
                + "VALUES(@room,1,1,'t',1,@raw,@raw,'confirmed',0,0,@raw)",
            new { room, raw = rawStart }
        );
    }

    // Stored text formats vary (space or 'T' separator, 'Z' or offset); classification must not
    // depend on lexicographic comparison. Warsaw week: 2026-10-12T04:00Z .. 2026-10-19T04:00Z.
    [TestCase("2026-10-12T03:00:00Z", 0)]
    [TestCase("2026-10-12T00:00:00Z", 0)]
    [TestCase("2026-10-19T03:30:00Z", 1)]
    [TestCase("2026-10-19T00:00:00Z", 1)]
    [TestCase("2026-10-12T05:00:00Z", 1)]
    [TestCase("2026-10-12 05:00:00", 1)]
    [TestCase("2026-10-12T04:00:00+00:00", 1)]
    [TestCase("2026-10-19T04:00:00Z", 0)]
    [TestCase("2026-10-19 03:59:59", 1)]
    [TestCase("2026-10-12 03:59:59.999", 0)]
    [TestCase("2026-10-19 03:59:59.999", 1)]
    [TestCase("2026-10-12T06:00:00+02:00", 1)]
    [TestCase("2026-10-19T06:00:00+02:00", 0)]
    public async Task Raw_stored_timestamp_formats_are_classified_by_instant(string raw, int expected)
    {
        using var app = Start(Wednesday, out var client);
        AddRaw(app, 1, raw);
        var counts = await Counts(client);
        Assert.That(counts[1], Is.EqualTo(expected), raw);
    }
}
