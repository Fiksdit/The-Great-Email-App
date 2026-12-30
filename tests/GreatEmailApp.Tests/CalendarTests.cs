// FILE: tests/GreatEmailApp.Tests/CalendarTests.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// Google Calendar panel (P2-18): what's listed where, and exactly what is sent to Google.

using System.Net;
using System.Text.Json.Nodes;
using GreatEmailApp.Core.Calendar;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class CalendarTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 14, 10, 0); // a Wednesday

    private static CalendarItem Item(string id, DateTime start, bool reminder = true, bool done = false, bool allDay = false, double hours = 0.25, bool canEdit = true) =>
        new(id, id, CalendarAgenda.Local(start), CalendarAgenda.Local(allDay ? start.AddDays(1) : start.AddHours(hours)), allDay, done, reminder, canEdit, null);

    private static string Show(IEnumerable<CalendarItem> items) => string.Join(" / ",
        CalendarAgenda.Build(items, Now).Select(d => d.Heading + ": " + string.Join(",", d.Items.Select(i => i.Id))));

    [Fact]
    public void Agenda_GroupsByDay_AndTodayIsAlwaysThere()
    {
        Assert.Equal("Today: ", Show(Array.Empty<CalendarItem>()));
        Assert.Equal("Today: allday,early,late / Tomorrow: t / Friday, January 1: f / Wednesday, January 6: last", Show(new[]
        {
            Item("late", Now.Date.AddHours(17)), Item("early", Now.Date.AddHours(9)), Item("allday", Now.Date, allDay: true),
            Item("t", Now.Date.AddDays(1).AddHours(10)), Item("f", Now.Date.AddDays(2)),
            Item("last", Now.Date.AddDays(7).AddHours(23)), Item("tooFar", Now.Date.AddDays(8)),
        }));
    }

    [Fact]
    public void Agenda_OnlyUnfinishedRemindersFromEarlierDaysComeBack()
    {
        Assert.Equal("Not finished: older,open / Today: overnight", Show(new[]
        {
            Item("open", Now.Date.AddDays(-1).AddHours(10)), Item("older", Now.Date.AddDays(-9)),
            Item("done", Now.Date.AddDays(-1).AddHours(11), done: true), Item("meeting", Now.Date.AddDays(-1).AddHours(12), reminder: false),
            Item("yesterdayAllDay", Now.Date.AddDays(-1), reminder: false, allDay: true),
            Item("overnight", Now.Date.AddHours(-2), reminder: false, hours: 20),
        }));
    }

    [Fact]
    public void Moving_KeepsTheTime_UnlessItHasPassed()
    {
        var i = Item("x", Now.Date.AddDays(-2).AddHours(10).AddMinutes(45));
        Assert.Equal(new DateTime(2026, 12, 31, 10, 45, 0), CalendarAgenda.MovedTo(i, Now.Date.AddDays(1), Now).DateTime);
        Assert.Equal(new DateTime(2026, 12, 30, 14, 30, 0), CalendarAgenda.MovedTo(i, Now.Date, Now).DateTime);
        Assert.Equal(new DateTime(2026, 12, 30), CalendarAgenda.MovedTo(Item("d", Now.Date.AddDays(-1), allDay: true), Now.Date, Now).DateTime);
    }

    [Theory]
    [InlineData("10:30 AM", 10, 30)]
    [InlineData("3pm", 15, 0)]
    [InlineData("12 a.m.", 0, 0)]
    [InlineData("12:15 p.m.", 12, 15)]
    [InlineData("1430", 14, 30)]
    [InlineData("9", 9, 0)]
    [InlineData("2:30", 14, 30)]
    [InlineData("06:00", 6, 0)]
    public void ParseTime_ReadsWhatPeopleType(string text, int h, int m) =>
        Assert.Equal(new TimeSpan(h, m, 0), CalendarAgenda.ParseTime(text));

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("25:00")]
    [InlineData("10:75")]
    [InlineData("13 pm")]
    public void ParseTime_RejectsTheRest(string text) => Assert.Null(CalendarAgenda.ParseTime(text));

    // ----- Google ----- //

    private sealed class SignIn : ICalendarSignIn
    {
        public bool HasSignIn { get; set; } = true;
        public Task<Result<string>> GetTokenAsync(CancellationToken ct) => Task.FromResult<Result<string>>(Result.Ok("tok"));
        public Task<Result<string>> SignInAsync(string? h, CancellationToken ct) => throw new NotSupportedException();
        public void Forget() => HasSignIn = false;
    }

    private sealed class Google : HttpMessageHandler
    {
        public readonly List<(string Method, string Url, JsonNode? Body)> Calls = new();
        public Func<int, (HttpStatusCode, string)> Answer = _ => (HttpStatusCode.OK, "{}");
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Assert.Equal("Bearer tok", r.Headers.Authorization!.ToString());
            Calls.Add((r.Method.Method, r.RequestUri!.AbsoluteUri, r.Content is null ? null : JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))));
            var (code, body) = Answer(Calls.Count);
            return new HttpResponseMessage(code) { Content = new StringContent(body) };
        }
    }

    private static (GoogleCalendarService Svc, Google G, SignIn S) Rig()
    {
        var g = new Google(); var s = new SignIn();
        return (new GoogleCalendarService(s, new HttpClient(g)), g, s);
    }

    private static CalendarItem? Read(string more, string when = "\"start\":{\"dateTime\":\"2026-12-31T10:30:00-06:00\"},\"end\":{\"dateTime\":\"2026-12-31T10:45:00-06:00\"}") =>
        GoogleCalendarService.Read(JsonNode.Parse($"{{\"id\":\"e\",\"summary\":\"Call\",{when},{more}}}")!);

    [Fact]
    public void Read_KnowsRemindersMeetingsAndDone()
    {
        const string me = "\"organizer\":{\"self\":true}";
        var plain = Read(me)!;
        Assert.True(plain is { IsReminder: false, CanEdit: true, Done: false, AllDay: false, Title: "Call" });
        Assert.True(Read(me + ",\"transparency\":\"transparent\"")!.IsReminder);
        Assert.True(Read(me + ",\"extendedProperties\":{\"private\":{\"tgea\":\"1\",\"tgeaDone\":\"1\"}}") is { IsReminder: true, Done: true });
        Assert.True(Read(me + ",\"transparency\":\"transparent\",\"attendees\":[{\"email\":\"a@b.c\"}]") is { IsReminder: false, CanEdit: false });
        Assert.False(Read("\"organizer\":{\"email\":\"boss@b.c\"}")!.CanEdit);
        Assert.False(Read(me + ",\"eventType\":\"birthday\"")!.CanEdit);
        Assert.Null(Read("\"status\":\"cancelled\""));
        var allDay = Read(me + ",\"transparency\":\"transparent\"", "\"start\":{\"date\":\"2026-12-31\"},\"end\":{\"date\":\"2027-01-01\"}")!;
        Assert.True(allDay is { AllDay: true, IsReminder: false });
        Assert.Equal(new DateTime(2026, 12, 31), allDay.Start.DateTime);
    }

    [Fact]
    public async Task List_ReadsEveryPage()
    {
        var (svc, g, _) = Rig();
        const string e = "{\"id\":\"ID\",\"summary\":\"✓ Call\",\"start\":{\"date\":\"2026-12-31\"},\"end\":{\"date\":\"2027-01-01\"}}";
        g.Answer = n => (HttpStatusCode.OK, n == 1
            ? "{\"summary\":\"me@x.com\",\"nextPageToken\":\"p2\",\"items\":[" + e.Replace("ID", "1") + "]}"
            : "{\"summary\":\"me@x.com\",\"items\":[" + e.Replace("ID", "2") + "]}");
        var page = Assert.IsType<Result<CalendarPage>.Ok>(await svc.ListAsync(DateTimeOffset.Now, DateTimeOffset.Now.AddDays(1))).Value;
        Assert.Equal("me@x.com", page.Name);
        Assert.Equal("1,2", string.Join(",", page.Items.Select(i => i.Id)));
        Assert.True(page.Items[0] is { Done: true, Title: "Call" });
        Assert.Contains("pageToken=p2", g.Calls[1].Url);
        Assert.DoesNotContain("+", g.Calls[0].Url); // the offset's plus sign must be escaped
    }

    [Fact]
    public async Task Add_IsAFreeReminderThatPopsUpWhenItStarts()
    {
        var (svc, g, _) = Rig();
        await svc.AddAsync(" Call Dana ", new DateTimeOffset(2026, 12, 31, 10, 30, 0, TimeSpan.FromHours(-6)), false, "from <Pat>");
        var (method, _, b) = Assert.Single(g.Calls);
        Assert.Equal("POST", method);
        Assert.Equal("Call Dana", (string?)b!["summary"]);
        Assert.Equal("from &lt;Pat&gt;", (string?)b["description"]);
        Assert.Equal("2026-12-31T10:30:00-06:00", (string?)b["start"]!["dateTime"]);
        Assert.Equal("2026-12-31T10:45:00-06:00", (string?)b["end"]!["dateTime"]);
        Assert.Equal("transparent", (string?)b["transparency"]);
        Assert.Equal(0, (int)b["reminders"]!["overrides"]![0]!["minutes"]!);
        await svc.AddAsync("Pay rent", new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(-6)), true, null);
        Assert.Equal("2027-01-01", (string?)g.Calls[1].Body!["start"]!["date"]);
        Assert.Equal("2027-01-02", (string?)g.Calls[1].Body!["end"]!["date"]);
    }

    [Fact]
    public async Task MoveAndDone_ChangeOnlyThat_AndNeverDelete()
    {
        var (svc, g, _) = Rig();
        var i = Item("e1", Now, hours: 1);
        var to = CalendarAgenda.Local(Now.Date.AddDays(1).AddHours(9));
        await svc.MoveAsync(i, to);
        await svc.SetDoneAsync(i, true);
        await svc.SetDoneAsync(i with { Done = true }, false);
        Assert.All(g.Calls, c => { Assert.Equal("PATCH", c.Method); Assert.EndsWith("/events/e1", c.Url); });
        Assert.Equal("end,start", string.Join(",", g.Calls[0].Body!.AsObject().Select(p => p.Key).Order()));
        Assert.Equal(to.AddHours(1), DateTimeOffset.Parse((string)g.Calls[0].Body!["end"]!["dateTime"]!));
        Assert.Equal("✓ e1", (string?)g.Calls[1].Body!["summary"]);
        Assert.Equal("e1", (string?)g.Calls[2].Body!["summary"]);
        Assert.Equal("0", (string?)g.Calls[2].Body!["extendedProperties"]!["private"]!["tgeaDone"]);
    }

    [Fact]
    public async Task MeetingsWithOthers_AreNeverChanged()
    {
        var (svc, g, _) = Rig();
        var m = Item("m", Now, canEdit: false);
        Assert.False((await svc.MoveAsync(m, DateTimeOffset.Now)).IsOk);
        Assert.False((await svc.SetDoneAsync(m, true)).IsOk);
        Assert.Empty(g.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{}", false)]
    [InlineData(HttpStatusCode.Forbidden, "{\"error\":{\"errors\":[{\"reason\":\"insufficientPermissions\"}]}}", false)]
    [InlineData(HttpStatusCode.Forbidden, "{\"error\":{\"message\":\"Rate Limit Exceeded\"}}", true)]
    [InlineData(HttpStatusCode.InternalServerError, "<html>", true)]
    public async Task LostAccess_AsksToConnectAgain_OtherTroubleDoesNot(HttpStatusCode code, string body, bool stillConnected)
    {
        var (svc, g, _) = Rig();
        g.Answer = _ => (code, body);
        Assert.False((await svc.ListAsync(DateTimeOffset.Now, DateTimeOffset.Now)).IsOk);
        Assert.Equal(stillConnected, svc.IsConnected);
    }

    // ----- Pop-ups ----- //

    private sealed class FakeCalendar : ICalendarService
    {
        public List<CalendarItem> Items = new();
        public bool IsConnected { get; set; } = true;
        public bool Fails, Revoked;
        public int Loads;
        public event EventHandler? Changed;
        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
        public Task<Result<string>> ConnectAsync(string? h, CancellationToken ct = default) => throw new NotSupportedException();
        public void Disconnect() { IsConnected = false; RaiseChanged(); }
        public Task<Result<CalendarPage>> ListAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken ct = default)
        {
            Loads++;
            if (Revoked) IsConnected = false;
            return Task.FromResult<Result<CalendarPage>>(Fails || Revoked ? Result.Fail<CalendarPage>("no") : Result.Ok(new CalendarPage("me", Items.ToList())));
        }
        public Task<Result<bool>> AddAsync(string a, DateTimeOffset b, bool c, string? d, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Result<bool>> MoveAsync(CalendarItem a, DateTimeOffset b, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Result<bool>> SetDoneAsync(CalendarItem a, bool b, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static readonly DateTimeOffset At = CalendarAgenda.Local(Now);
    private static string TempState() => Path.Combine(Path.GetTempPath(), "tgea-" + Guid.NewGuid().ToString("N") + ".json");
    private static async Task<string> Due(CalendarAlerts a, DateTimeOffset now) => string.Join(",", (await a.CheckAsync(now)).Due.Select(i => i.Id));

    [Fact]
    public async Task PopUp_ComesOnceWhenDue_EvenAfterARestart_AndAgainIfMovedOrSnoozed()
    {
        var file = TempState();
        try
        {
            var cal = new FakeCalendar { Items = { Item("r", Now.AddMinutes(1)) } };
            var a = new CalendarAlerts(cal, file);
            Assert.Equal("", await Due(a, At));
            Assert.Equal("r", await Due(a, At.AddMinutes(1)));
            Assert.Equal("", await Due(a, At.AddMinutes(1.2)));
            Assert.Equal("", await Due(new CalendarAlerts(cal, file), At.AddMinutes(5)));

            a.Snooze(cal.Items[0], At.AddMinutes(11));
            Assert.Equal("", await Due(a, At.AddMinutes(10)));
            Assert.Equal("r", await Due(new CalendarAlerts(cal, file), At.AddMinutes(11))); // a snooze survives a restart

            cal.Items[0] = Item("r", Now.AddMinutes(30));
            Assert.Equal("", await Due(a, At.AddMinutes(29)));
            Assert.Equal("r", await Due(a, At.AddMinutes(30)));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task PopUp_OnlyForUnfinishedTimedRemindersOfTheLastDay()
    {
        var file = TempState();
        try
        {
            var cal = new FakeCalendar { Items =
            {
                Item("late", Now.AddHours(-20)), Item("tooOld", Now.AddHours(-25)), Item("done", Now.AddHours(-1), done: true),
                Item("meeting", Now.AddMinutes(-1), reminder: false), Item("allday", Now.Date, allDay: true), Item("soon", Now.AddMinutes(1)),
            } };
            Assert.Equal("late", await Due(new CalendarAlerts(cal, file), At));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task PopUp_ChecksGoogleFirst_ButAnOutageDoesNotLoseIt()
    {
        var file = TempState();
        try
        {
            var cal = new FakeCalendar { Items = { Item("a", Now.AddSeconds(20)), Item("b", Now.AddSeconds(60)) } };
            var a = new CalendarAlerts(cal, file);
            await a.CheckAsync(At);
            await a.CheckAsync(At.AddSeconds(10));
            Assert.Equal(1, cal.Loads); // not every tick
            var shown = cal.Items[0];
            cal.Items[0] = shown with { Done = true }; // ticked off on the phone
            Assert.Equal("", await Due(a, At.AddSeconds(20)));
            Assert.True(a.IsSettled(shown));
            cal.Fails = true;
            Assert.Equal("b", await Due(a, At.AddSeconds(60)));

            cal.Fails = false;
            cal.Items.Add(Item("new", Now.AddSeconds(70)));
            cal.RaiseChanged(); // added in the app a moment ago
            Assert.Equal("new", await Due(a, At.AddSeconds(70)));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task PopUp_SaysOnceWhenGoogleDropsTheSignIn_NotWhenTheUserDisconnects()
    {
        var cal = new FakeCalendar();
        var a = new CalendarAlerts(cal, TempState());
        Assert.False((await a.CheckAsync(At)).LostConnection);
        cal.Revoked = true;
        Assert.True((await a.CheckAsync(At.AddMinutes(3))).LostConnection);
        Assert.False((await a.CheckAsync(At.AddMinutes(6))).LostConnection);

        var cal2 = new FakeCalendar();
        var b = new CalendarAlerts(cal2, TempState());
        await b.CheckAsync(At);
        cal2.Disconnect();
        Assert.False((await b.CheckAsync(At.AddMinutes(1))).LostConnection);
    }
}
