// FILE: src/GreatEmailApp/Views/ComposeWindow.xaml.cs
// Created: 2026-04-30 | Revised: 2026-12-03 | Rev: 5
// Changed by: Claude Opus 5.5 on behalf of James Reed

using System;
using System.Threading.Tasks;
using System.Windows;
using GreatEmailApp.Core.Models;
using GreatEmailApp.ViewModels;

namespace GreatEmailApp.Views;

public partial class ComposeWindow : Window
{
    private readonly ComposeViewModel _vm;
    private bool _editorBootstrapped;

    private ComposeWindow(ComposeViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        // Sent: close without the "save as draft?" prompt — the message is gone,
        // there is nothing to save (FIX-2026-11-27-005).
        vm.Sent += (_, _) => Dispatcher.BeginInvoke(new Action(CloseForReal));

        // Wire address-input autocomplete to the VM's contact suggester.
        Func<string, System.Collections.Generic.IReadOnlyList<Core.Models.Contact>> sugg = q => vm.SuggestContacts(q);
        ToInput.Suggester  = sugg;
        CcInput.Suggester  = sugg;
        BccInput.Suggester = sugg;

        // Mirror editor edits back to the VM so Send.CanExecute and the eventual
        // BodyText / BodyHtml capture work without polling. Bootstrap the editor
        // contents once it's loaded so we don't race the WebView2 init.
        BodyEditor.Loaded += (_, _) => BootstrapEditor();
        BodyEditor.ContentChanged += async (_, _) => await CaptureBodyAsync();
        Loaded += (_, _) => BootstrapEditor();

        // We need the latest BodyHtml / BodyText right before send fires. Listen
        // on the VM's IsSending edge, capture on the way up.
        vm.PropertyChanged += async (_, ev) =>
        {
            if (ev.PropertyName == nameof(ComposeViewModel.IsSending) && vm.IsSending)
                await CaptureBodyAsync();
            // Switching From swaps in that account's signature, leaving the rest
            // of what the user typed alone (P2-2).
            if (ev.PropertyName == nameof(ComposeViewModel.FromAccount) && vm.SignatureApplied && _editorBootstrapped)
            {
                var html = await BodyEditor.GetHtmlAsync();
                BodyEditor.SetHtml(Core.Services.Signatures.Replace(html, vm.CurrentSignatureHtml()));
                await CaptureBodyAsync();
            }
        };

        // P2-4: auto-save the draft every 30 s while composing, so a crash or
        // power cut loses at most that much. Closing still asks as before.
        _autoSave = new System.Windows.Threading.DispatcherTimer { Interval = AutoSaveInterval };
        _autoSave.Tick += async (_, _) => await AutoSaveTickAsync();
        Loaded += (_, _) => _autoSave.Start();
        Closed += (_, _) => _autoSave.Stop();
    }

    public static readonly TimeSpan AutoSaveInterval = TimeSpan.FromSeconds(30);
    private readonly System.Windows.Threading.DispatcherTimer _autoSave;
    private bool _autoSaving;

    private async Task AutoSaveTickAsync()
    {
        if (_autoSaving || _closeConfirmed) return;
        _autoSaving = true;
        try
        {
            await CaptureBodyAsync(); // the editor also pushes on every change; this is belt and braces
            _vm.AutoSave();
        }
        finally { _autoSaving = false; }
    }

    private void BootstrapEditor()
    {
        if (_editorBootstrapped) return;
        _editorBootstrapped = true;
        BodyEditor.SetHtml(_vm.BodyHtml);
    }

    private async Task CaptureBodyAsync()
    {
        try
        {
            _vm.BodyHtml = await BodyEditor.GetHtmlAsync();
            _vm.BodyText = await BodyEditor.GetPlainTextAsync();
        }
        catch { /* editor not ready, ignore */ }
    }

    /// <summary>Open a blank composer.</summary>
    public static ComposeWindow OpenNew(IEnumerable<Account> accounts, Account? defaultAccount = null)
        => Make(ComposeMode.New, accounts, defaultAccount, original: null);

    /// <summary>Open as a reply (or reply-all) to <paramref name="original"/>.</summary>
    public static ComposeWindow OpenReply(IEnumerable<Account> accounts, Account? defaultAccount,
        Message original, bool replyAll)
        => Make(replyAll ? ComposeMode.ReplyAll : ComposeMode.Reply, accounts, defaultAccount, original);

    /// <summary>Open as a forward of <paramref name="original"/>.</summary>
    public static ComposeWindow OpenForward(IEnumerable<Account> accounts, Account? defaultAccount,
        Message original)
        => Make(ComposeMode.Forward, accounts, defaultAccount, original);

    private static ComposeWindow Make(ComposeMode mode, IEnumerable<Account> accounts,
        Account? defaultAccount, Message? original)
    {
        var vm = new ComposeViewModel(App.Smtp, App.Imap, App.Credentials, App.Contacts, App.Drafts, accounts, defaultAccount);
        if (original is not null)
        {
            switch (mode)
            {
                case ComposeMode.Reply:    vm.PrepareReply(original, replyAll: false); break;
                case ComposeMode.ReplyAll: vm.PrepareReply(original, replyAll: true);  break;
                case ComposeMode.Forward:  vm.PrepareForward(original);                 break;
            }
        }
        // P2-2: the From account's signature, above any quoted email.
        vm.ApplySignature(reply: mode != ComposeMode.New);
        var win = new ComposeWindow(vm)
        {
            Title = mode switch
            {
                ComposeMode.Reply    => "Reply",
                ComposeMode.ReplyAll => "Reply all",
                ComposeMode.Forward  => "Forward",
                _ => "New message",
            },
        };
        // New and Forward need recipients first, so start in To. Reply /
        // Reply all already have them — focus stays with the body editor.
        // ContentRendered: after the WebView2 editor's own load, which would
        // otherwise steal focus back.
        if (mode is ComposeMode.New or ComposeMode.Forward)
            win.ContentRendered += (_, _) => win.Dispatcher.BeginInvoke(
                new Action(win.ToInput.FocusBox), System.Windows.Threading.DispatcherPriority.Input);
        // Forward carries the original's attachments (downloaded from the
        // server; Send is disabled until they're in).
        if (mode == ComposeMode.Forward && original is not null)
            _ = vm.LoadForwardAttachmentsAsync(original);
        return win;
    }

    private async void SaveDraft_Click(object sender, RoutedEventArgs e)
    {
        await CaptureBodyAsync();
        _vm.SaveAsDraft();
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        // The user explicitly clicked Discard — let OnClosing handle the prompt
        // by running through the same path Close-X uses. _explicitDiscard skips
        // the save branch so "Yes" can't preserve content the user just rejected.
        _explicitDiscard = true;
        Close();
    }

    /// <summary>
    /// Async-safe close handler. Pattern: synchronously cancel the close, do
    /// async work (capture body + prompt), then call Close() ourselves.
    /// Trying to await BEFORE setting e.Cancel = true is a known WPF footgun —
    /// the window proceeds to dispose while the await is pending.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_closeConfirmed) { base.OnClosing(e); return; }
        e.Cancel = true;
        _ = HandleClosingAsync();
    }

    private async Task HandleClosingAsync()
    {
        await CaptureBodyAsync();

        if (_explicitDiscard)
        {
            _vm.DeleteDraft();
            CloseForReal();
            return;
        }

        // Skip the prompt entirely if there's nothing worth saving OR if the
        // user already saved and hasn't touched anything since.
        if (!_vm.HasContent || !_vm.HasUnsavedChanges)
        {
            CloseForReal();
            return;
        }

        var r = MessageBox.Show(this,
            "Save this message as a draft? Choose No to discard it.",
            "Close compose",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) return;       // stays open
        if (r == MessageBoxResult.Yes) _vm.SaveAsDraft();
        else _vm.DiscardUnsavedChanges(); // undoes auto-saves; keeps a draft saved earlier
        CloseForReal();
    }

    private void CloseForReal()
    {
        _autoSave.Stop();
        _closeConfirmed = true;
        Close();
    }

    private bool _explicitDiscard;
    private bool _closeConfirmed;

    /// <summary>
    /// Open a saved draft directly in compose. Used by the Drafts ribbon button.
    /// </summary>
    public static ComposeWindow OpenDraft(IEnumerable<Account> accounts, GreatEmailApp.Core.Models.Draft draft)
    {
        var vm = new ComposeViewModel(App.Smtp, App.Imap, App.Credentials, App.Contacts, App.Drafts, accounts);
        vm.LoadDraft(draft);
        var win = new ComposeWindow(vm) { Title = string.IsNullOrEmpty(draft.Subject) ? "Draft" : draft.Subject };
        // LoadDraft already cleared HasUnsavedChanges, so closing without edits
        // skips the prompt automatically.
        return win;
    }
}
