// FILE: tests/GreatEmailApp.Tests/Fakes.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 2
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// In-memory stand-ins for the stores and the IMAP service, so tests never
// touch %LOCALAPPDATA%, Credential Manager or a real mail server.

using System.Reflection;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

internal static class Make
{
    public static Account Account(string email) => new()
    {
        Id = "id-" + email, DisplayName = email, EmailAddress = email,
    };

    public static Message Msg(string sender, string senderEmail, string subject = "Hello",
        string preview = "", bool unread = true, string id = "1", DateTimeOffset? sentAt = null,
        string to = "", string cc = "") => new()
    {
        Id = id, AccountId = "acct", FolderId = "INBOX", Sender = sender, SenderEmail = senderEmail,
        Subject = subject, Preview = preview, Unread = unread, SentAt = sentAt ?? DateTimeOffset.UtcNow,
        To = to, Cc = cc,
    };
}

internal sealed class MemSpamStore : ISpamConfigStore
{
    public SpamFilterConfig Config;
    public int Saves;
    public MemSpamStore(SpamFilterConfig? c = null) => Config = c ?? new SpamFilterConfig();

    // Round-trip through JSON like the real store, so callers never share instances.
    public SpamFilterConfig Load() => Clone(Config);
    public void Save(SpamFilterConfig config) { Config = Clone(config); Saves++; Saved?.Invoke(this, EventArgs.Empty); }
    public event EventHandler? Saved;

    private static SpamFilterConfig Clone(SpamFilterConfig c) =>
        System.Text.Json.JsonSerializer.Deserialize<SpamFilterConfig>(System.Text.Json.JsonSerializer.Serialize(c))!;
}

internal sealed class MemAccountStore : IAccountStore
{
    private readonly List<Account> _accounts;
    public MemAccountStore(params Account[] accounts) => _accounts = accounts.ToList();
    public IReadOnlyList<Account> LoadAll() => _accounts;
    public void Save(IEnumerable<Account> accounts) { }
    /// <summary>The user adds an account while the app is running.</summary>
    public void Add(Account account) => _accounts.Add(account);
    public event EventHandler? Saved { add { } remove { } }
}

internal sealed class MemCredentialStore : ICredentialStore
{
    public bool HasPassword { get; init; } = true;
    public void Save(string accountId, string username, string password) { }
    public (string Username, string Password)? Read(string accountId) => HasPassword ? ("user", "pw") : null;
    public void Delete(string accountId) { }
}

internal sealed class IdlePoller : INewMailPoller
{
    public event EventHandler<NewMailEvent>? NewMailDetected { add { } remove { } }
    public event EventHandler<MessagesPolledEvent>? MessagesPolled;
    public int Subscribers => MessagesPolled?.GetInvocationList().Length ?? 0;
    public void Raise(MessagesPolledEvent ev) => MessagesPolled?.Invoke(this, ev);
    public void Start() { }
    public void Stop() { }
    public Task PollOnceAsync(CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// IImapService whose methods are supplied per test by name. Any method a test
/// didn't set up throws, so an unexpected server call fails the test loudly.
/// Every call is recorded in <see cref="Calls"/>.
/// </summary>
public class FakeImap : DispatchProxy
{
    public Dictionary<string, Func<object?[], object?>> Handlers { get; } = new();
    public List<(string Method, object?[] Args)> Calls { get; } = new();

    public static (IImapService Service, FakeImap Fake) Create()
    {
        var svc = Create<IImapService, FakeImap>();
        return (svc, (FakeImap)(object)svc);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod!.Name;
        Calls.Add((name, args ?? Array.Empty<object?>()));
        if (Handlers.TryGetValue(name, out var h)) return h(args ?? Array.Empty<object?>());
        throw new InvalidOperationException($"FakeImap: unexpected call to {name}");
    }
}

internal sealed class MemRulesStore : GreatEmailApp.Core.Services.IRulesStore
{
    private List<MailRule> _rules;
    public MemRulesStore(params MailRule[] rules) => _rules = rules.ToList();
    public IReadOnlyList<MailRule> LoadAll() => _rules;
    public void Save(IEnumerable<MailRule> rules) => _rules = rules.ToList();
    public IReadOnlyDictionary<string, DateTimeOffset> LoadDeleted() => new Dictionary<string, DateTimeOffset>();
    public void SaveDeleted(IReadOnlyDictionary<string, DateTimeOffset> deleted) { }
    public event EventHandler? Saved { add { } remove { } }
}

internal sealed class MemDraftStore : IDraftStore
{
    public Dictionary<string, Draft> Drafts { get; } = new();
    public int Saves;
    public IReadOnlyList<Draft> LoadAll() => Drafts.Values.ToList();
    public void Save(Draft draft) { Drafts[draft.Id] = draft; Saves++; }
    public void Delete(string id) => Drafts.Remove(id);
    public event EventHandler? Changed { add { } remove { } }
}
