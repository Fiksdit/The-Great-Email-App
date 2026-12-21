// FILE: src/GreatEmailApp.Core/Rules/FilingLearner.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// "Learn as you go" (P2-1h). Counts the emails the user moves into a folder
// per sender; after OfferAfter from the same sender into the same folder,
// with no rule handling that sender yet, offers "Always file mail from X
// here?". The answer is the user's: Yes adds the sender to the folder's rule,
// Not now starts the count again, Never stops asking for that pair.
// Local only (filing-learn.json): a habit on one PC, the rule itself syncs.

using System.Text.Json;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Storage;

namespace GreatEmailApp.Core.Rules;

public sealed record FilingOffer(string AccountId, string Entry, string FolderPath, int Count, string SampleName)
{
    internal string Key => FilingLearner.KeyOf(AccountId, Entry, FolderPath);
}

public sealed class FilingLearner
{
    /// <summary>Emails from one sender filed into one folder before asking.</summary>
    public const int OfferAfter = 2;

    private sealed class State
    {
        public Dictionary<string, int> Counts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Never { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly string _path;
    private readonly object _gate = new();
    private State? _state;

    public FilingLearner(string? path = null) => _path = path ?? Path.Combine(AppPaths.Root, "filing-learn.json");

    internal static string KeyOf(string accountId, string entry, string folderPath) =>
        $"{accountId}|{entry.ToLowerInvariant()}|{folderPath}";

    /// <summary>
    /// Record that these senders' emails were moved into <paramref name="folderPath"/>.
    /// Returns an offer when one of them has now been filed there OfferAfter
    /// times and nothing handles it yet; otherwise null.
    /// </summary>
    public FilingOffer? NoteFiled(string accountId, string folderPath,
        IEnumerable<(string Name, string Email)> senders, IReadOnlyList<MailRule> rules, IReadOnlySet<string> ownDomains)
    {
        if (string.IsNullOrEmpty(folderPath) || FolderRuleLearner.IsNonFilingFolder(folderPath)) return null;
        lock (_gate)
        {
            var s = Load();
            FilingOffer? offer = null;
            foreach (var (name, email) in senders)
            {
                if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) continue;
                var entry = FolderRuleLearner.EntryFor(email, ownDomains);
                var key = KeyOf(accountId, entry, folderPath);
                s.Counts[key] = s.Counts.GetValueOrDefault(key) + 1;
                if (offer is null && s.Counts[key] >= OfferAfter && !s.Never.Contains(key)
                    && FolderRuleBook.CoveringRule(rules, accountId, name, email) is null)
                    offer = new FilingOffer(accountId, entry, folderPath, s.Counts[key], name ?? "");
            }
            Save(s);
            return offer;
        }
    }

    /// <summary>"Yes" (rule added) or "Not now": start this pair's count again.</summary>
    public void Reset(FilingOffer offer)
    {
        lock (_gate) { var s = Load(); s.Counts.Remove(offer.Key); Save(s); }
    }

    /// <summary>"Never": don't offer this sender for this folder again.</summary>
    public void Never(FilingOffer offer)
    {
        lock (_gate) { var s = Load(); s.Counts.Remove(offer.Key); s.Never.Add(offer.Key); Save(s); }
    }

    private State Load()
    {
        if (_state is not null) return _state;
        try
        {
            if (File.Exists(_path))
                _state = JsonSerializer.Deserialize<State>(File.ReadAllText(_path));
        }
        catch { /* a damaged file just starts the counts again */ }
        _state ??= new State();
        _state.Counts = new Dictionary<string, int>(_state.Counts ?? new(), StringComparer.OrdinalIgnoreCase);
        _state.Never = new HashSet<string>(_state.Never ?? new(), StringComparer.OrdinalIgnoreCase);
        return _state;
    }

    private void Save(State s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { /* learning is a convenience; never break a move over it */ }
    }
}
