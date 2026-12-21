// FILE: src/GreatEmailApp/ViewModels/FolderViewModel.cs
// Created: 2026-04-29 | Revised: 2026-12-21 | Rev: 6
// Changed by: Claude Opus 5.5 on behalf of James Reed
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
    public bool IsNested => Model.IsNested;
    public bool HasChildren => Children.Count > 0;

    /// <summary>
    /// The sidebar chip: this folder's own unread, plus — while collapsed — the
    /// unread mail in its hidden subfolders, so filed mail can't hide. (Junk
    /// subfolders count only when the Junk badge is turned on.) Actions such as
    /// Mark all read still use <see cref="UnreadCount"/>, this folder alone.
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
