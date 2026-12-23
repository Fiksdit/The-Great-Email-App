// FILE: src/GreatEmailApp/ViewModels/MarkViewModel.cs
// Created: 2026-12-23 | Revised: 2026-12-23 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// One sidebar all-mail view (P1-23): every unread, priority or flagged message,
// from all accounts (Account null) or every folder of one account.

using CommunityToolkit.Mvvm.ComponentModel;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.ViewModels;

public partial class MarkViewModel : ObservableObject
{
    [ObservableProperty] private bool isActive;
    [ObservableProperty] private int count;

    public MailMark Mark { get; }
    /// <summary>The one account this view covers; null = all of them.</summary>
    public Account? Account { get; }

    public MarkViewModel(MailMark mark, Account? account)
    {
        Mark = mark;
        Account = account;
    }

    /// <summary>The sidebar's order: unread, then urgent, then "review later".</summary>
    public static IReadOnlyList<MarkViewModel> Set(Account? account) => new[]
    {
        new MarkViewModel(MailMark.Unread, account),
        new MarkViewModel(MailMark.Priority, account),
        new MarkViewModel(MailMark.Flagged, account),
    };

    public string Name => Mark.ToString();
    public string Where => Account is null ? "all accounts" : Account.EmailAddress;
    public string Tooltip => $"{Name}: every folder in {Where}"
        + (Mark == MailMark.Unread ? " (not Spam, Trash, Sent or Drafts)" : "");
}
