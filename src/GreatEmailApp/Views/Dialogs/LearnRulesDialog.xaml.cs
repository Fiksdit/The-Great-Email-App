// FILE: src/GreatEmailApp/Views/Dialogs/LearnRulesDialog.xaml.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// "Learn rules from my folders" (P2-1h). Reads the sender of the newest 500
// messages in every folder of every account (one IMAP connection each),
// asks FolderRuleLearner which senders already live in one folder with no
// rule, and lets the user add the ticked ones to each folder's "Folder: X"
// rule in one go. Optionally runs just those rules on the Inbox afterwards.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Views.Dialogs;

public partial class LearnRulesDialog : Window
{
    private readonly List<(RuleProposal Proposal, CheckBox Box)> _rows = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Account> _accounts;

    public LearnRulesDialog()
    {
        InitializeComponent();
        _accounts = App.Accounts.LoadAll().ToList();
        Loaded += async (_, _) => await ScanAsync();
        Closing += (_, _) => _cts.Cancel();
    }

    private async Task ScanAsync()
    {
        var ownDomains = _accounts.Select(a => FolderRuleBook.DomainOf(a.EmailAddress))
            .Where(d => d.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rules = App.Rules.LoadAll();
        var proposals = new List<RuleProposal>();
        var problems = new List<string>();
        try
        {
            foreach (var account in _accounts)
            {
                StatusText.Text = $"Reading your folders in {account.EmailAddress}… (about a minute)";
                if (App.Credentials.Read(account.Id) is not { } creds) { problems.Add($"{account.EmailAddress}: no saved password"); continue; }
                var res = await App.Imap.ListFolderSendersAsync(account, creds.Password, 500, _cts.Token);
                if (res is Result<List<FolderSender>>.Ok ok)
                    proposals.AddRange(FolderRuleLearner.Propose(account.Id, ok.Value, rules, ownDomains));
                else if (res is Result<List<FolderSender>>.Fail f)
                    problems.Add($"{account.EmailAddress}: {f.Error}");
            }
        }
        catch (OperationCanceledException) { return; }

        Render(proposals);
        StatusText.Text = (proposals.Count == 0
                              ? "No new rules to suggest: every sender you file regularly already has a rule."
                              : $"{proposals.Count} sender(s) you already file by hand.")
                          + (problems.Count > 0 ? "  Skipped: " + string.Join("; ", problems) : "");
    }

    private void Render(List<RuleProposal> proposals)
    {
        ProposalList.Items.Clear();
        _rows.Clear();
        var multiAccount = proposals.Select(p => p.AccountId).Distinct().Count() > 1;
        foreach (var p in proposals)
        {
            var box = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 8, 0) };
            box.Checked += (_, _) => UpdateAddButton();
            box.Unchecked += (_, _) => UpdateAddButton();

            var who = new TextBlock { FontSize = 13, Foreground = Brush("PrimaryTextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            who.Inlines.Add(new System.Windows.Documents.Run(p.Entry) { FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrWhiteSpace(p.SampleName))
                who.Inlines.Add(new System.Windows.Documents.Run($"  ·  {p.SampleName}") { Foreground = Brush("TertiaryTextBrush") });

            var account = multiAccount ? _accounts.FirstOrDefault(a => a.Id == p.AccountId)?.EmailAddress + " · " : "";
            var where = new TextBlock
            {
                FontSize = 12, Foreground = Brush("SecondaryTextBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
                Text = $"→ {account}{FolderDisplay(p.FolderPath)}   ·   {p.FiledCount} filed there"
                       + (p.InboxCount > 0 ? $"   ·   {p.InboxCount} still in Inbox" : ""),
            };
            var text = new StackPanel();
            text.Children.Add(who);
            text.Children.Add(where);

            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            row.Children.Add(text);
            ProposalList.Items.Add(new Border
            {
                Child = row, Padding = new Thickness(0, 2, 0, 4),
                BorderBrush = Brush("DividerBrush"), BorderThickness = new Thickness(0, 0, 0, 1),
            });
            _rows.Add((p, box));
        }
        UpdateAddButton();
    }

    /// <summary>"INBOX.Vendors.Valor" → "Vendors › Valor".</summary>
    private static string FolderDisplay(string path)
    {
        var p = path.StartsWith("INBOX.", StringComparison.OrdinalIgnoreCase) || path.StartsWith("INBOX/", StringComparison.OrdinalIgnoreCase)
            ? path[6..] : path;
        return p.Replace(".", " › ").Replace("/", " › ");
    }

    private void UpdateAddButton()
    {
        var n = _rows.Count(r => r.Box.IsChecked == true);
        AddButton.IsEnabled = n > 0;
        AddButton.Content = n == 1 ? "Add 1 rule" : $"Add {n} rules";
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) { foreach (var r in _rows) r.Box.IsChecked = true; }
    private void SelectNone_Click(object sender, RoutedEventArgs e) { foreach (var r in _rows) r.Box.IsChecked = false; }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var picked = _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Proposal).ToList();
        if (picked.Count == 0) return;
        AddButton.IsEnabled = false;

        // Rules may have changed while the scan ran (sync): load fresh.
        var all = App.Rules.LoadAll().ToList();
        var touched = new HashSet<string>();
        foreach (var g in picked.GroupBy(p => (p.AccountId, p.FolderPath)))
        {
            FolderRuleBook.AddSenders(all, g.Key.AccountId, g.Key.FolderPath, g.Select(p => p.Entry));
            foreach (var r in all.Where(r => FolderRuleBook.TargetsFolder(r, g.Key.AccountId, g.Key.FolderPath)
                                             && FolderRuleBook.IsSenderList(r)))
                touched.Add(r.Id);
        }
        App.Rules.Save(all);

        if (RunInboxBox.IsChecked == true && picked.Any(p => p.InboxCount > 0))
        {
            var moved = 0;
            foreach (var accountId in picked.Where(p => p.InboxCount > 0).Select(p => p.AccountId).Distinct())
            {
                var account = _accounts.FirstOrDefault(a => a.Id == accountId);
                if (account is null || App.Credentials.Read(account.Id) is not { } creds) continue;
                StatusText.Text = $"Filing what's in the Inbox of {account.EmailAddress}…";
                if (await App.Imap.ListMessagesAsync(account, creds.Password, "INBOX", 500) is not Result<List<Message>>.Ok inbox) continue;
                if (await App.RulesEngine.ApplyAsync(account, "INBOX", inbox.Value, CancellationToken.None,
                        ruleFilter: r => touched.Contains(r.Id)) is Result<RuleApplyResult>.Ok res)
                    moved += res.Value.Matched;
            }
            MessageBox.Show(this, $"Added {picked.Count} sender(s) to folder rules and filed {moved} email(s) from the Inbox.",
                "Learn rules", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        DialogResult = true;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
