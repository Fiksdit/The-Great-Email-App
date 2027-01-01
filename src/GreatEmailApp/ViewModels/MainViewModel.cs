// FILE: src/GreatEmailApp/ViewModels/MainViewModel.cs
// Created: 2026-04-29 | Revised: 2027-01-01 | Rev: 35
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 35: a Gmail folder opened for the first time shows its newest emails first and the rest
//         after (FIX-2027-01-01-001). Mark all as read covers subfolders (-002).
// Rev 34: a folder that takes over 5 s to load is logged (FIX-2026-12-31-004).
// Rev 33: Calendar panel (P2-18).
// Rev 32: any open folder follows new mail, not just the Inbox; a folder or email that
//         doesn't load is tried again, then says why; an email a rule just moved opens from
//         its new folder (FIX-2026-12-30-007). Lists leave out mail that a rule or the
//         spam filter is about to move (FIX-2026-12-30-008, -010).
// Rev 31: "Search server" works in the all-mail views, and its results aren't replaced by a
//         background refresh (FIX-2026-12-30-002). Mail filed by Create rule or "Always file
//         here" leaves the list at once (FIX-2026-12-30-003), using the rule that
//         holds the sender (-005).
// Rev 30: all-mail views (P1-23): Unread joins Priority and Flagged, each for all
//         accounts or one, with counts (MarkViewModel, OpenView).
// Rev 29: Unread / Flagged / Priority pills also fetch matches older than the newest
//         200, and badges follow mail read on other devices: corrected when a folder
//         is opened and every 5 minutes (FIX-2026-12-23-001).
// Rev 28: Mark as spam moves first, then blocks and learns, so a failed move that is
//         clicked again doesn't teach the filter twice; a failed move says the mail
//         is still here and is logged (FIX-2026-12-22-004).
// Rev 27: Priority pill. An empty Unread list says which subfolders hold the
//         unread mail the badge counts, as links (FIX-2026-12-22-003).
// Rev 26: learn as you go (P2-1h): moves into a folder are counted per sender;
//         after two, a banner offers "Always file mail from X here?".
//         Right-click → Create rule… opens the quick pop-up (P2-1i) first.
//         Empty Trash also deletes the folders inside Trash (named in the confirm)
//         and clears its caret at once. RefreshAll: Home › Refresh / F5.
// Rev 25: Zoom now drives the email zoom and is saved (AppSettings.Zoom); it
//         used to be a plain field the slider changed with no effect.
// Rev 24: multi-select (P1-12): Ctrl/Shift+click and Ctrl+A select several rows
//         (Core ListSelection); Delete, Archive, Junk, Mark as spam / Not spam and
//         Move act on the whole selection, one connection per folder (MoveManyAsync).
//         Delete all (P1-18) moves every email in the folder to Trash; in Trash it
//         runs the existing Empty folder (permanent, with its own warning).
// Rev 23: fast preview (P1-17). A click shows the body saved in cache.db when there
//         is one (no server trip); otherwise it fetches and saves it. After a folder
//         loads or refreshes, the newest PrefetchCount bodies (each under
//         PrefetchMaxBytes) are fetched in the background over one connection.
// Rev 21: Microsoft / Google accounts with no sign-in on this PC show "Sign in with …" (P3-4).
// Rev 22: unread badges refresh from the server after rules file mail into folders.
// Rev 20: MoveToFolder refuses a folder in another account (drag-and-drop can reach one).
// Also: Mark all as read is one server command for the whole folder (MarkAllSeenAsync).

using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IImapService _imap;
    private readonly ICredentialStore _creds;
    private readonly IAccountStore _accountStore;

    public ObservableCollection<AccountViewModel> Accounts { get; } = new();
    public ObservableCollection<MessageViewModel> Messages { get; } = new();

    /// <summary>
    /// Raised when SelectFolderAsync finishes loading a folder the user just
    /// clicked. MailList listens and snaps its ScrollViewer back to the top
    /// so each folder click lands at the newest message. NOT raised by
    /// RefreshCurrentFolderAsync (auto-refresh on poll) — that path
    /// deliberately preserves the user's scroll position so a 5-min poll
    /// doesn't yank them away from whatever they're reading.
    /// </summary>
    public event EventHandler? FolderLoaded;

    [ObservableProperty] private string activeRibbonTab = "Home";
    [ObservableProperty] private FolderViewModel? selectedFolder;
    [ObservableProperty] private MessageViewModel? selectedMessage;
    [ObservableProperty] private string filter = "All";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string statusMessage = "Ready";

    // "Always file mail from X here?" (P2-1h): offered after the user files
    // the same sender into the same folder FilingLearner.OfferAfter times.
    private readonly GreatEmailApp.Core.Rules.FilingLearner _filing = new();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilingOfferText), nameof(HasFilingOffer))]
    private GreatEmailApp.Core.Rules.FilingOffer? filingOffer;
    public bool HasFilingOffer => FilingOffer is not null;
    public string FilingOfferText => FilingOffer is { } o
        ? $"You've filed {o.Count} emails from {o.Entry}{(string.IsNullOrWhiteSpace(o.SampleName) ? "" : $" ({o.SampleName})")} in {FolderLabel(o.FolderPath)}. Always file its mail there?"
        : "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasAccounts;

    public string AppTitle => "The Great Email App";

    // Avatar shows the signed-in Firebase identity. When signed out we deliberately
    // show "?" + "Sign in" so the avatar prompts the user instead of pretending an
    // account is active. TitleBar's click handler routes to Settings → Sync in that case.
    public string AccountInitial
    {
        get
        {
            var s = App.Auth?.Current;
            if (s is null) return "?";
            var name = !string.IsNullOrWhiteSpace(s.DisplayName) ? s.DisplayName : s.Email;
            return string.IsNullOrEmpty(name) ? "?" : char.ToUpperInvariant(name[0]).ToString();
        }
    }
    public string AccountEmail => App.Auth?.Current?.Email ?? "Sign in";
    public bool IsSignedIn => App.Auth?.IsSignedIn ?? false;

    // Title-bar sync chip. Driven by real auth + SyncCoordinator state — never
    // a hardcoded "Sync on" literal. Hidden when signed-out so the chip stops
    // claiming sync is active on a fresh-install machine that hasn't signed in
    // yet. Updated via UpdateSyncIndicator() from SessionChanged + StateChanged.
    [ObservableProperty] private bool syncIndicatorVisible;
    [ObservableProperty] private string syncIndicatorText = "Sync on";
    [ObservableProperty] private System.Windows.Media.Brush? syncIndicatorBrush;
    [ObservableProperty] private string syncIndicatorTooltip = "";

    private CancellationTokenSource? _messageLoadCts;
    private CancellationTokenSource? _bodyLoadCts;
    private CancellationTokenSource? _prefetchCts;

    // NOTE: prefetch limits (P1-17). 50 = more than a screen of rows; 2 MB skips
    // emails with big attachments, which still load on click as before.
    private const int PrefetchCount = 50;
    private const long PrefetchMaxBytes = 2 * 1024 * 1024;
    private DispatcherTimer? _markReadTimer;
    private MessageViewModel? _markReadPending;

    public MainViewModel() : this(App.Imap, App.Credentials, App.Accounts) { }

    /// <summary>The Google Calendar side panel (P2-18).</summary>
    public CalendarViewModel Calendar { get; } = new(App.Calendar, () => App.Accounts?.LoadAll()
        .FirstOrDefault(a => a.AuthMethod == Core.Auth.MailAuthMethod.Google)?.EmailAddress);

    [RelayCommand]
    private void ToggleCalendar() => Calendar.IsOpen = !Calendar.IsOpen;

    private bool _draftSubscribed;

    /// <summary>Total local draft count across all accounts. Drives the
    /// ribbon Drafts button's badge chip.</summary>
    [ObservableProperty] private int draftCount;

    public bool HasDrafts => DraftCount > 0;
    partial void OnDraftCountChanged(int value) => OnPropertyChanged(nameof(HasDrafts));

    // True iff there's a non-empty search box value. Drives the visibility
    // of the "Search server for more results" link in the mail list.
    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    // Set to true while a server-side search result set is what's currently
    // populating Messages. When the user clears the search box, this flag
    // tells us to reload the folder (to wipe the cross-folder hits and
    // restore the normal local view).
    private bool _serverSearchActive;
    // Accounts the last server search couldn't cover, and why.
    private string _serverSearchProblem = "";

    /// <summary>The sidebar's Unread / Priority / Flagged for all accounts together.</summary>
    public IReadOnlyList<MarkViewModel> AllMarkViews { get; } = MarkViewModel.Set(null);

    /// <summary>
    /// Which sidebar all-mail view is in Messages. Null = a normal folder.
    /// No folder is selected while one is open; picking a folder ends it.
    /// </summary>
    [ObservableProperty] private MarkViewModel? openView;
    private MailMark? MarkedView => OpenView?.Mark;
    public bool IsMarkedViewActive => OpenView is not null;
    /// <summary>Label of the bulk-clear button over the list.</summary>
    public string ClearAllMarksLabel => MarkedView == MailMark.Priority ? "Clear all priority" : "Unflag all";
    /// <summary>Bulk-clear button shows in a Priority or Flagged view that has rows.</summary>
    public bool CanClearAllMarks => MarkedView is MailMark.Priority or MailMark.Flagged && Messages.Count > 0;
    private CancellationTokenSource? _flaggedLoadCts;

    /// <summary>Delete all (P1-18) shows for a real folder, not the Flagged/Priority views.</summary>
    public bool CanDeleteAll => SelectedFolder is { } f && !string.IsNullOrEmpty(f.Model.FullPath);
    /// <summary>In Trash the button empties it (permanent, asks first); elsewhere it moves to Trash.</summary>
    public string DeleteAllLabel => SelectedFolder?.Model.Special == SpecialFolder.Deleted ? "Empty Trash" : "Delete all";

    partial void OnSelectedFolderChanged(FolderViewModel? value)
    {
        OnPropertyChanged(nameof(CanDeleteAll));
        OnPropertyChanged(nameof(DeleteAllLabel));
    }

    partial void OnOpenViewChanged(MarkViewModel? oldValue, MarkViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsActive = false;
        if (newValue is not null) newValue.IsActive = true;
        OnPropertyChanged(nameof(IsMarkedViewActive));
        OnPropertyChanged(nameof(ClearAllMarksLabel));
        OnPropertyChanged(nameof(CanClearAllMarks));
        UpdateListEmptyState();
    }

    private static string MarkNoun(MailMark m) => m.ToString().ToLowerInvariant();

    // Filter pill + search-box plumbing. Both refresh the same default
    // ICollectionView; the predicate combines pill-state AND search-text.
    partial void OnFilterChanged(string value)
    {
        System.Windows.Data.CollectionViewSource.GetDefaultView(Messages)?.Refresh();
        MarkGroupTransitions();
        UpdateListEmptyState();
        _ = LoadOlderMatchesAsync();
    }

    // ─── Filter matches older than the loaded list (FIX-2026-12-23-001) ───

    /// <summary>How many of a folder's newest messages the list loads (§14).</summary>
    private const int ListLimit = 200;
    /// <summary>What a folder with no saved copy shows first, while the rest loads.</summary>
    private const int FirstLook = 25;
    // "Looking for older …" while the server is asked, or why that failed.
    private bool _olderLoading;
    private string _olderProblem = "";
    private CancellationTokenSource? _olderCts;

    private static MailMark? KindOf(string pill) => Enum.TryParse<MailMark>(pill, out var mark) ? mark : null;

    /// <summary>
    /// With a pill on and only part of the folder loaded, ask the server for every
    /// match and add the older ones. They're marked OlderMatch, so All stays "the
    /// newest 200" without odd old messages at the end.
    /// </summary>
    private async Task LoadOlderMatchesAsync()
    {
        _olderCts?.Cancel();
        _olderLoading = false;
        _olderProblem = "";
        if (KindOf(Filter) is not { } kind || SelectedFolder is not { } folder || _serverSearchActive
            || IsBusy || Messages.Count(m => !m.OlderMatch) < ListLimit) return;
        var account = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId)?.Model;
        if (account is null || _creds.Read(account.Id) is not { } creds) return;

        var cts = _olderCts = new CancellationTokenSource();
        _olderLoading = true;
        UpdateListEmptyState();
        var res = await _imap.ListFilteredAsync(account, creds.Password, folder.Model.FullPath, kind, 500, cts.Token);
        // Another pill, folder or load took over: its own call owns the state now.
        if (cts.IsCancellationRequested || !ReferenceEquals(SelectedFolder, folder)) return;
        _olderLoading = false;
        if (res is Result<(List<Message> Messages, int Total)>.Ok ok)
        {
            var have = Messages.Select(m => m.Model.Id).ToHashSet();
            foreach (var m in ReadyToShow(ok.Value.Messages).Where(m => !have.Contains(m.Id)))
                InsertByDate(new MessageViewModel(m) { OlderMatch = true });
            MarkGroupTransitions();
            if (kind == MailMark.Unread) SetFolderUnread(folder, ok.Value.Total);
        }
        else _olderProblem = $"Couldn't look for older ones: {res.AsError}";
        UpdateListEmptyState();
    }

    /// <summary>Put a row where its date belongs: mail filed late can be older than
    /// rows that arrived before it, so the older matches don't all go at the end.</summary>
    private void InsertByDate(MessageViewModel row)
    {
        int at = Messages.Count;
        while (at > 0 && (Messages[at - 1].Model.SentAt ?? DateTimeOffset.MinValue) < (row.Model.SentAt ?? DateTimeOffset.MinValue)) at--;
        Messages.Insert(at, row);
    }

    /// <summary>The server's own count for a folder: put it on the badge.</summary>
    private static void SetFolderUnread(FolderViewModel folder, int unread)
    {
        if (folder.Model.UnreadCount == unread) return;
        folder.Model.UnreadCount = unread;
        folder.OnUnreadChanged();
    }

    /// <summary>A listing shorter than the limit is the whole folder, so its unread
    /// mail is the true count, whatever other devices read in the meantime.</summary>
    private static void CorrectBadge(FolderViewModel folder, IReadOnlyCollection<Message> listed)
    {
        if (listed.Count < ListLimit) SetFolderUnread(folder, listed.Count(m => m.Unread));
    }

    partial void OnIsBusyChanged(bool value) => UpdateListEmptyState();

    /// <summary>Text shown in the middle of an empty mail list ("" = hidden).</summary>
    [ObservableProperty] private string listEmptyText = "";
    /// <summary>Show the "Show flagged from all folders" link under the empty text.</summary>
    [ObservableProperty] private bool showAllFlaggedLink;
    /// <summary>Show the "Show priority from all folders" link under the empty text.</summary>
    [ObservableProperty] private bool showAllPriorityLink;
    /// <summary>Subfolders holding the unread mail an empty Unread list doesn't show.</summary>
    [ObservableProperty] private IReadOnlyList<FolderViewModel> unreadElsewhere = Array.Empty<FolderViewModel>();
    // Why the last Flagged-view search came back short (no password, server error).
    private string _flaggedProblem = "";
    // True while the Flagged-view search runs. Separate from IsBusy, which a
    // folder load finishing at startup clears mid-search (that showed "No
    // flagged messages" before the results arrived).
    private bool _flaggedLoading;

    /// <summary>
    /// Explain an empty list instead of leaving a blank pane: nothing flagged
    /// anywhere vs. accounts that could not be searched, or a folder whose
    /// Flagged pill is empty (flagged mail is usually filed by rules into
    /// other folders, so offer the all-folders view).
    /// </summary>
    private void UpdateListEmptyState()
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(Messages);
        var empty = view?.IsEmpty ?? Messages.Count == 0;
        OnPropertyChanged(nameof(CanClearAllMarks));
        ShowAllPriorityLink = false;
        UnreadElsewhere = Array.Empty<FolderViewModel>();
        if (empty && _flaggedLoading && MarkedView is { } loading)
        {
            // The all-folders search takes 10–15 s; a blank list looked like
            // "nothing flagged".
            ListEmptyText = $"Searching every folder for {MarkNoun(loading)} messages…";
            ShowAllFlaggedLink = false;
            return;
        }
        if (!empty || IsBusy || !HasAccounts)
        {
            ListEmptyText = "";
            ShowAllFlaggedLink = false;
            return;
        }
        if (_serverSearchActive && Messages.Count == 0)
        {
            ListEmptyText = ("No matches on the server. " + _serverSearchProblem).TrimEnd();
            ShowAllFlaggedLink = false;
        }
        else if (_olderLoading && SelectedFolder is not null && !HasSearchText)
        {
            ListEmptyText = $"Looking for older {Filter.ToLowerInvariant()} messages…";
            ShowAllFlaggedLink = false;
        }
        else if (_olderProblem.Length > 0 && SelectedFolder is not null && !HasSearchText)
        {
            ListEmptyText = $"No {Filter.ToLowerInvariant()} messages among the newest {ListLimit}. {_olderProblem}";
            ShowAllFlaggedLink = false;
        }
        else if (IsMarkedViewActive && Messages.Count > 0)
        {
            // The list has mail; the pill or the search box is hiding all of it.
            ListEmptyText = HasSearchText ? "No matches in this list." : $"No {Filter.ToLowerInvariant()} messages in this list.";
            ShowAllFlaggedLink = false;
        }
        else if (OpenView is { } open)
        {
            var (mark, where) = (open.Mark, open.Account is null ? "any folder" : $"{open.Account.EmailAddress}");
            ListEmptyText = string.IsNullOrEmpty(_flaggedProblem)
                ? $"No {MarkNoun(mark)} messages in {where}."
                : $"No {MarkNoun(mark)} messages found. " + _flaggedProblem;
            ShowAllFlaggedLink = false;
        }
        else if (Filter == "Flagged" && !HasSearchText)
        {
            ListEmptyText = "No flagged messages in this folder.";
            ShowAllFlaggedLink = true;
        }
        else if (Filter == "Priority" && !HasSearchText)
        {
            ListEmptyText = "No priority messages in this folder.";
            ShowAllFlaggedLink = false;
            ShowAllPriorityLink = true;
        }
        else if (Filter == "Unread" && !HasSearchText && SelectedFolder is { } folder)
        {
            // A collapsed folder's badge counts its subfolders too, so "nothing
            // unread" here looked like a wrong badge. Say where the mail is.
            UnreadElsewhere = folder.UnreadSubfolders().ToList();
            ListEmptyText = UnreadElsewhere.Count > 0
                ? "No unread messages in this folder. The unread mail is in:"
                : "No unread messages in this folder.";
            ShowAllFlaggedLink = false;
        }
        else
        {
            ListEmptyText = HasSearchText ? "No matches in this folder." : "";
            ShowAllFlaggedLink = false;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        System.Windows.Data.CollectionViewSource.GetDefaultView(Messages)?.Refresh();
        MarkGroupTransitions();
        OnPropertyChanged(nameof(HasSearchText));
        UpdateListEmptyState();

        // If the user cleared the box AND we had server-search results in
        // the list (which include other folders), reload the current folder
        // to restore the normal view. Without this the cross-folder hits
        // would linger after the user emptied the box.
        if (string.IsNullOrWhiteSpace(value) && _serverSearchActive)
        {
            _serverSearchActive = false;
            if (OpenView is { } open) _ = ShowMarkViewAsync(open);
            else _ = SelectFolderAsync(SelectedFolder);
        }
    }

    /// <summary>
    /// Basic in-folder search. STRICT: matches only against sender display
    /// name, sender email address, and subject. Never the body — the user
    /// explicitly wants to avoid false positives like "sentrix" hitting
    /// thousands of newsletter mentions when they're hunting for "mobile
    /// sentrix" orders. Full-text / advanced search lives in roadmap P1-15+.
    /// Case-insensitive partial match.
    /// </summary>
    private bool MessageMatchesFilter(object o)
    {
        if (o is not MessageViewModel m) return false;

        // Pill predicate first (cheaper).
        var passesPill = Filter switch
        {
            "Unread"   => m.Unread,
            "Flagged"  => m.Flagged,
            "Priority" => m.Priority,
            _          => !m.OlderMatch,  // "All" or anything unrecognized.
        };
        if (!passesPill) return false;

        var q = SearchText;
        if (string.IsNullOrWhiteSpace(q)) return true;

        // Strict-fields contains-check. Three independent text fields, OR'd.
        return ContainsCI(m.Sender, q)
            || ContainsCI(m.SenderEmail, q)
            || ContainsCI(m.Subject, q);
    }

    private static bool ContainsCI(string? haystack, string needle) =>
        !string.IsNullOrEmpty(haystack)
        && haystack.Contains(needle, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>Email zoom in percent (status-bar slider). Stored in AppSettings.Zoom.</summary>
    public int Zoom
    {
        get => App.Settings?.Zoom ?? 100;
        set => App.SetReadingZoom(value);
    }

    public MainViewModel(IImapService imap, ICredentialStore creds, IAccountStore accountStore)
    {
        _imap = imap;
        _creds = creds;
        _accountStore = accountStore;
        App.ReadingZoomChanged += (_, _) => OnPropertyChanged(nameof(Zoom));
        LoadAccounts();

        // Wire the All/Unread/Flagged/Priority pills to actually filter the list.
        // The pills set MainViewModel.Filter; OnFilterChanged below refreshes the
        // collection view so the predicate runs again. Without this hook the pills
        // toggled state but never hid anything.
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(Messages);
        if (view is not null) view.Filter = MessageMatchesFilter;
        Messages.CollectionChanged += (_, e) =>
        {
            UpdateListEmptyState();
            // A message moved or deleted out of the list: drop it from the
            // Flagged / Priority cache now; if it was marked, a quick background
            // check finds it again in its new folder.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove && e.OldItems is not null && App.MarkedMail is not null)
                foreach (MessageViewModel gone in e.OldItems)
                {
                    App.MarkedMail.Remove(gone.Model);
                    if (gone.Flagged || gone.Priority || gone.Unread) App.MarkedMail.ScheduleRefresh(TimeSpan.FromSeconds(5));
                }
        };
        if (App.MarkedMail is not null)
        {
            App.MarkedMail.Refreshed += (_, mark) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => OnMarkedMailRefreshed(mark)));
            App.MarkedMail.Changed += (_, _) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(UpdateMarkCounts));
        }

        // Subscribe once for the lifetime of the VM (App.Drafts is a singleton).
        if (!_draftSubscribed && App.Drafts is not null)
        {
            App.Drafts.Changed += (_, _) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(RefreshDraftCount));
            _draftSubscribed = true;
            RefreshDraftCount();
        }

        // Repaint the avatar when sign-in state changes (Settings → Sync → Google sign-in,
        // sign-out, or silent restore at startup). Also re-evaluates the title-bar sync
        // chip — signed-out hides it; signed-in shows "Sync on" until a coordinator
        // event refines the label.
        if (App.Auth is not null)
        {
            App.Auth.SessionChanged += (_, _) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    OnPropertyChanged(nameof(AccountInitial));
                    OnPropertyChanged(nameof(AccountEmail));
                    OnPropertyChanged(nameof(IsSignedIn));
                    UpdateSyncIndicator(null);
                }));
        }

        // Live sync state for the title-bar chip. The coordinator fires from
        // background tasks, so marshal to the UI thread before touching VM
        // properties.
        if (App.SyncCoordinator is not null)
        {
            App.SyncCoordinator.StateChanged += (_, ev) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => UpdateSyncIndicator(ev)));
        }

        // Auto-refresh the visible mail list when the new-mail poller finishes
        // a cycle. Without this, mail arriving while the user is alt-tabbed
        // away updates the cache + search index + spam filter + rules engine
        // but never reaches the on-screen Messages collection — so the user
        // came back to a stale list and had to click a folder to see new mail.
        // The poller fires on a worker thread; marshal to UI before touching
        // Messages.
        if (App.MailPoller is not null)
        {
            App.MailPoller.MessagesPolled += (_, ev) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    RefreshCountsIfDue(ev.Account.Id);
                    // New mail joins the all-unread views once the rules and spam filter have filed it.
                    if (ev.NewUids?.Count > 0) App.MarkedMail?.ScheduleRefresh(TimeSpan.FromSeconds(15), MailMark.Unread);
                }));
        }

        // After the rules and the spam filter, not on the poll itself: the list used to load
        // while mail was still being moved, and showed it (FIX-2026-12-30-008, -010).
        if (App.SpamFilterEngine is not null)
        {
            App.SpamFilterEngine.PollChecked += (_, ev) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => OnPollChecked(ev)));
        }

        // Rules file mail into folders on the server; without this the
        // destination's unread badge stayed at its startup value (Cheryl's
        // folder showed nothing with 4 unread). Refresh that account's counts.
        if (App.RulesEngine is not null)
        {
            App.RulesEngine.MailMoved += (_, ev) =>
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => ScheduleFolderCountRefresh(ev.Account.Id)));
        }

        UpdateSyncIndicator(null);
    }

    private readonly Dictionary<string, CancellationTokenSource> _countRefresh = new();
    private readonly Dictionary<string, DateTime> _countedAt = new();
    // NOTE: mail read on the phone or another PC changes counts without anything
    // happening here. 5 minutes: one short connection per account, not one per poll.
    private static readonly TimeSpan CountEvery = TimeSpan.FromMinutes(5);

    /// <summary>After a poll: re-read the account's badges if that's due. UI thread only.</summary>
    private void RefreshCountsIfDue(string accountId)
    {
        if (_countRefresh.ContainsKey(accountId)) return;
        if (!_countedAt.TryGetValue(accountId, out var last)) { _countedAt[accountId] = DateTime.UtcNow; return; } // startup just loaded them
        if (DateTime.UtcNow - last >= CountEvery) ScheduleFolderCountRefresh(accountId);
    }

    /// <summary>
    /// Re-read one account's unread counts from the server a moment from now.
    /// A run of rule moves (one event per poll folder) collapses into one refresh.
    /// UI thread only.
    /// </summary>
    private void ScheduleFolderCountRefresh(string accountId)
    {
        if (_countRefresh.TryGetValue(accountId, out var old)) old.Cancel();
        var cts = new CancellationTokenSource();
        _countRefresh[accountId] = cts;
        _countedAt[accountId] = DateTime.UtcNow;
        _ = RefreshFolderCountsAsync(accountId, cts.Token);
    }

    private async Task RefreshFolderCountsAsync(string accountId, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(true);
            var accountVm = Accounts.FirstOrDefault(a => a.Model.Id == accountId);
            if (accountVm is null) return;
            var creds = _creds.Read(accountId);
            if (creds is null) return;

            var res = await _imap.ListFoldersAsync(accountVm.Model, creds.Value.Password, ct).ConfigureAwait(true);
            if (res is not Result<System.Collections.Generic.List<Folder>>.Ok ok || ct.IsCancellationRequested) return;

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Collect(IEnumerable<Folder> fs) { foreach (var f in fs) { if (!string.IsNullOrEmpty(f.FullPath)) counts[f.FullPath] = f.UnreadCount; Collect(f.Children); } }
            Collect(ok.Value);

            int changed = 0;
            void Apply(IEnumerable<FolderViewModel> vms)
            {
                foreach (var vm in vms)
                {
                    if (counts.TryGetValue(vm.Model.FullPath, out var n) && n != vm.Model.UnreadCount)
                    {
                        vm.Model.UnreadCount = n;
                        vm.OnUnreadChanged();
                        changed++;
                    }
                    Apply(vm.Children);
                }
            }
            Apply(accountVm.Folders);
            if (changed > 0)
            {
                UpdateListEmptyState();
                App.MarkedMail?.ScheduleRefresh(TimeSpan.FromSeconds(5), MailMark.Unread);
            }
            ActivityLog.Write("COUNT", $"{accountVm.Model.EmailAddress}: unread badges refreshed, {changed} changed");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MainViewModel.RefreshFolderCounts] {ex.Message}");
        }
        finally
        {
            if (_countRefresh.TryGetValue(accountId, out var cur) && cur.Token == ct)
            {
                _countRefresh.Remove(accountId);
                cur.Dispose();
            }
        }
    }

    /// <summary>
    /// Marshalled to the UI thread from SpamFilterEngine.PollChecked: a poll is in
    /// and the rules and the spam filter have moved what they move. If the user is viewing any folder of that account
    /// (a rule may just have filed mail into it), re-pull its list from IMAP.
    /// </summary>
    private async void OnPollChecked(GreatEmailApp.Core.Notifications.MessagesPolledEvent ev)
    {
        try
        {
            var folder = SelectedFolder;
            if (folder is null) return;
            if (folder.Model.AccountId != ev.Account.Id) return;

            await RefreshCurrentFolderAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Refresh failure must not blow up the UI thread. Worst case the
            // user sees the stale list and the next poll tries again.
            Console.Error.WriteLine($"[MainViewModel.OnPollChecked] {ex.Message}");
        }
    }

    /// <summary>
    /// Re-pull the SelectedFolder's message list from IMAP and replace
    /// Messages in place. Preserves SelectedMessage selection if the UID is
    /// still present after the refresh. Quietly no-ops if nothing's selected
    /// or credentials are missing. Does NOT touch StatusMessage or IsBusy —
    /// the user shouldn't see "Loading…" pop up out of nowhere.
    /// </summary>
    /// <returns>What went wrong, or null.</returns>
    private async Task<string?> RefreshCurrentFolderAsync()
    {
        var folder = SelectedFolder;
        if (folder is null || string.IsNullOrEmpty(folder.Model.FullPath)) return null;
        if (_serverSearchActive) return null; // the list holds search results; clearing the box reloads the folder

        var account = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId)?.Model;
        if (account is null) return null;
        var creds = _creds.Read(account.Id);
        if (creds is null) return null;

        var res = await ListFolderAsync(account, creds.Value.Password, folder.Model.FullPath, CancellationToken.None);
        if (res is not Result<System.Collections.Generic.List<Message>>.Ok ok) return res.AsError;
        var ready = ReadyToShow(ok.Value);

        // Re-verify the user is still on the same folder. The 0.5-3s IMAP
        // round-trip gives plenty of window to click into a different folder;
        // without this check the refresh would clobber the new folder's list
        // with stale data from the folder we started loading.
        if (!ReferenceEquals(SelectedFolder, folder) || _serverSearchActive) return null;

        // Nothing new since the last look (most polls): leave the list alone, so it
        // doesn't shift under someone reading or scrolling it.
        static string KeyOf(Message m) => $"{m.Id}|{m.Unread}|{m.Flagged}|{m.Priority}";
        if (ready.Select(KeyOf).SequenceEqual(Messages.Where(m => !m.OlderMatch).Select(m => KeyOf(m.Model))))
        {
            CorrectBadge(folder, ok.Value);
            return null;
        }

        // Snapshot the current selection PLUS its loaded body. We're about to
        // rebuild the message list with fresh envelope objects from IMAP —
        // those envelopes don't carry BodyHtml/BodyPlain (those come from the
        // separate FetchBodyAsync call on selection). If we just swap the VM,
        // MessageBodyView sees the new (empty) body and the reading pane goes
        // blank mid-read. Carrying the bodies across keeps the pane stable.
        var selectedUid = SelectedMessage?.Model.Id;
        var snapBodyHtml = SelectedMessage?.Model.BodyHtml;
        var snapBodyPlain = SelectedMessage?.Model.BodyPlain;

        // Keep the pill's older matches on screen through the rebuild, or they
        // would vanish at the next poll.
        var listed = ok.Value.Select(m => m.Id).ToHashSet();
        var older = ok.Value.Count < ListLimit
            ? new List<MessageViewModel>()
            : Messages.Where(m => m.OlderMatch && !listed.Contains(m.Model.Id)).ToList();
        Messages.Clear();
        foreach (var m in ready)
            Messages.Add(new MessageViewModel(m));
        foreach (var m in older) InsertByDate(m);
        MarkGroupTransitions();
        CorrectBadge(folder, ok.Value);

        StartBodyPrefetch(account, creds.Value.Password, folder.Model.FullPath, ready);

        if (!string.IsNullOrEmpty(selectedUid))
        {
            var restore = Messages.FirstOrDefault(m => m.Model.Id == selectedUid);
            if (restore is not null)
            {
                // Copy the already-fetched body across to the new VM so the
                // reading pane stays populated. OnBodyLoaded fires the property
                // change notifications MessageBodyView listens for.
                if (!string.IsNullOrEmpty(snapBodyHtml)) restore.Model.BodyHtml = snapBodyHtml!;
                if (!string.IsNullOrEmpty(snapBodyPlain)) restore.Model.BodyPlain = snapBodyPlain!;
                if (!string.IsNullOrEmpty(snapBodyHtml) || !string.IsNullOrEmpty(snapBodyPlain))
                    restore.OnBodyLoaded();
                restore.IsSelected = true;
                SelectedMessage = restore;
            }
            else
            {
                SelectedMessage = null;
            }
        }
        return null;
    }

    /// <summary>What a list may show: not the mail a rule or the spam filter is about to move, or has.</summary>
    private static List<Message> ReadyToShow(List<Message> messages)
    {
        var list = App.RulesEngine?.ReadyToShow(messages) ?? messages;
        return App.SpamFilterEngine?.ReadyToShow(list) ?? list;
    }

    /// <summary>A folder's newest mail, tried twice; a failure or a slow answer is logged.</summary>
    private async Task<Result<List<Message>>> ListFolderAsync(Account account, string password, string path, CancellationToken ct,
        int limit = ListLimit)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var res = await MailRetry.ReadAsync(t => _imap.ListMessagesAsync(account, password, path, limit, t), ct);
        if (!ct.IsCancellationRequested && res.AsError is { } error)
            ActivityLog.Write("OPEN", $"{account.EmailAddress} {path}: failed after {sw.ElapsedMilliseconds} ms: {error}");
        else if (!ct.IsCancellationRequested && sw.ElapsedMilliseconds > 5000)
            ActivityLog.Write("OPEN", $"{account.EmailAddress} {path}: {sw.ElapsedMilliseconds} ms");
        return res;
    }

    /// <summary>
    /// Compute the title-bar sync chip's visibility, label, color, and tooltip
    /// from the current auth state and the latest coordinator event. Called on
    /// SessionChanged and on every coordinator StateChanged tick.
    /// </summary>
    private void UpdateSyncIndicator(GreatEmailApp.Core.Sync.SyncEvent? ev)
    {
        if (!IsSignedIn)
        {
            // Signed-out: hide entirely. The avatar is the affordance to sign in;
            // the chip stays out of the way so it never falsely advertises "Sync on."
            SyncIndicatorVisible = false;
            SyncIndicatorTooltip = "";
            return;
        }

        SyncIndicatorVisible = true;
        var kind = ev?.Kind ?? GreatEmailApp.Core.Sync.SyncEventKind.Idle;
        // Legend appended to every tooltip so hovering any state explains all
        // three colors. Without this the user might never see amber/red and
        // wouldn't know what they mean if they did.
        const string Legend = "\n\nGreen — live and idle\nAmber — currently syncing\nRed — last sync failed";
        switch (kind)
        {
            case GreatEmailApp.Core.Sync.SyncEventKind.Pulling:
            case GreatEmailApp.Core.Sync.SyncEventKind.Pushing:
                SyncIndicatorText = "Syncing…";
                SyncIndicatorBrush = Application.Current?.TryFindResource("AccentBrush") as System.Windows.Media.Brush;
                SyncIndicatorTooltip = "Syncing settings, accounts, contacts, and rules with Firebase." + Legend;
                break;
            case GreatEmailApp.Core.Sync.SyncEventKind.Failed:
                SyncIndicatorText = "Sync error";
                SyncIndicatorBrush = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0xE1, 0x4D, 0x4D));
                var failHeader = string.IsNullOrEmpty(ev?.Detail)
                    ? "Sync failed. Open Settings → Sync to retry."
                    : $"Sync failed: {ev.Detail}";
                SyncIndicatorTooltip = failHeader + Legend;
                break;
            default:
                // Idle / Pushed / Applied — sync is live and quiet.
                SyncIndicatorText = "Sync on";
                SyncIndicatorBrush = Application.Current?.TryFindResource("GreenBrush") as System.Windows.Media.Brush;
                SyncIndicatorTooltip = "Firebase sync is live. Settings, accounts, contacts, and rules sync across PCs." + Legend;
                break;
        }
    }

    private void RefreshDraftCount() => DraftCount = App.Drafts?.LoadAll().Count ?? 0;

    private void LoadAccounts()
    {
        Accounts.Clear();
        Messages.Clear();
        var stored = _accountStore.LoadAll();
        // Mail-list rows for mail sent from these addresses show "To: …".
        MessageViewModel.SetOwnAddresses(stored.Select(a => a.EmailAddress));

        if (stored.Count == 0)
        {
            // Empty state: real, not faked. The sidebar shows the welcome
            // template; clicking "Add account" opens AddAccountDialog.
            HasAccounts = false;
            StatusMessage = "No accounts yet — click \"Add account\" to get started.";
            return;
        }

        HasAccounts = true;
        // Only the FIRST account (by stored order) is allowed to auto-select its
        // inbox at startup. Otherwise, multi-account setups race: whichever
        // account's IMAP LIST answered first won the SelectedFolder slot, so the
        // app appeared to "start in a random folder." Now the primary account
        // wins deterministically; the user can still click into any account
        // after startup.
        bool isPrimary = true;
        foreach (var a in stored)
        {
            var vm = new AccountViewModel(a);
            Accounts.Add(vm);
            // Kick off folder load. Fire-and-forget; UI updates on completion.
            _ = LoadFoldersAsync(vm, autoSelectInbox: isPrimary);
            isPrimary = false;
        }
        UpdateMarkCounts();
        // The account rows were rebuilt and the list emptied: reopen the same view on the new ones.
        if (OpenView is { } was)
            _ = ShowMarkViewAsync(Accounts.FirstOrDefault(a => a.Model.Id == was.Account?.Id)?.MarkViews
                .First(v => v.Mark == was.Mark) ?? AllMarkViews.First(v => v.Mark == was.Mark));

        // LoadFoldersAsync flags missing passwords synchronously (before its
        // first await), so NeedsPassword is already set here. Don't overwrite
        // that warning with a cheerful "Loaded N account(s)".
        var missing = Accounts.Count(a => a.NeedsPassword);
        StatusMessage = missing == 0
            ? $"Loaded {stored.Count} account(s)."
            : $"{missing} account(s) need a password on this PC — unlock password sync in Settings → Sync, or click \"Enter password\" in the sidebar.";
    }

    /// <summary>
    /// Called after the user enters a password for an account that had none on
    /// this PC (sidebar "Enter password"). The credential is already saved;
    /// clear the flag and load folders.
    /// </summary>
    public void OnPasswordEntered(AccountViewModel accountVm)
    {
        accountVm.NeedsPassword = false;
        _ = LoadFoldersAsync(accountVm, autoSelectInbox: SelectedFolder is null);
    }

    // Status-bar dot: red if any account needs a password or errored, amber
    // while any is syncing, green when every account is connected, grey otherwise.
    public System.Windows.Media.Brush ConnectionBrush
    {
        get
        {
            var key = Accounts.Count == 0 ? "TertiaryTextBrush"
                : Accounts.Any(a => a.NeedsPassword || a.Status == AccountStatus.Error) ? "RoseBrush"
                : Accounts.Any(a => a.Status == AccountStatus.Syncing) ? "AmberBrush"
                : Accounts.All(a => a.Status == AccountStatus.Connected) ? "GreenBrush"
                : "TertiaryTextBrush";
            return Application.Current?.TryFindResource(key) as System.Windows.Media.Brush
                ?? System.Windows.Media.Brushes.Gray;
        }
    }

    private void SetAccountStatus(AccountViewModel accountVm, AccountStatus status)
    {
        accountVm.SetStatus(status);
        OnPropertyChanged(nameof(ConnectionBrush));
    }

    private async Task LoadFoldersAsync(AccountViewModel accountVm, bool autoSelectInbox = false)
    {
        var account = accountVm.Model;
        var creds = _creds.Read(account.Id);
        if (accountVm.IsOAuth && !App.MailOAuth.HasSignIn(account.Id))
        {
            // Microsoft / Google sign-ins are per PC (DPAPI file); the password
            // vault may have restored only the marker.
            accountVm.NeedsPassword = true;
            SetAccountStatus(accountVm, AccountStatus.Error);
            StatusMessage = $"Sign-in needed on this PC for {account.EmailAddress} — click \"{accountVm.CredentialPromptAction}\" in the sidebar.";
            return;
        }
        if (creds is null)
        {
            // Normal on a new PC: cloud sync restored the account list, but
            // passwords live in Windows Credential Manager and don't roam.
            accountVm.NeedsPassword = true;
            SetAccountStatus(accountVm, AccountStatus.Error);
            StatusMessage = $"No password on this PC for {account.EmailAddress} — unlock password sync in Settings → Sync, or click \"Enter password\" in the sidebar.";
            return;
        }

        SetAccountStatus(accountVm, AccountStatus.Syncing);

        // Paint cached folders immediately so the sidebar isn't blank during the
        // 1–3s IMAP LIST round-trip. The live fetch below will replace them once
        // the server answers.
        var cached = App.FolderCache.Load(account.Id);
        if (cached.Count > 0 && accountVm.Folders.Count == 0)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                foreach (var f in cached)
                {
                    f.AccountId = account.Id;
                    accountVm.Folders.Add(new FolderViewModel(f));
                }
            });
        }

        var result = await _imap.ListFoldersAsync(account, creds.Value.Password);
        if (result is Result<System.Collections.Generic.List<Folder>>.Ok ok)
        {
            SetAccountStatus(accountVm, AccountStatus.Connected);
            // Persist for next launch — local-only, never synced.
            App.FolderCache.Save(account.Id, ok.Value);
            // Replace folder collection
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                accountVm.Folders.Clear();

                // ok.Value contains the top-level folders; each folder's Children
                // collection holds its sub-tree (FolderViewModel ctor recurses).

                // Inject synthetic Outbox — IMAP doesn't have one, but Outlook UX
                // expects it. FullPath="" tells SelectFolderAsync to skip IMAP fetch.
                var roots = ok.Value.ToList();
                roots.Add(new Folder
                {
                    Id = $"{account.Id}:outbox",
                    Name = "Outbox",
                    AccountId = account.Id,
                    FullPath = "",
                    Special = SpecialFolder.Outbox,
                });

                // Outlook-style ordering at the root: special folders in fixed order,
                // everything else alphabetical.
                var sorted = roots
                    .OrderBy(f => f.Special switch
                    {
                        SpecialFolder.Inbox   => 0,
                        SpecialFolder.Drafts  => 1,
                        SpecialFolder.Outbox  => 2,
                        SpecialFolder.Sent    => 3,
                        SpecialFolder.Archive => 4,
                        SpecialFolder.Junk    => 5,
                        SpecialFolder.Deleted => 6,
                        _                     => 100,
                    })
                    .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var f in sorted)
                {
                    f.AccountId = account.Id;
                    accountVm.Folders.Add(new FolderViewModel(f));
                }
                StatusMessage = $"{account.EmailAddress}: {ok.Value.Count} folders.";

                // Auto-select inbox only when this load was tagged as primary AND
                // nothing else is selected yet. Non-primary accounts no longer win
                // the race based on IMAP response speed.
                // Not while the Flagged view is open (it has no SelectedFolder
                // either) — a late folder load used to yank the user to INBOX.
                if (autoSelectInbox && SelectedFolder is null && !IsMarkedViewActive)
                {
                    var inbox = accountVm.Folders.FirstOrDefault(x => x.Model.Special == SpecialFolder.Inbox)
                              ?? accountVm.Folders.FirstOrDefault();
                    if (inbox is not null)
                    {
                        SelectFolderCommand.Execute(inbox);
                    }
                }
            });
        }
        else if (result is Result<System.Collections.Generic.List<Folder>>.Fail f)
        {
            SetAccountStatus(accountVm, AccountStatus.Error);
            StatusMessage = $"{account.EmailAddress}: {f.Error}";
            // The provider rejected the saved sign-in (token file removed): offer it again.
            if (accountVm.IsOAuth && !App.MailOAuth.HasSignIn(account.Id))
                accountVm.NeedsPassword = true;
        }
    }

    /// <summary>Reload accounts from the store. Called after the Settings dialog
    /// adds/removes accounts so the sidebar mirrors disk state.</summary>
    public void ReloadAccounts()
    {
        LoadAccounts();
    }

    /// <summary>
    /// Re-emit unread bindings on every folder in the tree. Called when the
    /// "Show Junk unread badge" setting changes so the sidebar chip on the
    /// Junk folder appears/disappears without an app restart.
    /// </summary>
    public void RefreshAllFolderBadges()
    {
        static void Walk(IEnumerable<FolderViewModel> folders)
        {
            foreach (var f in folders)
            {
                f.OnUnreadChanged();
                Walk(f.Children);
            }
        }
        foreach (var a in Accounts) Walk(a.Folders);
    }

    /// <summary>
    /// Bound to the "Search server for more results…" link in MailList.
    /// Runs an IMAP SEARCH (FromContains OR SubjectContains) against every
    /// selectable folder of the currently-viewed account (in an all-mail
    /// view: of its account, or of every account), then replaces Messages
    /// with the union of those hits. Clearing the search box
    /// reloads the original folder via OnSearchTextChanged.
    /// </summary>
    [RelayCommand]
    private async Task SearchServerAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchText) || !HasAccounts) return;
        var (folder, view) = (SelectedFolder, OpenView);
        if (folder is null && view is null)
        {
            StatusMessage = "Open a folder first, then search the server.";
            return;
        }
        // An all-mail view has no folder: search its account, or all of them (FIX-2026-12-30-002).
        var only = folder?.Model.AccountId ?? view?.Account?.Id;
        var scope = Accounts.Where(a => only is null || a.Model.Id == only).Select(a => a.Model).ToList();
        if (scope.Count == 0) return;

        var query = SearchText.Trim();
        var where = scope.Count == 1 ? scope[0].EmailAddress : "all accounts";
        bool Moved() => !ReferenceEquals(SelectedFolder, folder) || !ReferenceEquals(OpenView, view);
        IsBusy = true;
        StatusMessage = $"Searching {where} for \"{query}\"…";

        try
        {
            // §14: 200 per account; the newest 500 of them all are shown.
            var answers = await Task.WhenAll(scope.Select(async a => (Account: a,
                Res: _creds.Read(a.Id) is { } c
                    ? await _imap.SearchAccountAsync(a, c.Password, query, 200)
                    : Result.Fail<List<Message>>("no saved password on this PC"))));
            // Another folder or view was opened, or the words changed: these aren't wanted now.
            if (Moved()) return;
            if (SearchText.Trim() != query) { StatusMessage = ""; return; }

            var problems = string.Join(" ", answers.Where(x => !x.Res.IsOk)
                .Select(x => $"{x.Account.EmailAddress} couldn't be searched: {x.Res.AsError}"));
            if (answers.All(x => !x.Res.IsOk))
            {
                StatusMessage = $"Server search failed: {problems}";
                return;
            }
            var hits = answers.Select(x => x.Res).OfType<Result<List<Message>>.Ok>().SelectMany(ok => ok.Value);
            if (scope.Count > 1) hits = hits.OrderByDescending(m => m.SentAt ?? DateTimeOffset.MinValue).Take(500);
            Func<Message, MessageViewModel> row = view is null ? m => new MessageViewModel(m) : RowsFor(view);

            _serverSearchActive = true;
            _serverSearchProblem = problems;
            _flaggedLoading = false; // the view's own "Searching every folder…" is over
            Messages.Clear();
            foreach (var m in hits) Messages.Add(row(m));
            MarkGroupTransitions();
            StatusMessage = ((Messages.Count == 0
                ? $"No matches on the server for \"{query}\"."
                : $"Found {Messages.Count} on the server.") + " " + problems).TrimEnd();
        }
        finally { if (!Moved()) IsBusy = false; } // a newly opened folder owns IsBusy now
    }

    /// <summary>
    /// Deep-link target for a search result click — selects the account, loads
    /// the folder if needed, and selects the message by uid.
    /// </summary>
    public async Task NavigateToMessageAsync(string accountId, string folderPath, uint uid)
    {
        var accountVm = Accounts.FirstOrDefault(a => a.Model.Id == accountId);
        if (accountVm is null) return;

        var folderVm = FindFolder(accountVm.Folders, folderPath);
        if (folderVm is null) return;

        // Loading the folder also re-selects, so we want to land on a specific
        // message after it loads. Wait for the load, then look for the uid.
        await SelectFolderAsync(folderVm);
        var hit = Messages.FirstOrDefault(m => m.Model.Id == uid.ToString());
        if (hit is not null) await SelectMessageAsync(hit);
    }

    /// <summary>Called by AddAccountDialog after a new account has been persisted.</summary>
    public void OnAccountAdded(Account account)
    {
        if (!HasAccounts)
        {
            // First real account — wipe sample data
            Accounts.Clear();
            Messages.Clear();
            HasAccounts = true;
        }
        var vm = new AccountViewModel(account);
        Accounts.Add(vm);
        App.MarkedMail?.ScheduleRefresh(TimeSpan.FromSeconds(10));
        // Newly-added account during a session: auto-select its inbox iff nothing
        // else is selected. If the user already has another folder open, don't
        // yank them away.
        _ = LoadFoldersAsync(vm, autoSelectInbox: true);
    }

    /// <summary>
    /// Sidebar all-mail views: every unread / priority / flagged message in
    /// every folder of one account or all (with a saved password), newest
    /// first. Accounts are searched in parallel. Rows keep their own
    /// account/folder, so reading, (un)marking, moving and deleting work
    /// exactly as in a folder.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)] // a second click while the first still checks the server
    private async Task ShowMarkViewAsync(MarkViewModel? view)
    {
        if (view is null || !HasAccounts) return;
        var mark = view.Mark;

        // A folder load cancelled here returns without clearing IsBusy.
        _messageLoadCts?.Cancel();
        _olderCts?.Cancel();
        IsBusy = false;
        // The message that was open is no longer being looked at, so it isn't marked read later.
        CancelPendingMarkRead();
        if (SelectedFolder is not null) SelectedFolder.IsSelected = false;
        SelectedFolder = null;
        OpenView = view;
        _serverSearchActive = false;

        // Instant: paint the last known list (memory / marked-mail.json).
        var cache = App.MarkedMail;
        var hadCache = cache.HasData(mark, view.Account?.Id);
        _flaggedLoading = !hadCache;
        RenderMarkedFromCache(view, keepSelection: false);
        var label = view.Name;
        StatusMessage = hadCache
            ? $"{label}: {Messages.Count} messages · checking the server for changes…"
            : $"Finding {MarkNoun(mark)} messages in {view.Where}…";

        // Then confirm against the server in the background. Refreshed →
        // OnMarkedMailRefreshed re-renders if this view is still open.
        try { await cache.RefreshAsync(mark); }
        catch (Exception ex) { StatusMessage = $"Couldn't check {MarkNoun(mark)} messages: {ex.Message}"; }
    }

    /// <summary>
    /// Fill Messages from the marked-mail cache. keepSelection: a background
    /// refresh is replacing the list under the user — keep the open message
    /// (and its loaded body) and skip the rebuild entirely when nothing changed.
    /// </summary>
    private void RenderMarkedFromCache(MarkViewModel view, bool keepSelection)
    {
        var list = ReadyToShow(App.MarkedMail.Get(view.Mark, view.Account?.Id).ToList());
        _flaggedProblem = App.MarkedMail.Problems(view.Mark, view.Account?.Id);

        static string KeyOf(Message m) => $"{m.AccountId}|{m.FolderId}|{m.Id}|{m.Flagged}|{m.Priority}|{m.Unread}";
        if (keepSelection && list.Select(KeyOf).SequenceEqual(Messages.Select(v => KeyOf(v.Model))))
        {
            UpdateListEmptyState();
            return;
        }

        var sel = SelectedMessage?.Model;
        // Opening an email marks it read, which drops it from the unread list: keep the
        // one being read on screen until another is opened.
        bool Is(Message a, Message b) => a.AccountId == b.AccountId && a.FolderId == b.FolderId && a.Id == b.Id;
        var reading = keepSelection && view.Mark == MailMark.Unread && sel is { Unread: false }
            && !list.Any(m => Is(m, sel)) ? sel : null;
        var row = RowsFor(view);
        Messages.Clear();
        foreach (var m in list) Messages.Add(row(m));
        if (reading is not null) InsertByDate(row(reading));
        MarkGroupTransitions();

        if (keepSelection && sel is not null)
        {
            var again = Messages.FirstOrDefault(v => Is(v.Model, sel));
            if (again is not null)
            {
                again.Model.BodyHtml = sel.BodyHtml;
                again.Model.BodyPlain = sel.BodyPlain;
                again.OnBodyLoaded();
                again.IsSelected = true;
                SelectedMessage = again;
            }
            else SelectedMessage = null;
        }
        else
        {
            SelectedMessage = null;
            FolderLoaded?.Invoke(this, EventArgs.Empty);
            // Not in Unread: opening the first email would mark it read just for looking at the list.
            var first = view.Mark == MailMark.Unread ? null : Messages.FirstOrDefault();
            if (first is not null) _ = SelectMessageAsync(first);
        }
        UpdateListEmptyState();
    }

    /// <summary>Makes rows that name their folder (and account, when the view covers several).</summary>
    private Func<Message, MessageViewModel> RowsFor(MarkViewModel view)
    {
        var emails = Accounts.ToDictionary(a => a.Model.Id, a => a.EmailAddress);
        return m => new(m)
        {
            Origin = FolderLabel(m.FolderId)
                + (view.Account is null && emails.Count > 1 && emails.TryGetValue(m.AccountId, out var e) ? $" · {e}" : ""),
        };
    }

    /// <summary>Put the current counts on every all-mail view in the sidebar.</summary>
    private void UpdateMarkCounts()
    {
        if (App.MarkedMail is not { } cache) return;
        foreach (var v in AllMarkViews.Concat(Accounts.SelectMany(a => a.MarkViews)))
            v.Count = cache.Count(v.Mark, v.Account?.Id);
    }

    /// <summary>Background refresh finished (worker thread) → re-render if that view is open.</summary>
    private void OnMarkedMailRefreshed(MailMark mark)
    {
        if (OpenView is not { } view || view.Mark != mark) return;
        var firstLoad = _flaggedLoading;
        _flaggedLoading = false;
        if (_serverSearchActive) return; // the list holds search results; clearing the box reopens the view
        RenderMarkedFromCache(view, keepSelection: !firstLoad);
        var label = view.Name;
        StatusMessage = (Messages.Count == 0 ? $"No {MarkNoun(mark)} messages." : $"{label}: {Messages.Count} messages in {view.Where}.")
            + (_flaggedProblem.Length > 0 ? " " + _flaggedProblem : "");
    }

    /// <summary>
    /// "Unflag all" / "Clear all priority" over the current marked view.
    /// Asks first (the user's review flags are easy to lose), then clears
    /// the mark on the server in one connection per account. Rows stay in
    /// the list, shown unmarked, until the view is reloaded.
    /// </summary>
    [RelayCommand]
    private async Task ClearAllMarksAsync()
    {
        if (MarkedView is not { } mark || mark == MailMark.Unread) return;
        var targets = Messages.Where(m => mark == MailMark.Priority ? m.Priority : m.Flagged).ToList();
        if (targets.Count == 0) return;

        var what = mark == MailMark.Priority
            ? $"Clear priority from all {targets.Count} messages?"
            : $"Unflag all {targets.Count} messages?\n\nFlags are your review/follow-up list — this can't be undone in one step.";
        if (MessageBox.Show(Application.Current?.MainWindow!, what, ClearAllMarksLabel,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        // Optimistic: clear the icons now, put back any account that failed.
        foreach (var m in targets) SetMarkLocally(m, mark, false);
        int done = 0;
        var errors = new System.Collections.Generic.List<string>();
        foreach (var byAccount in targets.GroupBy(m => m.Model.AccountId))
        {
            var account = Accounts.FirstOrDefault(a => a.Model.Id == byAccount.Key)?.Model;
            var creds = account is null ? null : _creds.Read(account.Id);
            var items = byAccount
                .Where(m => uint.TryParse(m.Model.Id, out _))
                .Select(m => (m.Model.FolderId, uint.Parse(m.Model.Id)))
                .ToList();
            var res = account is null || creds is null
                ? Result.Fail<int>("no saved password")
                : await _imap.SetMarkBulkAsync(account, creds.Value.Password, items, mark, false);
            if (res is Result<int>.Ok ok) done += ok.Value;
            else
            {
                foreach (var m in byAccount) SetMarkLocally(m, mark, true);
                errors.Add($"{account?.EmailAddress ?? "account"}: {res.AsError}");
            }
        }
        StatusMessage = errors.Count == 0
            ? $"Cleared {MarkNoun(mark)} from {done} messages."
            : $"Cleared {done}; failed for {string.Join("; ", errors)}";
    }

    /// <summary>A folder link in the empty Unread list: show its row in the sidebar and open it.</summary>
    [RelayCommand]
    private async Task OpenUnreadFolderAsync(FolderViewModel? folder)
    {
        if (folder is null) return;
        folder.ExpandParents();
        await SelectFolderAsync(folder);
    }

    [RelayCommand]
    private async Task SelectFolderAsync(FolderViewModel? folder)
    {
        if (folder is null)
        {
            // The ribbon's Refresh passes SelectedFolder, which is null in
            // the all-mail views — reload that view instead.
            if (OpenView is { } open) await ShowMarkViewAsync(open);
            return;
        }
        if (IsMarkedViewActive)
        {
            OpenView = null;
            _flaggedLoadCts?.Cancel();
        }
        _serverSearchActive = false;
        if (SelectedFolder is not null) SelectedFolder.IsSelected = false;
        folder.IsSelected = true;
        SelectedFolder = folder;

        // Demo mode: don't hit a server
        if (!HasAccounts) return;

        // Synthetic folders (Outbox) — no IMAP path, just show empty.
        if (string.IsNullOrEmpty(folder.Model.FullPath))
        {
            Messages.Clear();
            SelectedMessage = null;
            StatusMessage = $"{folder.Name}: empty.";
            return;
        }

        var account = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;

        _messageLoadCts?.Cancel();
        _messageLoadCts = new CancellationTokenSource();
        var ct = _messageLoadCts.Token;

        IsBusy = true;
        StatusMessage = $"Loading {folder.Name}…";
        Messages.Clear();
        SelectedMessage = null;

        // Paint cached envelopes immediately so the list isn't blank during the
        // 0.5–3s IMAP round-trip. Mirrors the cached-folders paint in
        // LoadFoldersAsync. The live IMAP fetch below replaces these in place
        // when it returns; if IMAP fails, the user at least has the cached view
        // to work with.
        var cached = await App.MessageCache.GetEnvelopesAsync(account.Id, folder.Model.FullPath, 25, ct);
        if (!ct.IsCancellationRequested && cached is Result<System.Collections.Generic.List<Message>>.Ok cachedOk && cachedOk.Value.Count > 0)
        {
            foreach (var m in ReadyToShow(cachedOk.Value))
                Messages.Add(new MessageViewModel(m));
            MarkGroupTransitions();
            StatusMessage = $"{folder.Name}: {cachedOk.Value.Count} cached, refreshing…";
        }

        // No saved copy to show: most of the wait for 200 rows is their preview lines, so the
        // newest few come first. Only where the connection is kept; elsewhere it costs a sign-in.
        else if (!ct.IsCancellationRequested && ImapService.KeepsConnection(account)
            && await ListFolderAsync(account, creds.Value.Password, folder.Model.FullPath, ct, FirstLook)
                is Result<System.Collections.Generic.List<Message>>.Ok newest && !ct.IsCancellationRequested)
        {
            foreach (var m in ReadyToShow(newest.Value))
                Messages.Add(new MessageViewModel(m));
            MarkGroupTransitions();
            StatusMessage = $"{folder.Name}: newest {newest.Value.Count}, loading the rest…";
        }
        if (ct.IsCancellationRequested) return;

        var res = await ListFolderAsync(account, creds.Value.Password, folder.Model.FullPath, ct);
        if (ct.IsCancellationRequested) return;

        if (res is Result<System.Collections.Generic.List<Message>>.Ok ok)
        {
            // Replace cached envelopes with the fresh server state. Clear first
            // so we don't end up with duplicates from the cache pre-paint. An email opened
            // in the meantime stays open.
            var opened = SelectedMessage?.Model.Id;
            Messages.Clear();
            var ready = ReadyToShow(ok.Value);
            foreach (var m in ready)
                Messages.Add(new MessageViewModel(m));
            MarkGroupTransitions();
            CorrectBadge(folder, ok.Value);
            StatusMessage = $"{folder.Name}: {ready.Count} messages.";

            // Index for search — fire and forget, never block the UI on disk I/O.
            // Then drop cached rows this listing shows have left the folder
            // (moved/deleted here, by rules, or in another program). Fewer than
            // the 200 asked for = the whole folder.
            var listed = ok.Value;
            var folderPath = folder.Model.FullPath;
            _ = Task.Run(async () =>
            {
                await App.MessageCache.UpsertEnvelopesAsync(account.Id, account.EmailAddress, folderPath, listed);
                await App.MessageCache.PruneFolderAsync(account.Id, folderPath,
                    listed.Select(x => uint.TryParse(x.Id, out var u) ? u : 0u).Where(u => u > 0).ToList(),
                    complete: listed.Count < 200);
            });

            var reopen = Messages.FirstOrDefault(m => opened is not null && m.Model.Id == opened);
            var first = reopen ?? Messages.FirstOrDefault();
            if (first is not null)
                await SelectMessageAsync(first);

            StartBodyPrefetch(account, creds.Value.Password, folderPath, ready);

            // Signal the view that this was an explicit folder click so it
            // resets scroll to top. WPF's ScrollViewer doesn't auto-rewind
            // when the underlying ObservableCollection is rebuilt; without
            // this nudge the user could click a folder and land mid-list.
            if (reopen is null) FolderLoaded?.Invoke(this, EventArgs.Empty);
        }
        else if (res is Result<System.Collections.Generic.List<Message>>.Fail f)
        {
            StatusMessage = $"Failed to load {folder.Name}: {f.Error}";
        }
        IsBusy = false;
        if (ReferenceEquals(SelectedFolder, folder)) await LoadOlderMatchesAsync();
    }

    [RelayCommand]
    private async Task SelectMessageAsync(MessageViewModel? message)
    {
        if (message is null) return;
        foreach (var other in Messages)
            if (other.IsSelected && !ReferenceEquals(other, message)) other.IsSelected = false;
        if (SelectedMessage is not null && !ReferenceEquals(SelectedMessage, message))
            SelectedMessage.IsSelected = false;
        message.IsSelected = true;
        _selectionAnchor = message;
        SelectedMessage = message;
        await ShowInReadingPaneAsync(message);
    }

    // ─── Multi-select (P1-12) ─────────────────────────────────────────

    private MessageViewModel? _selectionAnchor;

    /// <summary>The rows selected in the list (one, or several after Ctrl/Shift+click or Ctrl+A).
    /// Only rows the filter pills and search box leave on screen count.</summary>
    public IReadOnlyList<MessageViewModel> SelectedMessages => VisibleMessages().Where(m => m.IsSelected).ToList();

    /// <summary>
    /// The rows on screen, in order. The pills and search hide rows through the
    /// default collection view, so Ctrl+A / Shift+click / Delete must never reach
    /// a hidden email.
    /// </summary>
    private List<MessageViewModel> VisibleMessages()
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(Messages);
        return view is null ? Messages.ToList() : view.Cast<MessageViewModel>().ToList();
    }

    /// <summary>A row click from the list. Plain click opens it; Ctrl / Shift build a selection.</summary>
    public async Task ClickMessageAsync(MessageViewModel message, bool ctrl, bool shift)
    {
        if (!ctrl && !shift)
        {
            await SelectMessageAsync(message);
            return;
        }
        var rows = VisibleMessages();
        foreach (var hidden in Messages.Except(rows)) hidden.IsSelected = false;
        int clicked = rows.IndexOf(message);
        if (clicked < 0) return;
        int anchor = _selectionAnchor is null ? -1 : rows.IndexOf(_selectionAnchor);
        var current = rows.Select((m, i) => (m, i)).Where(x => x.m.IsSelected).Select(x => x.i).ToList();

        var (selected, newAnchor) = GreatEmailApp.Core.Services.ListSelection.Click(
            current, anchor < 0 ? null : anchor, clicked, ctrl, shift);
        for (int i = 0; i < rows.Count; i++) rows[i].IsSelected = selected.Contains(i);
        _selectionAnchor = rows[newAnchor];
        StatusMessage = selected.Count > 1 ? $"{selected.Count} selected." : StatusMessage;

        if (message.IsSelected)
        {
            SelectedMessage = message;
            await ShowInReadingPaneAsync(message);
        }
        else if (ReferenceEquals(SelectedMessage, message))
        {
            SelectedMessage = rows.LastOrDefault(m => m.IsSelected);
        }
    }

    /// <summary>Ctrl+A: select every row in the list.</summary>
    public void SelectAllMessages()
    {
        var rows = VisibleMessages();
        if (rows.Count == 0) return;
        foreach (var m in Messages) m.IsSelected = rows.Contains(m);
        if (_selectionAnchor is null || !rows.Contains(_selectionAnchor)) _selectionAnchor = rows[0];
        if (SelectedMessage is null || !rows.Contains(SelectedMessage)) SelectedMessage = rows[0];
        StatusMessage = $"{rows.Count} selected.";
    }

    /// <summary>
    /// What a command acts on: the whole selection when <paramref name="m"/> is
    /// part of a multi-row selection, otherwise just that message.
    /// </summary>
    private List<MessageViewModel> TargetsFor(MessageViewModel? m)
    {
        m ??= SelectedMessage;
        if (m is null) return new();
        var sel = SelectedMessages.ToList();
        return sel.Count > 1 && sel.Contains(m) ? sel : new() { m };
    }

    /// <summary>
    /// Move several messages: one server connection per source folder (a
    /// Flagged/Priority view can mix folders and accounts). Exactly one of
    /// <paramref name="dstSpecial"/> / <paramref name="dstFolder"/> is set.
    /// </summary>
    private async Task MoveSelectionAsync(List<MessageViewModel> targets, SpecialFolder? dstSpecial,
        FolderViewModel? dstFolder, string doneText)
    {
        int firstIndex = targets.Select(t => Messages.IndexOf(t)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        int moved = 0;
        var errors = new List<string>();
        StatusMessage = $"Moving {targets.Count} emails…";

        foreach (var group in targets.GroupBy(t => (t.Model.AccountId, t.Model.FolderId)))
        {
            var account = Accounts.FirstOrDefault(a => a.Model.Id == group.Key.AccountId)?.Model;
            var creds = account is null ? null : _creds.Read(account.Id);
            if (account is null || creds is null) { errors.Add("no password stored"); continue; }
            if (dstFolder is not null && !string.IsNullOrEmpty(dstFolder.Model.AccountId)
                && dstFolder.Model.AccountId != account.Id)
            {
                errors.Add("can't move mail between accounts");
                continue;
            }
            var items = group.Select(m => (Vm: m, Uid: uint.TryParse(m.Model.Id, out var u) ? u : 0u))
                             .Where(x => x.Uid > 0).ToList();
            var res = await _imap.MoveManyAsync(account, creds.Value.Password, group.Key.FolderId,
                items.Select(x => x.Uid).ToList(), dstSpecial, dstFolder?.Model.FullPath);
            if (res is Result<(int Moved, string Destination)>.Ok)
            {
                foreach (var (vm, uid) in items)
                {
                    if (vm.Unread) UpdateFolderUnreadCount(vm.Model, -1);
                    Messages.Remove(vm);
                    _ = App.MessageCache.RemoveAsync(account.Id, vm.Model.FolderId, uid);
                    moved++;
                }
                if (dstFolder is not null)
                    NoteFiled(account.Id, dstFolder.Model.FullPath, items.Select(x => x.Vm.Model));
            }
            else errors.Add(res.AsError);
        }

        MarkGroupTransitions();
        var next = Messages.ElementAtOrDefault(firstIndex) ?? Messages.LastOrDefault();
        if (next is not null) await SelectMessageAsync(next);
        else SelectedMessage = null;
        StatusMessage = errors.Count == 0
            ? $"{doneText} {moved} emails."
            : $"{doneText} {moved} of {targets.Count} emails. Couldn't move the rest: {string.Join("; ", errors.Distinct())}";
    }

    /// <summary>
    /// Delete all (P1-18, Tami's ask): move every email in the folder, not just the
    /// 200 loaded, to Trash after a confirm. In Trash this is Empty Trash: the
    /// existing Empty folder, which deletes permanently and warns first.
    /// </summary>
    [RelayCommand]
    private async Task DeleteAllInFolderAsync(FolderViewModel? folder)
    {
        folder ??= SelectedFolder;
        if (folder is null || string.IsNullOrEmpty(folder.Model.FullPath)) return;
        if (folder.Model.Special == SpecialFolder.Deleted)
        {
            await EmptyFolderAsync(folder);
            return;
        }

        var account = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) { StatusMessage = $"No password stored for {account.EmailAddress}."; return; }

        int count = Math.Max(folder.Model.TotalCount,
            Messages.Count(m => m.Model.FolderId == folder.Model.FullPath));
        if (count == 0) { StatusMessage = $"{folder.Name} is already empty."; return; }
        var confirm = MessageBox.Show(
            $"Move all {count} email{(count == 1 ? "" : "s")} in \"{folder.Name}\" to Trash?\n\n" +
            "You can get them back from the Trash folder.",
            "Delete all", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (confirm != MessageBoxResult.OK) return;

        IsBusy = true;
        StatusMessage = $"{folder.Name}: moving everything to Trash…";
        try
        {
            var res = await _imap.MoveManyAsync(account, creds.Value.Password, folder.Model.FullPath,
                null, SpecialFolder.Deleted, null);
            if (res is Result<(int Moved, string Destination)>.Ok ok)
            {
                foreach (var m in Messages.Where(m => m.Model.FolderId == folder.Model.FullPath).ToList())
                    Messages.Remove(m);
                if (SelectedMessage is not null && !Messages.Contains(SelectedMessage)) SelectedMessage = null;
                _ = App.MessageCache.PruneFolderAsync(account.Id, folder.Model.FullPath,
                    Array.Empty<uint>(), complete: true);
                folder.Model.UnreadCount = 0;
                folder.Model.TotalCount = 0;
                folder.OnUnreadChanged();
                MarkGroupTransitions();
                UpdateListEmptyState();
                StatusMessage = $"Moved {ok.Value.Moved} email{(ok.Value.Moved == 1 ? "" : "s")} from {folder.Name} to Trash.";
                _ = RefreshFolderCountsAsync(account.Id, CancellationToken.None);
            }
            else
            {
                StatusMessage = $"Couldn't delete all: {res.AsError}";
            }
        }
        finally { IsBusy = false; }
    }

    /// <summary>Open a message in the reading pane: saved body or server fetch, then the mark-read timer.</summary>
    private async Task ShowInReadingPaneAsync(MessageViewModel message)
    {
        // Cancel any pending mark-as-read for the previously selected message,
        // then arm a new timer for THIS one.
        CancelPendingMarkRead();

        if (!HasAccounts) return;
        if (string.IsNullOrEmpty(message.Model.AccountId)) return;

        var account = Accounts.FirstOrDefault(a => a.Model.Id == message.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;

        if (!uint.TryParse(message.Model.Id, out var uid)) return;

        _bodyLoadCts?.Cancel();
        _bodyLoadCts = new CancellationTokenSource();
        var ct = _bodyLoadCts.Token;

        // Saved on this PC (opened before, or prefetched)? Show it at once (P1-17).
        var saved = await App.MessageCache.GetBodyAsync(account.Id, message.Model.FolderId, uid, ct);
        if (ct.IsCancellationRequested) return;
        if (saved is not null && saved.Matches(message.Model))
        {
            message.Model.BodyPlain = saved.PlainText;
            message.Model.BodyHtml = saved.Html;
            message.OnBodyLoaded();
            OnPropertyChanged(nameof(SelectedMessage));
            ArmMarkReadTimer(message);
            return;
        }

        message.BodyNotice = "Loading…";
        var res = await OpenBodyAsync(account, creds.Value.Password, message.Model, uid, ct);
        if (ct.IsCancellationRequested) return;
        message.BodyNotice = res switch
        {
            Result<(string PlainText, string Html)>.Ok => "",
            _ when MailRetry.IsGone(res) => "This email is no longer in this folder. It was moved or deleted. Press F5 to refresh the list.",
            _ => $"This email couldn't be opened: {res.AsError} Click it again to retry.",
        };

        if (res is Result<(string PlainText, string Html)>.Ok ok)
        {
            message.Model.BodyPlain = ok.Value.PlainText;
            message.Model.BodyHtml = ok.Value.Html;
            message.OnBodyLoaded();
            OnPropertyChanged(nameof(SelectedMessage));

            _ = App.MessageCache.SaveBodyAsync(account.Id, message.Model.FolderId, uid,
                message.Model.Subject, message.Model.SentAt, ok.Value.PlainText ?? "", ok.Value.Html ?? "");

            // Persist body text to the search cache so future searches can find on
            // body content (the poll-based indexer only writes envelopes).
            _ = App.MessageCache.UpsertBodyAsync(account.Id, message.Model.FolderId, uid,
                ok.Value.PlainText ?? "");
        }

        // Auto-mark-as-read after the configured delay (settings.MarkReadDelaySeconds).
        // -1 = never; 0 = immediately; otherwise wait N seconds and confirm we're
        // still on this same message before marking.
        ArmMarkReadTimer(message);
    }

    /// <summary>
    /// An email's body, tried twice. If the email has just left the folder because a rule
    /// here or on another PC filed it, it's opened from the folder that rule files it into.
    /// </summary>
    private async Task<Result<(string PlainText, string Html)>> OpenBodyAsync(
        Account account, string password, Message m, uint uid, CancellationToken ct)
    {
        Task<Result<(string PlainText, string Html)>> Fetch(string path, uint id) =>
            MailRetry.ReadAsync(t => _imap.FetchBodyAsync(account, password, path, id, t), ct);

        var res = await Fetch(m.FolderId, uid);
        if (MailRetry.IsGone(res) && App.RulesEngine?.FilesInto(m) is { } filed
            && await _imap.ListMessagesAsync(account, password, filed, ListLimit, ct) is Result<List<Message>>.Ok there)
        {
            var same = there.Value.FirstOrDefault(x => x.Subject == m.Subject && x.SentAt == m.SentAt
                && string.Equals(x.SenderEmail, m.SenderEmail, StringComparison.OrdinalIgnoreCase));
            if (same is not null && uint.TryParse(same.Id, out var id)) res = await Fetch(filed, id);
        }
        if (!ct.IsCancellationRequested && res.AsError is { } error)
            ActivityLog.Write("OPEN", $"{account.EmailAddress} {m.FolderId} uid {uid}: failed: {error}");
        return res;
    }

    /// <summary>
    /// Fetch and save the bodies of the newest emails in a folder in the
    /// background, so clicking one shows it at once (P1-17). Skips emails that
    /// already have a saved body; a new folder or refresh cancels the last run.
    /// Doesn't mark anything read.
    /// </summary>
    private void StartBodyPrefetch(Account account, string password, string folderPath,
        IReadOnlyList<Message> listed)
    {
        _prefetchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _prefetchCts = cts;
        var ct = cts.Token;
        var newest = listed
            .OrderByDescending(m => m.SentAt ?? DateTimeOffset.MinValue)
            .Take(PrefetchCount)
            .ToList();

        _ = Task.Run(async () =>
        {
            try
            {
                var have = await App.MessageCache.GetSavedBodyUidsAsync(account.Id, folderPath, ct);
                var todo = newest
                    .Select(m => (Msg: m, Uid: uint.TryParse(m.Id, out var u) ? u : 0u))
                    .Where(x => x.Uid > 0 && !have.Contains(x.Uid))
                    .ToList();
                if (todo.Count == 0 || ct.IsCancellationRequested) return;

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var res = await _imap.FetchBodiesAsync(account, password, folderPath,
                    todo.Select(x => x.Uid).ToList(), PrefetchMaxBytes, ct);
                if (res is not Result<Dictionary<uint, (string PlainText, string Html)>>.Ok ok) return;

                foreach (var (msg, uid) in todo)
                {
                    if (!ok.Value.TryGetValue(uid, out var body)) continue;
                    await App.MessageCache.SaveBodyAsync(account.Id, folderPath, uid,
                        msg.Subject, msg.SentAt, body.PlainText, body.Html);
                    await App.MessageCache.UpsertBodyAsync(account.Id, folderPath, uid, body.PlainText);
                }
                ActivityLog.Write("PREFETCH",
                    $"{account.EmailAddress} {folderPath}: {ok.Value.Count} of {todo.Count} bodies in {sw.ElapsedMilliseconds} ms");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { ActivityLog.Write("PREFETCH", $"failed: {ex.Message}"); }
        });
    }

    private void ArmMarkReadTimer(MessageViewModel message)
    {
        if (!message.Unread) return;
        var delay = App.Settings.MarkReadDelaySeconds;
        if (delay < 0) return;
        if (delay == 0) { _ = MarkAsReadAsync(message); return; }

        _markReadPending = message;
        _markReadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
        _markReadTimer.Tick += async (_, _) =>
        {
            _markReadTimer?.Stop();
            _markReadTimer = null;
            // Only mark if the user is still looking at this message.
            if (_markReadPending == message && SelectedMessage == message)
            {
                await MarkAsReadAsync(message);
            }
            _markReadPending = null;
        };
        _markReadTimer.Start();
    }

    private void CancelPendingMarkRead()
    {
        _markReadTimer?.Stop();
        _markReadTimer = null;
        _markReadPending = null;
    }

    private async Task MarkAsReadAsync(MessageViewModel message)
    {
        if (!message.Unread) return;
        await SetReadStateAsync(message, seen: true, silent: true);
    }

    private async Task SetReadStateAsync(MessageViewModel message, bool seen, bool silent)
    {
        var account = Accounts.FirstOrDefault(a => a.Model.Id == message.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;
        if (!uint.TryParse(message.Model.Id, out var uid)) return;

        var res = await _imap.SetSeenAsync(account, creds.Value.Password, message.Model.FolderId, uid, seen);
        if (res.IsOk)
        {
            message.Model.Unread = !seen;
            message.OnReadStateChanged();
            App.MarkedMail?.SetMarked(message.Model, MailMark.Unread, !seen);
            // Update the folder's unread count in the sidebar
            UpdateFolderUnreadCount(message.Model, seen ? -1 : +1);
        }
        else if (!silent)
        {
            StatusMessage = $"Failed: {res.AsError}";
        }
    }

    // By account too: every account has an INBOX, and the first one used to get
    // the change whichever account the message was in.
    private void UpdateFolderUnreadCount(Message message, int delta)
    {
        foreach (var acc in Accounts.Where(a => a.Model.Id == message.AccountId))
        {
            var match = FindFolder(acc.Folders, message.FolderId);
            if (match is not null)
            {
                match.Model.UnreadCount = Math.Max(0, match.Model.UnreadCount + delta);
                match.OnUnreadChanged();
                UpdateListEmptyState();
                return;
            }
        }
    }

    private static FolderViewModel? FindFolder(IEnumerable<FolderViewModel> folders, string path)
    {
        foreach (var f in folders)
        {
            if (f.Model.FullPath == path) return f;
            var inner = FindFolder(f.Children, path);
            if (inner is not null) return inner;
        }
        return null;
    }

    [RelayCommand(AllowConcurrentExecutions = true)] // rapid clicks on several rows must all register
    private async Task ToggleReadAsync(MessageViewModel? message)
    {
        var m = message ?? SelectedMessage;
        if (m is null) return;
        await SetReadStateAsync(m, seen: m.Unread, silent: false);
    }

    [RelayCommand(AllowConcurrentExecutions = true)] // rapid clicks on several rows must all register
    private async Task ToggleFlagAsync(MessageViewModel? message)
    {
        var m = message ?? SelectedMessage;
        if (m is null) return;
        var account = Accounts.FirstOrDefault(a => a.Model.Id == m.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;
        if (!uint.TryParse(m.Model.Id, out var uid)) return;
        await ToggleMarkAsync(m, account, creds.Value.Password, uid, MailMark.Flagged);
    }

    [RelayCommand(AllowConcurrentExecutions = true)] // rapid clicks on several rows must all register
    private async Task TogglePriorityAsync(MessageViewModel? message)
    {
        var m = message ?? SelectedMessage;
        if (m is null) return;
        var account = Accounts.FirstOrDefault(a => a.Model.Id == m.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;
        if (!uint.TryParse(m.Model.Id, out var uid)) return;
        await ToggleMarkAsync(m, account, creds.Value.Password, uid, MailMark.Priority);
    }

    /// <summary>
    /// Flip a mark instantly in the list, then tell the server (a fresh IMAP
    /// connection takes 1–2 s, which made the flag feel unresponsive). If the
    /// server refuses, the icon flips back and the status bar says why.
    /// </summary>
    private async Task ToggleMarkAsync(MessageViewModel m, Account account, string password, uint uid, MailMark mark)
    {
        var on = mark == MailMark.Priority ? !m.Priority : !m.Flagged;
        SetMarkLocally(m, mark, on);
        // Server writes run one at a time, in click order, so a quick
        // flag-unflag can't land on the server as unflag-flag.
        Result<bool> res;
        await _markGate.WaitAsync();
        try { res = await _imap.SetMarkAsync(account, password, m.Model.FolderId, uid, mark, on); }
        finally { _markGate.Release(); }
        if (!res.IsOk)
        {
            SetMarkLocally(m, mark, !on);
            StatusMessage = $"Couldn't {(on ? "set" : "clear")} {MarkNoun(mark)}: {res.AsError}";
        }
    }

    private readonly SemaphoreSlim _markGate = new(1, 1);

    private static void SetMarkLocally(MessageViewModel m, MailMark mark, bool on)
    {
        if (mark == MailMark.Priority) m.Model.Priority = on;
        else m.Model.Flagged = on;
        m.OnFlagStateChanged();
        App.MarkedMail?.SetMarked(m.Model, mark, on);
    }

    [RelayCommand]
    private Task ArchiveAsync(MessageViewModel? message)
        => MoveTargetsToSpecialAsync(message, SpecialFolder.Archive, "Archived");

    [RelayCommand]
    private Task DeleteAsync(MessageViewModel? message)
        => MoveTargetsToSpecialAsync(message, SpecialFolder.Deleted, "Deleted");

    [RelayCommand]
    private Task JunkAsync(MessageViewModel? message)
        => MoveTargetsToSpecialAsync(message, SpecialFolder.Junk, "Marked as junk");

    /// <summary>One message as before; a multi-row selection in one go (P1-12).</summary>
    private Task MoveTargetsToSpecialAsync(MessageViewModel? message, SpecialFolder dst, string verb)
    {
        var targets = TargetsFor(message);
        if (targets.Count <= 1) return MoveToSpecialAsync(targets.FirstOrDefault(), dst, verb);
        return MoveSelectionAsync(targets, dst, null, verb);
    }

    /// <summary>
    /// "Mark as spam": adds the sender to the spam filter's blocked list (so
    /// future mail from them is auto-classified) AND moves this message to
    /// Junk. Plain Junk only moves the message — the same sender keeps coming
    /// back. SenderEmail can be empty on a malformed envelope; in that case we
    /// just move the message and skip the block-list edit.
    /// </summary>
    [RelayCommand]
    private async Task MarkAsSpamAsync(MessageViewModel? message)
    {
        foreach (var t in TargetsFor(message)) await MarkAsSpamOneAsync(t);
    }

    private async Task MarkAsSpamOneAsync(MessageViewModel? m)
    {
        if (m is null) return;

        // Move first: if the server can't be reached the mail stays and the user
        // clicks again, which must not log and teach the same email twice.
        var sender = (m.SenderEmail ?? "").Trim();
        var verb = string.IsNullOrEmpty(sender) ? "Marked as spam." : $"Blocked {sender} and moved to Junk.";
        if (!await MoveToSpecialAsync(m, SpecialFolder.Junk, verb)) return;

        // Record the miss BEFORE learning from it, so the log shows what the
        // filter thought when it let this through (spam-review.jsonl).
        try
        {
            if (App.SpamFilterEngine is not null)
            {
                var acct = Accounts.FirstOrDefault(a => a.Model.Id == m.Model.AccountId)?.Model.EmailAddress ?? "";
                GreatEmailApp.Core.Spam.SpamReviewLog.Append(m.Model, acct, App.SpamFilterEngine.Explain(m.Model));
            }
        }
        catch { /* the log must never block marking spam */ }

        if (!string.IsNullOrEmpty(sender))
        {
            var cfg = App.SpamConfig.Load();
            if (!cfg.BlockedSenders.Any(s => s.Equals(sender, StringComparison.OrdinalIgnoreCase)))
            {
                cfg.BlockedSenders.Add(sender);
                App.SpamConfig.Save(cfg);
            }
        }

        // Teach the learning filter — catches the same campaign from new domains.
        App.SpamFilterEngine?.Learn(m.Model, isSpam: true);
    }

    /// <summary>
    /// "Not spam": trusts the sender (and lifts any existing block) so future
    /// mail lands in the inbox, then moves this message back to the Inbox.
    /// Inverse of <see cref="MarkAsSpamAsync"/>; intended for use from the Junk
    /// folder.
    /// </summary>
    [RelayCommand]
    private async Task NotSpamAsync(MessageViewModel? message)
    {
        foreach (var t in TargetsFor(message)) await NotSpamOneAsync(t);
    }

    private async Task NotSpamOneAsync(MessageViewModel? m)
    {
        if (m is null) return;

        var sender = (m.SenderEmail ?? "").Trim();
        if (!string.IsNullOrEmpty(sender))
        {
            var cfg = App.SpamConfig.Load();
            var changed = false;
            if (!cfg.TrustedSenders.Any(s => s.Equals(sender, StringComparison.OrdinalIgnoreCase)))
            {
                cfg.TrustedSenders.Add(sender);
                changed = true;
            }
            if (cfg.BlockedSenders.RemoveAll(s => s.Equals(sender, StringComparison.OrdinalIgnoreCase)) > 0)
                changed = true;
            if (changed) App.SpamConfig.Save(cfg);
        }

        // Teach the learning filter this was a false alarm.
        App.SpamFilterEngine?.Learn(m.Model, isSpam: false);

        var verb = string.IsNullOrEmpty(sender) ? "Moved to Inbox." : $"Trusted {sender} and moved to Inbox.";
        await MoveToSpecialAsync(m, SpecialFolder.Inbox, verb);
    }

    /// <summary>
    /// F5 / Send-Receive: force an immediate poll of all accounts instead of
    /// waiting for the timer. Polling always runs in the background (memory:
    /// "app open implies polling on"); this just triggers a cycle now.
    /// </summary>
    /// <summary>
    /// Refresh everything (owner, 2026-12-21: "a refresh or sync button ... so we
    /// can manually refresh and or pull data from the accounts"): new mail on
    /// every account, every account's folder list and counts (folders made or
    /// removed in Outlook / on the phone too), the open folder, and the cloud
    /// copy of rules and settings. Home tab button and F5.
    /// </summary>
    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        if (Calendar.IsOpen) Calendar.RefreshCommand.Execute(null);
        var problems = new List<string>();
        try
        {
            StatusMessage = "Refreshing: checking for new mail…";
            try { if (App.MailPoller is not null) await App.MailPoller.PollOnceAsync(); }
            catch (Exception ex) { problems.Add($"new mail: {ex.Message}"); }

            StatusMessage = "Refreshing: folders…";
            await Task.WhenAll(Accounts.ToList().Select(a => LoadFoldersAsync(a)));
            // LoadFoldersAsync rebuilds the tree: put the open folder back.
            if (SelectedFolder is { } open)
            {
                var again = Accounts.FirstOrDefault(a => a.Model.Id == open.Model.AccountId)?.Folders
                    .SelectMany(Flatten).FirstOrDefault(f => f.Model.FullPath == open.Model.FullPath);
                if (again is not null && !ReferenceEquals(again, open)) { again.IsSelected = true; SelectedFolder = again; }
            }

            StatusMessage = "Refreshing: this folder…";
            if (await RefreshCurrentFolderAsync() is { } problem) problems.Add($"{SelectedFolder?.Name}: {problem}");

            if (App.Auth?.IsSignedIn == true && App.SyncCoordinator is not null)
            {
                StatusMessage = "Refreshing: rules and settings…";
                try { await App.SyncCoordinator.PullNowAsync(); }
                catch (Exception ex) { problems.Add($"cloud sync: {ex.Message}"); }
            }
            StatusMessage = problems.Count == 0
                ? $"Refreshed at {DateTime.Now:h:mm tt}: new mail, folders and rules are up to date."
                : $"Refreshed with problems: {string.Join("; ", problems)}";
        }
        finally { IsRefreshing = false; }

        static IEnumerable<FolderViewModel> Flatten(FolderViewModel f) => new[] { f }.Concat(f.Children.SelectMany(Flatten));
    }

    [ObservableProperty] private bool isRefreshing;

    [RelayCommand]
    private async Task SendReceiveAsync()
    {
        if (App.MailPoller is null) return;
        StatusMessage = "Checking for new mail…";
        try
        {
            await App.MailPoller.PollOnceAsync();
            StatusMessage = "Send/Receive complete.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Send/Receive failed: {ex.Message}";
        }
    }

    /// <summary>True when the server moved it.</summary>
    private async Task<bool> MoveToSpecialAsync(MessageViewModel? m, SpecialFolder dst, string verb)
    {
        if (m is null) return false;
        var account = Accounts.FirstOrDefault(a => a.Model.Id == m.Model.AccountId)?.Model;
        if (account is null) return false;
        var creds = _creds.Read(account.Id);
        if (creds is null) return false;
        if (!uint.TryParse(m.Model.Id, out var uid)) return false;

        StatusMessage = $"Moving to {dst}…";
        var res = await _imap.MoveToSpecialAsync(account, creds.Value.Password, m.Model.FolderId, uid, dst);
        if (res is Result<string>.Ok)
        {
            // Optimistic UI: drop the message from the current list.
            if (m.Unread) UpdateFolderUnreadCount(m.Model, -1);
            Messages.Remove(m);
            // ...and from the cache, so the folder's instant pre-paint and
            // search stop showing it where it no longer is.
            _ = App.MessageCache.RemoveAsync(account.Id, m.Model.FolderId, uid);
            if (SelectedMessage == m) SelectedMessage = Messages.FirstOrDefault();
            MarkGroupTransitions();
            StatusMessage = verb;
            return true;
        }
        else if (res is Result<string>.Fail f)
        {
            StatusMessage = $"Not moved, still in this folder: \"{m.Subject}\". {f.Error}";
            ActivityLog.Write("MOVE", $"{account.EmailAddress} {m.Model.FolderId} uid {uid} to {dst}: FAILED {f.Error}");
        }
        return false;
    }

    [RelayCommand]
    private async Task MoveToFolderAsync((MessageViewModel msg, FolderViewModel folder) p)
    {
        var (m, f) = p;
        if (m is null || f is null || string.IsNullOrEmpty(f.Model.FullPath)) return;
        var targets = TargetsFor(m).Where(t => t.Model.FolderId != f.Model.FullPath).ToList();
        if (targets.Count > 1)
        {
            await MoveSelectionAsync(targets, null, f, $"Moved to {f.Name}:");
            return;
        }
        var account = Accounts.FirstOrDefault(a => a.Model.Id == m.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;
        if (!uint.TryParse(m.Model.Id, out var uid)) return;
        if (m.Model.FolderId == f.Model.FullPath) return;
        // Drag-and-drop can reach any account's folder: a same-named path in the
        // wrong account would be a silent wrong move. IMAP can't move across accounts.
        if (!string.IsNullOrEmpty(f.Model.AccountId) && f.Model.AccountId != m.Model.AccountId)
        {
            StatusMessage = "Can't move mail between accounts.";
            return;
        }

        StatusMessage = $"Moving to {f.Name}…";
        var res = await _imap.MoveToFolderAsync(account, creds.Value.Password,
            m.Model.FolderId, uid, f.Model.FullPath);
        if (res.IsOk)
        {
            if (m.Unread) UpdateFolderUnreadCount(m.Model, -1);
            Messages.Remove(m);
            _ = App.MessageCache.RemoveAsync(account.Id, m.Model.FolderId, uid);
            if (SelectedMessage == m) SelectedMessage = Messages.FirstOrDefault();
            MarkGroupTransitions();
            StatusMessage = $"Moved to {f.Name}.";
            NoteFiled(account.Id, f.Model.FullPath, new[] { m.Model });
        }
        else
        {
            StatusMessage = $"Couldn't move: {res.AsError}";
        }
    }

    // --------------------------------------------------------------------- //
    // Learn as you go (P2-1h)
    // --------------------------------------------------------------------- //

    private static string FolderLabel(string path)
    {
        if (path.Equals("INBOX", StringComparison.OrdinalIgnoreCase)) return "Inbox";
        var p = path.StartsWith("INBOX.", StringComparison.OrdinalIgnoreCase) || path.StartsWith("INBOX/", StringComparison.OrdinalIgnoreCase)
            ? path[6..] : path;
        return p.Replace(".", " › ").Replace("/", " › ");
    }

    /// <summary>Count a successful move into a folder; may raise the offer banner.</summary>
    private void NoteFiled(string accountId, string folderPath, IEnumerable<Message> moved)
    {
        try
        {
            var own = Accounts.Select(a => GreatEmailApp.Core.Rules.FolderRuleBook.DomainOf(a.Model.EmailAddress))
                .Where(d => d.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var offer = _filing.NoteFiled(accountId, folderPath,
                moved.Select(m => (m.Sender ?? "", m.SenderEmail ?? "")), App.Rules.LoadAll(), own);
            if (offer is not null) FilingOffer = offer;
        }
        catch { /* learning must never break a move */ }
    }

    [RelayCommand]
    private void AcceptFilingOffer()
    {
        if (FilingOffer is not { } o) return;
        var all = App.Rules.LoadAll().ToList();
        GreatEmailApp.Core.Rules.FolderRuleBook.AddSenders(all, o.AccountId, o.FolderPath, new[] { o.Entry });
        App.Rules.Save(all);
        _filing.Reset(o);
        FilingOffer = null;
        var rule = GreatEmailApp.Core.Rules.FolderRuleBook.RuleHolding(all, o.AccountId, o.FolderPath, o.Entry);
        StatusMessage = $"New mail from {o.Entry} will be filed in {FolderLabel(o.FolderPath)}.";
        // Owner (2026-12-21): offer to file the mail already there too, or he
        // has to find the rule and run it by hand.
        if (rule is not null) FilingApply = new FilingApplyOffer(o.AccountId, rule.Id, o.Entry, o.FolderPath);
    }

    /// <summary>"Also file the emails you already have?" after Yes, always.</summary>
    public sealed record FilingApplyOffer(string AccountId, string RuleId, string Entry, string FolderPath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilingApply), nameof(FilingApplyText))]
    private FilingApplyOffer? filingApply;
    public bool HasFilingApply => FilingApply is not null;
    public string FilingApplyText => FilingApply is { } a
        ? $"Rule added. Also move the emails from {a.Entry} you already have into {FolderLabel(a.FolderPath)}?"
        : "";

    [RelayCommand]
    private Task ApplyFilingToInbox() => ApplyFilingAsync(wholeAccount: false);

    [RelayCommand]
    private Task ApplyFilingToAccount() => ApplyFilingAsync(wholeAccount: true);

    [RelayCommand]
    private void SkipFilingApply() => FilingApply = null;

    /// <summary>Run just the new/updated folder rule on the Inbox, or on every
    /// folder of the account that has this sender's mail (Sent, Drafts, Trash,
    /// spam, Archive and the destination itself skipped).</summary>
    private async Task ApplyFilingAsync(bool wholeAccount)
    {
        if (FilingApply is not { } a) return;
        FilingApply = null;
        var account = Accounts.FirstOrDefault(x => x.Model.Id == a.AccountId)?.Model;
        if (account is null || _creds.Read(account.Id) is not { } creds) { StatusMessage = "No password saved for this account."; return; }

        StatusMessage = wholeAccount
            ? $"Finding emails from {a.Entry} in every folder…"
            : $"Filing emails from {a.Entry} from the Inbox…";
        var byFolder = new Dictionary<string, List<Message>>(StringComparer.OrdinalIgnoreCase);
        if (wholeAccount)
        {
            if (await _imap.SearchAccountAsync(account, creds.Password, a.Entry, 2000) is Result<List<Message>>.Ok found)
                foreach (var g in found.Value
                             .Where(m => !string.Equals(m.FolderId, a.FolderPath, StringComparison.OrdinalIgnoreCase))
                             .Where(m => string.Equals(m.FolderId, "INBOX", StringComparison.OrdinalIgnoreCase)
                                         || !GreatEmailApp.Core.Rules.FolderRuleLearner.IsNonFilingFolder(m.FolderId))
                             .GroupBy(m => m.FolderId, StringComparer.OrdinalIgnoreCase))
                    byFolder[g.Key] = g.ToList();
        }
        else if (await _imap.ListMessagesAsync(account, creds.Password, "INBOX", 500) is Result<List<Message>>.Ok inbox)
            byFolder["INBOX"] = inbox.Value;

        int moved = 0;
        var errors = new List<string>();
        foreach (var (folder, msgs) in byFolder)
        {
            var res = await App.RulesEngine.ApplyAsync(account, folder, msgs, CancellationToken.None,
                ruleFilter: r => r.Id == a.RuleId);
            if (res is Result<GreatEmailApp.Core.Rules.RuleApplyResult>.Ok ok)
            {
                moved += ok.Value.Matched;
                errors.AddRange(ok.Value.Errors);
                DropMovedRows(account.Id, folder, ok.Value.MovedIds);
            }
            else errors.Add(res.AsError ?? "failed");
        }
        StatusMessage = $"Moved {moved} email(s) from {a.Entry} into {FolderLabel(a.FolderPath)}"
                        + (wholeAccount ? $" from {byFolder.Count(kv => kv.Value.Count > 0)} folder(s)." : " from the Inbox.")
                        + (errors.Count > 0 ? $" Problems: {string.Join("; ", errors.Distinct().Take(3))}" : "");
        _ = RefreshFolderCountsAsync(account.Id, CancellationToken.None);
        if (SelectedFolder is not null) await RefreshCurrentFolderAsync();
    }

    /// <summary>
    /// A rule just moved these out of the folder: take them off the list now, as a move
    /// by hand does. They stayed until the next refresh (FIX-2026-12-30-003).
    /// </summary>
    private void DropMovedRows(string accountId, string folderPath, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return;
        foreach (var m in Messages.Where(m => m.Model.AccountId == accountId && ids.Contains(m.Model.Id)
                     && string.Equals(m.Model.FolderId, folderPath, StringComparison.OrdinalIgnoreCase)).ToList())
            Messages.Remove(m);
        foreach (var id in ids)
            if (uint.TryParse(id, out var uid)) _ = App.MessageCache?.RemoveAsync(accountId, folderPath, uid);
        if (SelectedMessage is not null && !Messages.Contains(SelectedMessage)) SelectedMessage = null;
        MarkGroupTransitions();
    }

    [RelayCommand]
    private void NotNowFilingOffer()
    {
        if (FilingOffer is { } o) _filing.Reset(o);
        FilingOffer = null;
    }

    [RelayCommand]
    private void NeverFilingOffer()
    {
        if (FilingOffer is { } o) _filing.Never(o);
        FilingOffer = null;
    }

    [RelayCommand]
    private async Task MarkFolderReadAsync(FolderViewModel? folder)
    {
        if (folder is null || string.IsNullOrEmpty(folder.Model.FullPath)) return;
        var subfolders = folder.UnreadSubfolders().ToList();
        if (folder.UnreadCount == 0 && subfolders.Count == 0)
        {
            StatusMessage = $"{folder.Name}: nothing unread.";
            return;
        }

        // 2026-12-04: one server command for the whole folder (SEARCH UNSEEN +
        // STORE \Seen) — was one connection per loaded message, which was slow
        // and skipped anything past the 200 loaded.
        var account = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId)?.Model;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null) return;

        var targets = new List<FolderViewModel>();
        if (folder.UnreadCount > 0) targets.Add(folder);
        if (subfolders.Count > 0)
        {
            // The badge counts subfolders too (FIX-2027-01-01-002). Their mail isn't on
            // screen, so say which folders it is in before marking it.
            const int shown = 12;
            var names = string.Join("\n", subfolders.Take(shown).Select(f => "•  " + f.UnreadLinkText))
                + (subfolders.Count > shown ? $"\n•  and {subfolders.Count - shown} more" : "");
            bool own = targets.Count > 0;
            var answer = MessageBox.Show(
                (own ? $"Also mark the unread mail in these subfolders of \"{folder.Name}\" as read?\n\n{names}\n\nNo marks only \"{folder.Name}\" itself."
                     : $"The unread mail is in these subfolders of \"{folder.Name}\". Mark it all as read?\n\n{names}"),
                "Mark all as read", own ? MessageBoxButton.YesNoCancel : MessageBoxButton.OKCancel,
                MessageBoxImage.Question, MessageBoxResult.Cancel);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer != MessageBoxResult.No) targets.AddRange(subfolders);
        }

        StatusMessage = $"{folder.Name}: marking all as read…";
        int marked = 0;
        foreach (var target in targets)
        {
            var path = target.Model.FullPath;
            var res = await _imap.MarkAllSeenAsync(account, creds.Value.Password, path);
            if (res is not Result<int>.Ok ok)
            {
                StatusMessage = $"Couldn't mark {target.Name} read: {res.AsError}";
                return;
            }
            marked += ok.Value;
            foreach (var m in Messages.Where(m => m.Unread && m.Model.AccountId == account.Id && m.Model.FolderId == path).ToList())
            {
                m.Model.Unread = false;
                m.OnReadStateChanged();
            }
            target.Model.UnreadCount = 0;
            target.OnUnreadChanged();
            App.MarkedMail?.FolderRead(account.Id, path);
        }
        StatusMessage = $"{folder.Name}: {marked} message(s) marked read.";
    }

    [RelayCommand]
    private void CreateRuleFromMessage(MessageViewModel? message)
    {
        if (message is null) return;
        var msg = message.Model;

        // Quick pop-up first (P2-1i): sender / domain / subject → move, priority,
        // flag, mark read, Trash. Its "Full rule editor…" button falls through
        // to the editor below.
        var account = Accounts.FirstOrDefault(a => a.Model.Id == msg.AccountId);
        if (account is not null)
        {
            var paths = new List<string>();
            CollectFolderPaths(account.Folders, paths);
            var quick = new GreatEmailApp.Views.Dialogs.QuickRuleDialog(msg, account.Model, paths)
            {
                Owner = Application.Current.MainWindow,
            };
            if (quick.ShowDialog() == true)
            {
                StatusMessage = quick.Summary;
                DropMovedRows(account.Model.Id, "INBOX", quick.MovedFromInbox);
                _ = RefreshFolderCountsAsync(account.Model.Id, CancellationToken.None);
                return;
            }
            if (!quick.WantsFullEditor) return;
        }

        // Prefer matching on the sender domain — covers every email from
        // mobilesentrix.com, not just the specific autoresponder address.
        var fromValue = msg.SenderEmail;
        var atIdx = fromValue.IndexOf('@');
        if (atIdx > 0 && atIdx < fromValue.Length - 1)
            fromValue = fromValue[(atIdx + 1)..];        // domain only
        else if (string.IsNullOrEmpty(fromValue))
            fromValue = msg.Sender ?? "";                // fallback to display name

        // Suggested rule name: prefer the display name, fall back to the domain.
        var ruleName = string.IsNullOrWhiteSpace(msg.Sender) ? fromValue : msg.Sender;

        // Suggested folder name: TitleCase of the domain root, e.g. mobilesentrix → Mobilesentrix.
        // The user can rename in the editor — this is just a starting point.
        var domainRoot = fromValue.Split('.').FirstOrDefault() ?? fromValue;
        var folderSuggestion = string.IsNullOrEmpty(domainRoot)
            ? ""
            : char.ToUpper(domainRoot[0]) + domainRoot[1..];

        var seed = new MailRule
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = ruleName,
            IsEnabled = true,
            AccountId = string.IsNullOrEmpty(msg.AccountId) ? null : msg.AccountId,
            Match = RuleMatch.All,
            Conditions = new List<RuleCondition>
            {
                new() { Field = RuleField.From, Op = RuleOp.Contains, Value = fromValue },
            },
            Actions = new List<RuleActionItem>
            {
                new() { Type = RuleAction.MoveToFolder, Value = folderSuggestion },
            },
        };

        // Build the per-account folder dictionary (same pattern Settings dialog
        // uses) so the editor's folder picker shows real choices.
        var foldersByAccount = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var avm in Accounts)
        {
            var paths = new List<string>();
            CollectFolderPaths(avm.Folders, paths);
            foldersByAccount[avm.Model.Id] = paths;
        }

        var dlg = new GreatEmailApp.Views.Dialogs.RuleEditorDialog(seed, App.Accounts.LoadAll().ToList(), foldersByAccount)
        {
            Owner = Application.Current.MainWindow,
        };
        if (dlg.ShowDialog() == true)
        {
            var rules = App.Rules.LoadAll().ToList();
            rules.Add(dlg.Result);
            App.Rules.Save(rules);
            StatusMessage = $"Rule '{dlg.Result.Name}' created.";
        }
    }

    private static void CollectFolderPaths(
        ObservableCollection<FolderViewModel> folders, List<string> sink)
    {
        foreach (var f in folders)
        {
            if (!string.IsNullOrEmpty(f.Model.FullPath)) sink.Add(f.Model.FullPath);
            CollectFolderPaths(f.Children, sink);
        }
    }

    // ─── Folder CRUD ──────────────────────────────────────────────────
    // All four commands share the same shape: prompt/confirm → IMAP call →
    // reload the account's folder tree via LoadFoldersAsync so the sidebar
    // mirrors server state. Special folders (Inbox/Sent/Drafts/Junk/Trash/
    // Archive) are protected from Rename/Delete to avoid breaking the
    // \Special-Use semantics other parts of the app rely on.

    [RelayCommand]
    private async Task NewSubfolderAsync(FolderViewModel? parent)
    {
        if (parent is null) return;
        var accountVm = Accounts.FirstOrDefault(a => a.Model.Id == parent.Model.AccountId);
        if (accountVm is null) return;

        var dlg = new Views.Dialogs.FolderNameDialog(
            titleText: "New subfolder",
            helpText: $"Create a new folder inside \"{parent.Name}\".")
        {
            Owner = Application.Current?.MainWindow,
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Name)) return;

        await RunFolderOpAsync(accountVm, $"Creating \"{dlg.Name}\"…",
            async (account, password, ct) =>
            {
                var r = await _imap.CreateFolderAsync(account, password, parent.Model.FullPath, dlg.Name, ct);
                return r is Result<string>.Ok ok
                    ? (true, $"Created \"{ok.Value}\".")
                    : (false, $"Create failed: {((Result<string>.Fail)r).Error}");
            });
    }

    /// <summary>Create a top-level folder under the account's root namespace.
    /// Invoked from the account-header context menu in the sidebar.</summary>
    [RelayCommand]
    private async Task NewTopLevelFolderAsync(AccountViewModel? accountVm)
    {
        if (accountVm is null) return;

        var dlg = new Views.Dialogs.FolderNameDialog(
            titleText: "New folder",
            helpText: $"Create a new top-level folder in {accountVm.EmailAddress}.")
        {
            Owner = Application.Current?.MainWindow,
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Name)) return;

        await RunFolderOpAsync(accountVm, $"Creating \"{dlg.Name}\"…",
            async (account, password, ct) =>
            {
                var r = await _imap.CreateFolderAsync(account, password, parentFullPath: "", dlg.Name, ct);
                return r is Result<string>.Ok ok
                    ? (true, $"Created \"{ok.Value}\".")
                    : (false, $"Create failed: {((Result<string>.Fail)r).Error}");
            });
    }

    [RelayCommand]
    private async Task RenameFolderAsync(FolderViewModel? folder)
    {
        if (folder is null) return;
        if (folder.Model.Special != SpecialFolder.None)
        {
            MessageBox.Show($"Can't rename the {folder.Name} folder — it's a special-use folder.",
                "Rename folder", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var accountVm = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId);
        if (accountVm is null) return;

        var dlg = new Views.Dialogs.FolderNameDialog(
            titleText: "Rename folder",
            helpText: $"Enter a new name for \"{folder.Name}\".",
            initialName: folder.Name)
        {
            Owner = Application.Current?.MainWindow,
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Name)) return;
        if (string.Equals(dlg.Name, folder.Name, StringComparison.Ordinal)) return;

        var wasSelected = SelectedFolder == folder;
        await RunFolderOpAsync(accountVm, $"Renaming to \"{dlg.Name}\"…",
            async (account, password, ct) =>
            {
                var r = await _imap.RenameFolderAsync(account, password, folder.Model.FullPath, dlg.Name, ct);
                return r is Result<string>.Ok ok
                    ? (true, $"Renamed to \"{ok.Value}\".")
                    : (false, $"Rename failed: {((Result<string>.Fail)r).Error}");
            });

        // The selected-folder reference points at the old VM, which we just
        // rebuilt. Clear to a safe state — the user can click the renamed
        // folder in the refreshed tree.
        if (wasSelected)
        {
            SelectedFolder = null;
            Messages.Clear();
            SelectedMessage = null;
        }
    }

    [RelayCommand]
    private async Task DeleteFolderAsync(FolderViewModel? folder)
    {
        if (folder is null) return;
        if (folder.Model.Special != SpecialFolder.None)
        {
            MessageBox.Show($"Can't delete the {folder.Name} folder — it's a special-use folder.",
                "Delete folder", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var accountVm = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId);
        if (accountVm is null) return;

        var confirm = MessageBox.Show(
            $"Delete the folder \"{folder.Name}\"?\n\n" +
            "This removes the folder from the server. Messages it contains will be deleted. " +
            "This cannot be undone.",
            "Delete folder", MessageBoxButton.OKCancel, MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (confirm != MessageBoxResult.OK) return;

        var wasSelected = SelectedFolder == folder;
        await RunFolderOpAsync(accountVm, $"Deleting \"{folder.Name}\"…",
            async (account, password, ct) =>
            {
                var r = await _imap.DeleteFolderAsync(account, password, folder.Model.FullPath, ct);
                return r is Result<bool>.Ok
                    ? (true, $"Deleted \"{folder.Name}\".")
                    : (false, $"Delete failed: {((Result<bool>.Fail)r).Error}");
            });

        if (wasSelected)
        {
            SelectedFolder = null;
            Messages.Clear();
            SelectedMessage = null;
        }
    }

    [RelayCommand]
    private async Task EmptyFolderAsync(FolderViewModel? folder)
    {
        if (folder is null) return;
        var accountVm = Accounts.FirstOrDefault(a => a.Model.Id == folder.Model.AccountId);
        if (accountVm is null) return;

        // Empty Trash also removes the folders inside Trash (owner, 2026-12-21).
        // Other folders keep their subfolders: emptying "Vendors" must not
        // delete "Vendors › Valor".
        var isTrash = folder.Model.Special == SpecialFolder.Deleted;
        var nested = new List<FolderViewModel>();
        if (isTrash) CollectDescendants(folder, nested);
        var folderLine = nested.Count == 0 ? "" :
            $"\n\nAlso deleted, with everything in them: {(nested.Count == 1 ? "the folder" : $"its {nested.Count} folders")} " +
            string.Join(", ", nested.Select(f => f.Model.TotalCount > 0 ? $"{f.Name} ({f.Model.TotalCount} emails)" : f.Name)) + ".";

        var confirm = MessageBox.Show(
            $"Permanently delete every message in \"{folder.Name}\"?{folderLine}\n\n" +
            "This empties the folder on the server. This cannot be undone.",
            isTrash ? "Empty Trash" : "Empty folder", MessageBoxButton.OKCancel, MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (confirm != MessageBoxResult.OK) return;

        var wasSelected = SelectedFolder == folder || nested.Contains(SelectedFolder!);
        await RunFolderOpAsync(accountVm, $"Emptying \"{folder.Name}\"…",
            async (account, password, ct) =>
            {
                var r = await _imap.EmptyFolderAsync(account, password, folder.Model.FullPath, ct,
                    deleteSubfolders: isTrash);
                if (r is Result<int>.Ok)
                {
                    foreach (var path in nested.Select(f => f.Model.FullPath).Append(folder.Model.FullPath))
                        _ = App.MessageCache.PruneFolderAsync(account.Id, path, Array.Empty<uint>(), complete: true);
                    // Show it now: the folder reload after this takes several
                    // seconds, and a leftover ▸ looked like nothing happened.
                    if (isTrash) folder.ClearChildren();
                    else { folder.Model.UnreadCount = 0; folder.Model.TotalCount = 0; folder.OnUnreadChanged(); }
                }
                return r is Result<int>.Ok ok
                    ? (true, $"Emptied \"{folder.Name}\" ({ok.Value} message(s) removed" +
                             (nested.Count > 0 ? $", {nested.Count} folder(s) deleted)." : ")."))
                    : (false, $"Empty failed: {((Result<int>.Fail)r).Error}");
            });

        if (wasSelected)
        {
            // Refresh the message list for this folder — empty now.
            Messages.Clear();
            SelectedMessage = null;
        }
    }

    private static void CollectDescendants(FolderViewModel f, List<FolderViewModel> sink)
    {
        foreach (var c in f.Children) { sink.Add(c); CollectDescendants(c, sink); }
    }

    /// <summary>Shared scaffolding for folder CRUD: pulls creds, runs the op,
    /// surfaces the result on StatusMessage, then reloads the folder tree so
    /// the sidebar reflects server state. <paramref name="op"/> returns
    /// (success, statusMessage).</summary>
    private async Task RunFolderOpAsync(
        AccountViewModel accountVm,
        string busyMessage,
        Func<Account, string, CancellationToken, Task<(bool ok, string status)>> op)
    {
        var account = accountVm.Model;
        var creds = _creds.Read(account.Id);
        if (creds is null)
        {
            StatusMessage = $"No password stored for {account.EmailAddress}.";
            return;
        }

        IsBusy = true;
        StatusMessage = busyMessage;
        try
        {
            var (_, status) = await op(account, creds.Value.Password, CancellationToken.None);
            StatusMessage = status + " Refreshing folders…";
        }
        finally
        {
            IsBusy = false;
        }

        // Always refresh the folder tree on completion — even on failure the
        // server state may have changed (partial ops, race with another client).
        var done = StatusMessage.Replace(" Refreshing folders…", "");
        await LoadFoldersAsync(accountVm);
        StatusMessage = done;
    }

    [RelayCommand]
    private void SetRibbonTab(string tab) => ActiveRibbonTab = tab;

    [RelayCommand]
    private void SetFilter(string f) => Filter = f;

    // Visible rows only: a date heading sits on its group's first row, and vanished
    // when a pill or the search box hid that row.
    private void MarkGroupTransitions()
    {
        string? prev = null;
        foreach (var msg in VisibleMessages())
        {
            msg.IsFirstInGroup = msg.Group != prev;
            prev = msg.Group;
        }
    }
}
