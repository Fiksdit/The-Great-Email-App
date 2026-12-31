// FILE: tests/GreatEmailApp.Tests/ActivityLogTests.cs
// Created: 2026-12-04 | Revised: 2026-12-31 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: runs alone. The log folder is shared, so tests running at the same time
// wrote to it or locked it, and these failed now and then.
//
// ActivityLog: one line per entry, rolls over at MaxBytes, rule actions logged.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

internal static class TestLogSetup
{
    /// <summary>Keep every test's rule/poll log lines out of the real
    /// %LOCALAPPDATA%\GreatEmailApp\logs folder.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init() =>
        ActivityLog.Folder = Path.Combine(Path.GetTempPath(), "tgea-test-logs");
}

[CollectionDefinition("ActivityLog", DisableParallelization = true)]
public class ActivityLogCollection { }

[Collection("ActivityLog")]
public class ActivityLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"tgea-log-{Guid.NewGuid():N}");
    private readonly string _old;

    public ActivityLogTests() { _old = ActivityLog.Folder; ActivityLog.Folder = _dir; }
    public void Dispose() { ActivityLog.Folder = _old; try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Write_OneLinePerEntry_WithKind()
    {
        ActivityLog.Write("POLL", "a\r\nb");
        var lines = File.ReadAllLines(ActivityLog.CurrentPath);
        Assert.Single(lines, l => l.Contains("POLL  a b"));
        Assert.DoesNotContain(lines, l => l.TrimEnd() == "b");
    }

    [Fact]
    public void Write_RollsOverAtMaxBytes()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ActivityLog.CurrentPath, new string('x', (int)ActivityLog.MaxBytes));
        ActivityLog.Write("RULE", "after roll");
        Assert.True(File.Exists(ActivityLog.PreviousPath));
        Assert.Contains("after roll", File.ReadAllText(ActivityLog.CurrentPath));
        Assert.True(new FileInfo(ActivityLog.CurrentPath).Length < ActivityLog.MaxBytes);
    }

    [Fact]
    public async Task RuleAction_IsLogged()
    {
        var acct = Make.Account("jreed@fiksdit.com");
        var rule = new MailRule
        {
            Id = "r1", Name = "Federated: Cheryl Buist",
            Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = "cbuist@federatedservice.com" } },
            Actions = { new RuleActionItem { Type = RuleAction.MoveToFolder, Value = "INBOX.Federated.Cheryl Buist" } },
        };
        var (svc, fake) = FakeImap.Create();
        fake.Handlers["MoveToFolderAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        var engine = new RulesEngine(new MemRulesStore(new[] { rule }), new MemAccountStore(acct),
            new MemCredentialStore(), svc, new IdlePoller());

        await engine.ApplyAsync(acct, "INBOX", new[] { Make.Msg("test", "cbuist@federatedservice.com", id: "57") });

        var log = File.ReadAllText(ActivityLog.CurrentPath);
        Assert.Contains("RULE  jreed@fiksdit.com INBOX uid 57", log);
        Assert.Contains("[Federated: Cheryl Buist] move to INBOX.Federated.Cheryl Buist: ok", log);
    }
}
