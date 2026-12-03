// FILE: src/GreatEmailApp.Core/Spam/SpamStats.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// What the spam filter has caught on this PC, by layer, plus the user's own
// corrections (Not spam = a false alarm, Mark as spam = a miss) and the most
// recent catches. Shown in Settings → Spam (roadmap P1-16 phase 5). Kept in
// spam-stats.json, local-only like the learning model — never synced (each PC
// filters the mail it polls).

using System.Text.Json;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Spam;

/// <summary>Which part of the filter caught a message.</summary>
public static class SpamLayer
{
    public const string BlockedList = "Blocked list";
    public const string Brand = "Brand impersonation";
    public const string Keywords = "Keywords and checks";
    public const string Learning = "Learning filter";
    public const string SelfSpoof = "Fake \"from yourself\"";

    /// <summary>Display order for the Settings summary.</summary>
    public static readonly string[] All = { Learning, Brand, Keywords, BlockedList, SelfSpoof };
}

public sealed record SpamCatch(DateTimeOffset At, string Account, string Sender, string SenderEmail,
    string Subject, string Layer);

public sealed class SpamStats
{
    public const int RecentLimit = 20;

    public DateTimeOffset Since { get; set; } = DateTimeOffset.UtcNow;
    public Dictionary<string, int> Caught { get; set; } = new();
    /// <summary>"Not spam" on a message: the filter (or a server filter) got it wrong.</summary>
    public int MarkedNotSpam { get; set; }
    /// <summary>"Mark as spam" by hand: spam that got through.</summary>
    public int MarkedSpam { get; set; }
    /// <summary>Newest first, at most <see cref="RecentLimit"/>.</summary>
    public List<SpamCatch> Recent { get; set; } = new();

    public int TotalCaught => Caught.Values.Sum();
    public int CaughtBy(string layer) => Caught.TryGetValue(layer, out var n) ? n : 0;

    public SpamStats Clone() => new()
    {
        Since = Since, Caught = new Dictionary<string, int>(Caught), MarkedNotSpam = MarkedNotSpam,
        MarkedSpam = MarkedSpam, Recent = Recent.ToList(),
    };
}

/// <summary>Thread-safe store for <see cref="SpamStats"/>; saves after every change.</summary>
public sealed class SpamStatsStore
{
    private readonly string? _path;
    private readonly object _lock = new();
    private SpamStats _stats;

    /// <param name="path">JSON file, or null to keep the stats in memory only (tests).</param>
    public SpamStatsStore(string? path)
    {
        _path = path;
        _stats = Load(path);
    }

    /// <summary>Raised (any thread) after the stats change.</summary>
    public event EventHandler? Changed;

    public SpamStats Snapshot() { lock (_lock) return _stats.Clone(); }

    public void RecordCatch(Account account, Message m, string layer)
    {
        lock (_lock)
        {
            _stats.Caught[layer] = _stats.CaughtBy(layer) + 1;
            _stats.Recent.Insert(0, new SpamCatch(DateTimeOffset.UtcNow, account.EmailAddress,
                m.Sender ?? "", m.SenderEmail ?? "", m.Subject ?? "", layer));
            if (_stats.Recent.Count > SpamStats.RecentLimit)
                _stats.Recent.RemoveRange(SpamStats.RecentLimit, _stats.Recent.Count - SpamStats.RecentLimit);
        }
        SaveAndNotify();
    }

    public void RecordCorrection(bool isSpam)
    {
        lock (_lock)
        {
            if (isSpam) _stats.MarkedSpam++;
            else _stats.MarkedNotSpam++;
        }
        SaveAndNotify();
    }

    public void Reset()
    {
        lock (_lock) _stats = new SpamStats();
        SaveAndNotify();
    }

    private void SaveAndNotify()
    {
        if (_path is not null)
        {
            try
            {
                string json;
                lock (_lock) json = JsonSerializer.Serialize(_stats);
                Storage.AppPaths.EnsureRoot();
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _path, overwrite: true);
            }
            catch (Exception ex) { Console.Error.WriteLine($"[SpamStats.Save] {ex.Message}"); }
        }
        try { Changed?.Invoke(this, EventArgs.Empty); } catch { /* UI handler only */ }
    }

    private static SpamStats Load(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path))
                return JsonSerializer.Deserialize<SpamStats>(File.ReadAllText(path)) ?? new SpamStats();
        }
        catch (Exception ex) { Console.Error.WriteLine($"[SpamStats.Load] {ex.Message}"); }
        return new SpamStats();
    }
}
