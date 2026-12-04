// FILE: src/GreatEmailApp/App.xaml.cs
// Created: 2026-04-29 | Revised: 2026-12-04 | Rev: 18
// Changed by: Claude Opus 5.5 on behalf of James Reed

using System.IO;
using System.Windows;
using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Config;
using GreatEmailApp.Core.Crypto;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Search;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;
using GreatEmailApp.Core.Storage;
using GreatEmailApp.Core.Sync;
using GreatEmailApp.Core.Updates;
using GreatEmailApp.Services;

namespace GreatEmailApp;

public partial class App : Application
{
    public static ThemeManager Theme { get; } = new();

    // Lightweight service locator — Phase 2 doesn't need a full DI container.
    public static IImapService Imap { get; private set; } = null!;
    /// <summary>"Sign in with Microsoft / Google" mail accounts (P3-4).</summary>
    public static MailOAuthService MailOAuth { get; private set; } = null!;
    public static ISmtpService Smtp { get; private set; } = null!;
    public static ICredentialStore Credentials { get; private set; } = null!;
    public static IAccountStore Accounts { get; private set; } = null!;
    public static IContactsStore Contacts { get; private set; } = null!;
    public static IRulesStore Rules { get; private set; } = null!;
    public static IRulesEngine RulesEngine { get; private set; } = null!;
    public static MarkedMailCache MarkedMail { get; private set; } = null!;
    public static IRuleSuggestionEngine RuleSuggestions { get; private set; } = null!;
    public static ISpamConfigStore SpamConfig { get; private set; } = null!;
    public static ISpamFilter SpamFilter { get; private set; } = null!;
    public static ISpamFilterEngine SpamFilterEngine { get; private set; } = null!;
    public static IFolderCache FolderCache { get; private set; } = null!;
    public static IDraftStore Drafts { get; private set; } = null!;
    public static ISettingsStore SettingsStore { get; private set; } = null!;
    public static AppSettings Settings { get; set; } = null!;
    public static AppConfig Config { get; private set; } = null!;
    public static IAuthService Auth { get; private set; } = null!;
    public static IFirestoreSyncService Sync { get; private set; } = null!;
    public static IVaultSync VaultSync { get; private set; } = null!;
    public static VaultManager Vault { get; private set; } = null!;
    public static SyncCoordinator SyncCoordinator { get; private set; } = null!;
    public static IUpdateService Updates { get; private set; } = null!;
    public static IUpdateInstaller UpdateInstaller { get; private set; } = null!;
    public static INewMailPoller MailPoller { get; private set; } = null!;
    public static IMessageCache MessageCache { get; private set; } = null!;
    private static TrayNotifier? _tray;
    private static SingleInstanceGuard? _instanceGuard;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Force software rendering. Hardware-accelerated WPF on certain GPU /
        // driver combinations renders pure-white windows even though the visual
        // tree, theme dictionaries, and DynamicResource lookups all succeed
        // (FIX-2026-04-30-001 — reproduced on a fresh Win11 box, Tier 2 GPU).
        // SoftwareOnly is plenty fast for an email client and removes a whole
        // class of GPU-driver-dependent bugs across our target install base.
        System.Windows.Media.RenderOptions.ProcessRenderMode =
            System.Windows.Interop.RenderMode.SoftwareOnly;

        // Single-instance guard (KI-1). A second process would share the state
        // dir and run rules on the same new mail (double moves). If another
        // instance (installed release OR dev build) already runs, ask it to
        // come forward and leave before any service below starts.
        _instanceGuard = new SingleInstanceGuard();
        if (!_instanceGuard.IsFirstInstance)
        {
            _instanceGuard.SignalFirstInstance();
            _instanceGuard.Dispose();
            // NOTE: not Shutdown() — StartupUri still builds MainWindow after
            // OnStartup returns, and its VM crashes on the unset services
            // (NullReferenceException in MainViewModel.LoadAccounts). Nothing
            // has started yet, so a hard exit loses no state.
            Environment.Exit(0);
        }
        // The signal arrives on a thread-pool thread; Application.MainWindow
        // may only be read on the UI thread, so marshal before touching it.
        var dispatcher = Dispatcher;
        _instanceGuard.ListenForActivation(() =>
            dispatcher.BeginInvoke(new Action(TrayNotifier.BringMainWindowToFront)));
        Exit += (_, _) => _instanceGuard?.Dispose();

        base.OnStartup(e);

        // Register the process AppUserModelID and Start-menu shortcut BEFORE
        // any toast can fire. The poller spins up below; if a new-mail toast
        // lands without an AUMID-bound Start-menu .lnk, Windows surfaces the
        // "Look for an app in the Microsoft Store" popup on every notification.
        // See FIX-2026-05-13-002.
        ToastAumid.EnsureRegistered();

        AppPaths.EnsureRoot();

        // Permanent crash logger — writes any unhandled exception to
        // %LOCALAPPDATA%\GreatEmailApp\crash.log so post-mortem doesn't depend
        // on Windows Error Reporting bucket guessing. Cheap insurance.
        DispatcherUnhandledException += (_, ex) =>
        {
            LogCrash("DispatcherUnhandled", ex.Exception);
            ex.Handled = false; // still let the process die — we want the WER too
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
            LogCrash("AppDomainUnhandled", ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            LogCrash("UnobservedTask", ex.Exception);
            ex.SetObserved();
        };

        Config = AppConfig.Load(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));

        MailOAuth = new MailOAuthService(Config);
        Imap = new ImapService(MailOAuth);
        Smtp = new SmtpService(MailOAuth);
        Credentials = new WindowsCredentialStore();
        Accounts = new JsonAccountStore();
        Contacts = new JsonContactsStore();
        Rules = new JsonRulesStore();
        // SpamConfig store is created here (ahead of the spam filter/engine
        // below) because SyncCoordinator needs it to push/pull the spam config
        // doc alongside settings/accounts/rules.
        SpamConfig = new JsonSpamConfigStore();
        FolderCache = new JsonFolderCache();
        Drafts = new JsonDraftStore();
        SettingsStore = new JsonSettingsStore();
        Settings = SettingsStore.Load();
        Auth = new FirebaseAuthService(Config, new DpapiTokenVault());
        Sync = new FirestoreSyncService(Config, Auth);
        VaultSync = new FirestoreVaultSync(Config, Auth);
        Vault = new VaultManager(VaultSync, new DpapiLocalDataKeyCache(), Credentials, Accounts);
        SyncCoordinator = new SyncCoordinator(Settings, SettingsStore, Accounts, Contacts, Rules, SpamConfig, Auth, Sync);
        SyncCoordinator.RemotePullApplied += OnRemotePullApplied;
        Updates = new GitHubUpdateService();
        UpdateInstaller = new UpdateInstaller();
        MessageCache = new SqliteMessageCache();
        _ = MessageCache.InitAsync();
        MailPoller = new NewMailPoller(Settings, Accounts, Credentials, Imap);
        // Indexing piggybacks on the poller — every poll cycle that fetches
        // envelopes for a notification check also writes them into the cache,
        // so search has fresh data with no extra IMAP round-trips.
        MailPoller.MessagesPolled += async (_, ev) =>
        {
            try
            {
                await MessageCache.UpsertEnvelopesAsync(ev.Account.Id, ev.Account.EmailAddress, ev.FolderPath, ev.Messages);
                // Drop rows for mail that has left the Inbox since the last poll
                // (rules, spam filter, other programs). The poll reads only the
                // newest few, so only that UID range is judged.
                await MessageCache.PruneFolderAsync(ev.Account.Id, ev.FolderPath,
                    ev.Messages.Select(m => uint.TryParse(m.Id, out var u) ? u : 0u).Where(u => u > 0).ToList(),
                    complete: false);
            }
            catch { }
        };
        _tray = new TrayNotifier(MailPoller);
        MailPoller.Start();

        // Rules engine: subscribes to MessagesPolled so every poll cycle that
        // pulls fresh inbox state runs enabled rules against the new mail.
        RulesEngine = new RulesEngine(Rules, Accounts, Credentials, Imap, MailPoller);
        RulesEngine.Start();
        _tray.AttachPriorityAlerts(RulesEngine);

        // Flagged / Priority views open from this cache instantly; it re-checks
        // the server 20 s after startup (after the first folder loads), every
        // 15 min (marks changed in Outlook / webmail / the other PC), and soon
        // after rules mark new mail.
        MarkedMail = new MarkedMailCache(Imap, Accounts, Credentials);
        RulesEngine.MarksApplied += (_, _) => MarkedMail.ScheduleRefresh(TimeSpan.FromSeconds(10));
        MarkedMail.StartBackgroundRefresh(TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(15));
        RuleSuggestions = new RuleSuggestionEngine(MessageCache, Rules);

        // Spam filter: keyword + heuristic classifier. Same wire-in shape as
        // RulesEngine — subscribes to MessagesPolled, classifies each new
        // inbox message, marks Spam verdicts \Seen and moves them to Junk so
        // they never visibly land in the user's inbox. First-run scan of the
        // Sent folder seeds the trusted-senders list so anyone the user has
        // emailed gets a free pass. (SpamConfig store is instantiated earlier,
        // above the SyncCoordinator, so the config can sync across PCs.)
        SpamFilter = new SpamFilter();
        // Given RulesEngine, the spam filter runs after rules on each poll and
        // only sees mail no rule matched (P2-1e) — no more racing.
        SpamFilterEngine = new SpamFilterEngine(SpamConfig, SpamFilter, Accounts, Credentials, Imap, MailPoller,
            rules: RulesEngine);
        SpamFilterEngine.Start();
        Exit += (_, _) => { _tray?.Dispose(); (MailPoller as IDisposable)?.Dispose(); };

        Theme.Apply(Settings.Theme, Settings.Accent);

        // Silent re-auth → SyncCoordinator picks up SessionChanged and pulls.
        _ = RestoreAndStartSyncAsync();

        // Silent update probe. Result is logged via UpdateAvailable for UI to
        // surface a badge later; here we just warm the cache so the About tab
        // shows results instantly when the user opens it.
        _ = CheckForUpdatesSilentAsync();
    }

    private static async Task RestoreAndStartSyncAsync()
    {
        // SessionChanged fires inside TryRestoreAsync if it succeeds; the
        // coordinator subscribes to that and pulls. StartAsync covers the case
        // where the session is already restored (e.g. fast restart).
        try { await Auth.TryRestoreAsync(); }
        finally { _authRestoreCompleted.TrySetResult(); }
        await SyncCoordinator.StartAsync();
    }

    // Completes once the startup silent re-auth attempt has finished (success
    // or failure). The title-bar sign-in callout awaits this so it never flashes
    // on a PC that is about to restore a saved session.
    private static readonly TaskCompletionSource _authRestoreCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static Task AuthRestoreCompleted => _authRestoreCompleted.Task;

    private static void OnRemotePullApplied(object? sender, EventArgs e)
    {
        // Marshal to UI thread — the coordinator can fire from a background
        // pull task. Re-applying the theme picks up Theme/Accent changes;
        // MainViewModel.ReloadAccounts pulls the freshly-saved accounts.json.
        Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            Theme.Apply(Settings.Theme, Settings.Accent);
            if (Current.MainWindow?.DataContext is ViewModels.MainViewModel mvm)
                mvm.ReloadAccounts();
        }));
    }

    private static async Task CheckForUpdatesSilentAsync()
    {
        try
        {
            var result = await Updates.CheckAsync();
            if (result is Core.Services.Result<Core.Updates.UpdateInfo?>.Ok ok && ok.Value is not null)
                LatestUpdateInfo = ok.Value;
        }
        catch { /* best effort */ }
    }

    /// <summary>Cached most-recent silent-check result. Null if up to date or unknown.</summary>
    public static Core.Updates.UpdateInfo? LatestUpdateInfo { get; private set; }

    /// <summary>
    /// Persist AppSettings and re-apply any UI-affecting changes (theme/accent).
    /// Called from the Settings dialog after the user clicks Apply/Save.
    /// </summary>
    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            var path = Path.Combine(AppPaths.Root, "crash.log");
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}: {ex}\n\n";
            File.AppendAllText(path, line);
        }
        catch { /* logging is best-effort */ }
    }

    public static void PersistSettings()
    {
        SettingsStore.Save(Settings); // Saved event → SyncCoordinator debounced push.
        Theme.Apply(Settings.Theme, Settings.Accent);
    }
}
