// FILE: src/GreatEmailApp/ViewModels/FolderViewModel.cs
// Created: 2026-04-29 | Revised: 2027-01-01 | Rev: 9
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 9: CanMarkAllRead counts unread mail in subfolders, like the badge (FIX-2027-01-01-002).
// Rev 8: CanRenameOrDelete — hides both menu items on Inbox, Sent, Trash, ... (P1-24).
// Rev 7: UnreadSubfolders — which subfolders a collapsed badge is counting (FIX-2026-12-22-003).
// Rev 6: ClearChildren — Empty Trash removes the caret at once (FIX-2026-12-21-005).
// Rev 5: BadgeCount — a collapsed folder's badge includes unread mail in its
// hidden subfolders (Federated › Cheryl Buist was invisible when collapsed).

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.ViewModels;

public partial class FolderViewModel : ObservableObject
{
    [ObservableProperty] private bool isSelected;
    // Default collapsed: account header is expanded, top-level folders show,
    // but any folder that itself has children stays collapsed until the user
    // clicks the caret. Without this, a deeply nested account (e.g.
    // "Fiksd IT Business" with several sub-categories) blew the sidebar height.
    [ObservableProperty] private bool isExpanded = false;

    public Folder Model { get; }
    public ObservableCollection<FolderViewModel> Children { get; }
    public FolderViewModel? Parent { get; private set; }

    public string Id => Model.Id;
    public string Name => Model.Name;
    public int UnreadCount => Model.UnreadCount;
    // Suppress the orange unread chip on the Junk folder unless the user has
    // opted in. The spam filter auto-routes mail here and marks it read, so
    // an unread count on Junk is usually noise (and was a constant nag for
    // anyone testing the filter). AppSettings.ShowJunkUnreadBadge defaults to
    // false; flip it in Settings to see at-a-glance how much was caught.
    public bool HasUnread => Model.UnreadCount > 0
        && (Model.Special != SpecialFolder.Junk || (App.Settings?.ShowJunkUnreadBadge ?? false));
    /// <summary>Unread mail here or in a subfolder: whatever the badge counts can be marked read.</summary>
    public bool CanMarkAllRead => HasUnread || UnreadSubfolders().Any();
    public bool IsNested => Model.IsNested;
    public bool HasChildren => Children.Count > 0;

    /// <summary>False for the folders mail depends on (Inbox, Drafts, Outbox, Sent,
    /// Archive, Junk, Trash). MainViewModel's rename and delete refuse them too.</summary>
    public bool CanRenameOrDelete => Model.Special == SpecialFolder.None;

    /// <summary>
    /// The sidebar chip: this folder's own unread, plus — while collapsed — the
    /// unread mail in its hidden subfolders, so filed mail can't hide. (Junk
    /// subfolders count only when the Junk badge is turned on.)
    /// </summary>
    public int BadgeCount => IsExpanded || !HasChildren ? Model.UnreadCount : Model.UnreadCount + HiddenUnread(this);

    /// <summary>True when the chip includes subfolder mail (tooltip wording).</summary>
    public string BadgeTooltip => BadgeCount == Model.UnreadCount
        ? $"{Model.UnreadCount} unread"
        : $"{BadgeCount} unread, including {BadgeCount - Model.UnreadCount} in subfolders";

    private static int HiddenUnread(FolderViewModel f)
    {
        int sum = 0;
        foreach (var c in f.Children)
        {
            if (c.Model.Special != SpecialFolder.Junk || (App.Settings?.ShowJunkUnreadBadge ?? false))
                sum += c.Model.UnreadCount;
            sum += HiddenUnread(c);
        }
        return sum;
    }

    /// <summary>Every subfolder (any depth) with unread mail of its own, by the
    /// same Junk rule as the badge, so the list always adds up to the chip.</summary>
    public IEnumerable<FolderViewModel> UnreadSubfolders()
    {
        foreach (var c in Children)
        {
            if (c.HasUnread) yield return c;
            foreach (var inner in c.UnreadSubfolders()) yield return inner;
        }
    }

    /// <summary>Link text in the empty Unread list, e.g. "Helpdesk (1)".</summary>
    public string UnreadLinkText => $"{Name} ({UnreadCount})";

    /// <summary>Open every parent so this folder's row is visible in the sidebar.</summary>
    public void ExpandParents()
    {
        for (var p = Parent; p is not null; p = p.Parent) p.IsExpanded = true;
    }

    partial void OnIsExpandedChanged(bool value) => OnUnreadChanged();

    /// <summary>Drop the subfolders from the sidebar at once (Empty Trash deleted
    /// them); the full folder reload that follows takes several seconds.</summary>
    public void ClearChildren()
    {
        Children.Clear();
        IsExpanded = false;
        Model.UnreadCount = 0;
        Model.TotalCount = 0;
        OnPropertyChanged(nameof(HasChildren));
        OnUnreadChanged();
    }

    /// <summary>Re-emit unread bindings so the sidebar chip refreshes — here and
    /// on every ancestor, whose collapsed badge may include this folder.</summary>
    public void OnUnreadChanged()
    {
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(CanMarkAllRead));
        OnPropertyChanged(nameof(BadgeCount));
        OnPropertyChanged(nameof(BadgeTooltip));
        Parent?.OnUnreadChanged();
    }

    public string IconKey => Model.Special switch
    {
        SpecialFolder.Inbox => "IconInbox",
        SpecialFolder.Drafts => "IconDrafts",
        SpecialFolder.Outbox => "IconSent",
        SpecialFolder.Sent => "IconSent",
        SpecialFolder.Deleted => "IconTrash",
        SpecialFolder.Junk => "IconJunk",
        SpecialFolder.Archive => "IconArchive",
        _ => "IconFolder",
    };

    public FolderViewModel(Folder model)
    {
        Model = model;
        Children = new ObservableCollection<FolderViewModel>();
        // Sort children: alphabetical, special-folder buckets first.
        var sortedKids = model.Children
            .OrderBy(c => c.Special switch
            {
                SpecialFolder.Inbox => 0,
                SpecialFolder.Drafts => 1,
                SpecialFolder.Sent => 2,
                SpecialFolder.Archive => 3,
                SpecialFolder.Junk => 4,
                SpecialFolder.Deleted => 5,
                _ => 100,
            })
            .ThenBy(c => c.Name, System.StringComparer.OrdinalIgnoreCase);
        foreach (var child in sortedKids)
            Children.Add(new FolderViewModel(child) { Parent = this });
    }
}
