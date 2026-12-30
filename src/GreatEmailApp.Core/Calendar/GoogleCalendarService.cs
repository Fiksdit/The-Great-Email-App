// FILE: src/GreatEmailApp.Core/Calendar/GoogleCalendarService.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Google Calendar over its REST API (roadmap P2-18). No Google.Apis package
// (rulebook: no new NuGet). Works on the signed-in person's main calendar only.
//
// The sign-in is separate from any Gmail account in the app: its own permission
// (calendar.events) and its own token file, so connecting or disconnecting the
// calendar can't affect mail, and people without Gmail in the app can use it.

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Calendar;

/// <summary>The calendar's own Google sign-in on this PC.</summary>
public interface ICalendarSignIn
{
    bool HasSignIn { get; }
    Task<Result<string>> GetTokenAsync(CancellationToken ct);
    Task<Result<string>> SignInAsync(string? loginHint, CancellationToken ct);
    void Forget();
}

public sealed class GoogleCalendarSignIn : ICalendarSignIn
{
    // Not a mail account: a fixed name for the token file (mail-tokens\googlecalendar.dat).
    private static readonly Account Slot = new()
    {
        Id = "googlecalendar", DisplayName = "Google Calendar", EmailAddress = "Google Calendar",
        AuthMethod = MailAuthMethod.GoogleCalendar,
    };
    private readonly MailOAuthService _oauth;
    public GoogleCalendarSignIn(MailOAuthService oauth) => _oauth = oauth;

    public bool HasSignIn => _oauth.HasSignIn(Slot.Id);
    public Task<Result<string>> GetTokenAsync(CancellationToken ct) => _oauth.GetAccessTokenAsync(Slot, ct);
    public void Forget() => _oauth.Forget(Slot.Id);

    public async Task<Result<string>> SignInAsync(string? loginHint, CancellationToken ct)
    {
        var r = await _oauth.SignInAsync(MailAuthMethod.GoogleCalendar, loginHint, ct).ConfigureAwait(false);
        if (r is not Result<MailSignInResult>.Ok ok) return Result.Fail<string>(r.AsError ?? "Sign-in failed.");
        _oauth.SaveSignIn(Slot.Id, ok.Value);
        return Result.Ok(ok.Value.EmailAddress);
    }
}

public sealed class GoogleCalendarService : ICalendarService
{
    private const string Events = "https://www.googleapis.com/calendar/v3/calendars/primary/events";
    private const string Tick = "✓ ";
    private const string ReconnectText = "Google Calendar needs you to connect again.";

    private readonly ICalendarSignIn _signIn;
    private readonly HttpClient _http;

    public GoogleCalendarService(ICalendarSignIn signIn, HttpClient? http = null)
    {
        _signIn = signIn;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    public bool IsConnected => _signIn.HasSignIn;
    public event EventHandler? Changed;

    public async Task<Result<string>> ConnectAsync(string? loginHint, CancellationToken ct = default)
    {
        var r = await _signIn.SignInAsync(loginHint, ct).ConfigureAwait(false);
        if (r.IsOk) Changed?.Invoke(this, EventArgs.Empty);
        return r;
    }

    public void Disconnect()
    {
        _signIn.Forget();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<Result<CalendarPage>> ListAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var items = new List<CalendarItem>();
        string name = "", page = "";
        // §14 limit: 250 a page, 4 pages.
        for (int n = 0; n < 4; n++)
        {
            var url = $"{Events}?singleEvents=true&orderBy=startTime&maxResults=250&timeMin={Esc(Stamp(from))}&timeMax={Esc(Stamp(to))}"
                + (page.Length > 0 ? $"&pageToken={Esc(page)}" : "");
            var r = await SendAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
            if (r is not Result<JsonNode>.Ok ok) return Result.Fail<CalendarPage>(r.AsError!);
            name = Text(ok.Value["summary"]) ?? name;
            foreach (var e in ok.Value["items"]?.AsArray() ?? new JsonArray())
                if (e is not null && Read(e) is { } item) items.Add(item);
            page = Text(ok.Value["nextPageToken"]) ?? "";
            if (page.Length == 0) break;
        }
        return Result.Ok(new CalendarPage(name, items));
    }

    public Task<Result<bool>> AddAsync(string title, DateTimeOffset start, bool allDay, string? notes, CancellationToken ct = default)
    {
        var body = Times(start, allDay ? start.AddDays(1) : start.AddMinutes(15), allDay);
        body["summary"] = title.Trim();
        if (!string.IsNullOrWhiteSpace(notes)) body["description"] = WebUtility.HtmlEncode(notes.Trim()); // Google reads it as HTML
        body["transparency"] = "transparent";
        body["extendedProperties"] = Private(("tgea", "1"));
        // An all-day item has no start time to pop up at: use the calendar's own setting.
        body["reminders"] = allDay
            ? new JsonObject { ["useDefault"] = true }
            : new JsonObject
            {
                ["useDefault"] = false,
                ["overrides"] = new JsonArray(new JsonObject { ["method"] = "popup", ["minutes"] = 0 }),
            };
        return DoAsync(HttpMethod.Post, Events, body, ct);
    }

    public Task<Result<bool>> MoveAsync(CalendarItem item, DateTimeOffset newStart, CancellationToken ct = default)
    {
        if (!item.CanEdit) return ReadOnly();
        // Whole days for all-day items: a clock change in between must not shift the end date.
        var end = item.AllDay
            ? newStart.AddDays(Math.Max(1, (item.End.LocalDateTime.Date - item.Start.LocalDateTime.Date).Days))
            : newStart + (item.End - item.Start);
        return DoAsync(HttpMethod.Patch, $"{Events}/{Esc(item.Id)}", Times(newStart, end, item.AllDay), ct);
    }

    public Task<Result<bool>> SetDoneAsync(CalendarItem item, bool done, CancellationToken ct = default)
    {
        if (!item.CanEdit) return ReadOnly();
        return DoAsync(HttpMethod.Patch, $"{Events}/{Esc(item.Id)}", new JsonObject
        {
            ["summary"] = done ? Tick + item.Title : item.Title,
            // "tgea" too, so ticking something off and back keeps it a reminder.
            ["extendedProperties"] = item.IsReminder
                ? Private(("tgeaDone", done ? "1" : "0"), ("tgea", "1"))
                : Private(("tgeaDone", done ? "1" : "0")),
        }, ct);
    }

    private static Task<Result<bool>> ReadOnly() =>
        Task.FromResult<Result<bool>>(Result.Fail<bool>("This one involves other people. Change it in Google Calendar."));

    // ----- Reading ----- //

    internal static CalendarItem? Read(JsonNode e)
    {
        if (Text(e["status"]) == "cancelled" || Text(e["eventType"]) == "workingLocation") return null;
        if (Text(e["id"]) is not { } id || When(e["start"]) is not { } start || When(e["end"]) is not { } end) return null;

        var title = Text(e["summary"]) ?? "(No title)";
        bool ticked = title.StartsWith(Tick, StringComparison.Ordinal);
        if (ticked) title = title[Tick.Length..];
        var mark = e["extendedProperties"]?["private"];
        bool allDay = e["start"]!["date"] is not null;
        bool guests = e["attendees"] is JsonArray { Count: > 0 };
        bool mine = e["organizer"]?["self"]?.GetValue<bool>() == true;
        bool plain = Text(e["eventType"]) is null or "default";
        // Reminders added elsewhere (Claude, a phone) count when they don't block time.
        // Not all-day ones: Google marks every all-day entry as free, holidays included.
        bool reminder = Text(mark?["tgea"]) == "1"
            || (!allDay && !guests && mine && plain && Text(e["transparency"]) == "transparent");
        return new CalendarItem(id, title, start, end, allDay,
            Done: ticked || Text(mark?["tgeaDone"]) == "1",
            IsReminder: reminder, CanEdit: mine && !guests && plain && e["locked"]?.GetValue<bool>() != true,
            WebLink: Text(e["htmlLink"]));
    }

    private static DateTimeOffset? When(JsonNode? n)
    {
        if (Text(n?["date"]) is { } d)
            return DateTime.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? CalendarAgenda.Local(day) : null;
        return DateTimeOffset.TryParse(Text(n?["dateTime"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    }

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // ----- Writing ----- //

    // The unused field is sent as null: a patch would otherwise keep the old one.
    private static JsonObject Times(DateTimeOffset start, DateTimeOffset end, bool allDay)
    {
        JsonObject One(DateTimeOffset t) => allDay
            ? new JsonObject { ["date"] = t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["dateTime"] = null }
            : new JsonObject { ["dateTime"] = Stamp(t), ["date"] = null };
        return new JsonObject { ["start"] = One(start), ["end"] = One(end) };
    }

    private static JsonObject Private(params (string Key, string Value)[] pairs)
    {
        var p = new JsonObject();
        foreach (var (k, v) in pairs) p[k] = v;
        return new JsonObject { ["private"] = p };
    }

    private static string Stamp(DateTimeOffset t) => t.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
    private static string Esc(string s) => Uri.EscapeDataString(s);

    private async Task<Result<bool>> DoAsync(HttpMethod method, string url, JsonObject body, CancellationToken ct)
    {
        var r = await SendAsync(method, url, body, ct).ConfigureAwait(false);
        if (!r.IsOk) return Result.Fail<bool>(r.AsError!);
        Changed?.Invoke(this, EventArgs.Empty);
        return Result.Ok(true);
    }

    private async Task<Result<JsonNode>> SendAsync(HttpMethod method, string url, JsonObject? body, CancellationToken ct)
    {
        try
        {
            if (!_signIn.HasSignIn) return Result.Fail<JsonNode>(ReconnectText);
            var token = await _signIn.GetTokenAsync(ct).ConfigureAwait(false);
            if (token is not Result<string>.Ok t)
                // Google dropped the sign-in, or it couldn't be reached just now.
                return Result.Fail<JsonNode>(_signIn.HasSignIn ? token.AsError! : ReconnectText);

            using var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t.Value);
            if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
                return JsonNode.Parse(text) is { } ok ? Result.Ok(ok) : Result.Fail<JsonNode>("Google Calendar sent an empty answer.");

            // Access taken away, or the calendar box wasn't ticked at sign-in.
            if (resp.StatusCode == HttpStatusCode.Unauthorized
                || (resp.StatusCode == HttpStatusCode.Forbidden && (text.Contains("insufficientPermissions") || text.Contains("SCOPE_INSUFFICIENT"))))
            {
                _signIn.Forget();
                return Result.Fail<JsonNode>(resp.StatusCode == HttpStatusCode.Forbidden
                    ? "The app wasn't given access to your calendar. Connect again and allow it." : ReconnectText);
            }
            if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                return Result.Fail<JsonNode>("That item isn't on your Google Calendar anymore.");
            return Result.Fail<JsonNode>($"Google Calendar said no ({(int)resp.StatusCode}): {Reason(text)}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Result.Fail<JsonNode>("Cancelled."); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            return Result.Fail<JsonNode>("Couldn't reach Google Calendar.", ex);
        }
    }

    private static string Reason(string body)
    {
        try
        {
            var m = Text(JsonNode.Parse(body)?["error"]?["message"]) ?? "no reason given";
            return m.Length > 200 ? m[..200] + "…" : m;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return "no reason given"; }
    }
}
