// FILE: src/GreatEmailApp/Views/Dialogs/QuickRuleDialog.xaml.cs
// Created: 2026-12-21 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: MovedFromInbox (FIX-2026-12-30-003).
//
// Right-click an email → Create rule… (P2-1i). The folder box is pre-filled
// with a guess: the folder an existing rule files this sender into, else the
// folder where most of this sender's mail already sits (server search). Core
// QuickRule decides where the rule goes; optionally it runs on the Inbox now.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Views.Dialogs;

public partial class QuickRuleDialog : Window
{
    private readonly Message _m;
    private readonly Account _account;
    private readonly List<string> _folders;

    /// <summary>Set when the user asked for the full rule editor instead.</summary>
    public bool WantsFullEditor { get; private set; }
    /// <summary>One line for the status bar after Create.</summary>
    public string Summary { get; private set; } = "";
    /// <summary>Ids the new rule just moved out of the Inbox, so the list can drop them.</summary>
    public IReadOnlyCollection<string> MovedFromInbox { get; private set; } = Array.Empty<string>();

    public QuickRuleDialog(Message m, Account account, IEnumerable<string> folderPaths)
    {
        InitializeComponent();
        _m = m;
        _account = account;
        _folders = folderPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        FolderCombo.ItemsSource = _folders;

        var sender = QuickRule.SenderEntry(m);
        var domain = QuickRule.DomainEntry(m);
        EmailText.Text = $"{(string.IsNullOrWhiteSpace(m.Sender) ? sender : $"{m.Sender} <{sender}>")}  ·  {m.Subject}";
        SenderRadio.Content = $"This sender only: {sender}";
        // Your own domain or a gmail.com-type one is everybody, not one company.
        var own = App.Accounts.LoadAll().Select(a => FolderRuleBook.DomainOf(a.EmailAddress))
            .Where(d => d.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var everybody = domain.Length == 0 || FolderRuleLearner.IsPerAddressDomain(FolderRuleBook.DomainOf(m.SenderEmail), own);
        DomainRadio.Content = everybody && domain.Length > 0
            ? $"Everyone at {domain} (not offered: that's {(own.Contains(domain) ? "your own domain" : "a shared mail service")})"
            : $"Everyone at {domain}";
        DomainRadio.IsEnabled = !everybody;
        SubjectBox.Text = QuickRule.CleanSubject(m.Subject);
        OnlyFromSenderBox.Content = $"Only from {sender}";

        SubjectRadio.Checked += (_, _) => UpdateEnabled();
        SenderRadio.Checked += (_, _) => UpdateEnabled();
        DomainRadio.Checked += (_, _) => UpdateEnabled();
        SubjectBox.GotKeyboardFocus += (_, _) => SubjectRadio.IsChecked = true;
        TrashBox.Checked += (_, _) => UpdateEnabled();
        TrashBox.Unchecked += (_, _) => UpdateEnabled();
        FolderCombo.SelectionChanged += (_, _) => MoveBox.IsChecked = true;
        FolderCombo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new System.Windows.Controls.TextChangedEventHandler((_, _) => { if (!string.IsNullOrWhiteSpace(FolderCombo.Text)) MoveBox.IsChecked = true; }));
        UpdateEnabled();
        Loaded += async (_, _) => await GuessFolderAsync();
    }

    private void UpdateEnabled()
    {
        var subject = SubjectRadio.IsChecked == true;
        SubjectBox.Opacity = subject ? 1 : 0.6;
        OnlyFromSenderBox.IsEnabled = subject;
        var trash = TrashBox.IsChecked == true;
        MoveBox.IsEnabled = !trash;
        FolderCombo.IsEnabled = !trash;
    }

    // --------------------------------------------------------------------- //
    // Folder guess
    // --------------------------------------------------------------------- //

    private async Task GuessFolderAsync()
    {
        // 1. A rule already files this sender somewhere.
        var rules = App.Rules.LoadAll();
        var covering = FolderRuleBook.CoveringRule(rules, _account.Id, _m.Sender, _m.SenderEmail);
        var ruleFolder = covering?.Actions.FirstOrDefault(a => a.Type == RuleAction.MoveToFolder)?.Value;
        if (!string.IsNullOrWhiteSpace(ruleFolder))
        {
            SetFolder(ruleFolder!, $"Picked because the rule “{covering!.Name}” files this sender there now.");
            return;
        }

        // 2. Where this sender's mail already is.
        FolderHint.Text = "Looking for where you keep this sender's mail…";
        if (App.Credentials.Read(_account.Id) is not { } creds || string.IsNullOrEmpty(_m.SenderEmail)) { FolderHint.Text = ""; return; }
        try
        {
            if (await App.Imap.SearchAccountAsync(_account, creds.Password, _m.SenderEmail, 100) is Result<List<Message>>.Ok ok)
            {
                var top = ok.Value
                    .Where(x => string.Equals(x.SenderEmail?.Trim(), _m.SenderEmail.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Where(x => !FolderRuleLearner.IsNonFilingFolder(x.FolderId))
                    .GroupBy(x => x.FolderId, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count()).FirstOrDefault();
                if (top is not null && IsLoaded && string.IsNullOrWhiteSpace(FolderCombo.Text))
                {
                    SetFolder(top.Key, $"Picked because {top.Count()} of this sender's emails are already there.");
                    MoveBox.IsChecked = true;
                    return;
                }
            }
        }
        catch { /* the guess is a convenience */ }
        FolderHint.Text = "";
    }

    private void SetFolder(string path, string hint)
    {
        if (!_folders.Contains(path, StringComparer.OrdinalIgnoreCase)) { _folders.Add(path); FolderCombo.Items.Refresh(); }
        FolderCombo.Text = path;
        FolderHint.Text = hint;
    }

    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        var parent = string.IsNullOrWhiteSpace(FolderCombo.Text) ? "INBOX" : FolderCombo.Text.Trim();
        var dlg = new FolderNameDialog("New folder", $"Create a folder inside “{QuickRule.Display(parent)}”.") { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Name)) return;
        if (App.Credentials.Read(_account.Id) is not { } creds) { ShowError("No password saved for this account."); return; }
        var res = await App.Imap.CreateFolderAsync(_account, creds.Password, parent, dlg.Name);
        if (res is Result<string>.Ok ok)
        {
            SetFolder(ok.Value, $"New folder created: {QuickRule.Display(ok.Value)}.");
            MoveBox.IsChecked = true;
        }
        else ShowError($"Couldn't create the folder: {res.AsError}");
    }

    // --------------------------------------------------------------------- //
    // Create
    // --------------------------------------------------------------------- //

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        var who = SubjectRadio.IsChecked == true ? QuickWho.Subject : DomainRadio.IsChecked == true ? QuickWho.Domain : QuickWho.Sender;
        var move = MoveBox.IsChecked == true && TrashBox.IsChecked != true ? FolderCombo.Text?.Trim() : null;
        if (MoveBox.IsChecked == true && TrashBox.IsChecked != true && string.IsNullOrWhiteSpace(move))
        { ShowError("Pick or type the folder to move to."); return; }
        var choice = new QuickRuleChoice(who, SubjectBox.Text, OnlyFromSenderBox.IsChecked == true, move,
            PriorityBox.IsChecked == true, FlagBox.IsChecked == true, ReadBox.IsChecked == true, TrashBox.IsChecked == true);

        var all = App.Rules.LoadAll().ToList();
        QuickRuleResult result;
        try { result = QuickRule.Apply(all, _m, choice); }
        catch (ArgumentException ex) { ShowError(ex.Message); return; }
        App.Rules.Save(all);
        Summary = result.Summary;

        if (ApplyNowBox.IsChecked == true && App.Credentials.Read(_account.Id) is { } creds)
        {
            CreateButton.IsEnabled = false;
            CreateButton.Content = "Filing…";
            if (await App.Imap.ListMessagesAsync(_account, creds.Password, "INBOX", 500) is Result<List<Message>>.Ok inbox
                && await App.RulesEngine.ApplyAsync(_account, "INBOX", inbox.Value, CancellationToken.None,
                    ruleFilter: r => r.Id == result.RuleId) is Result<RuleApplyResult>.Ok applied)
            {
                Summary += $" Applied to {applied.Value.Matched} email(s) in the Inbox.";
                MovedFromInbox = applied.Value.MovedIds;
            }
        }
        DialogResult = true;
    }

    private void FullEditor_Click(object sender, RoutedEventArgs e)
    {
        WantsFullEditor = true;
        DialogResult = false;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
