// FILE: src/GreatEmailApp/ViewModels/MessageViewModel.cs
// Created: 2026-04-29 | Revised: 2026-12-23 | Rev: 6
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 6: BodyNotice.
// Rev 5: Origin.
// Rev 4: OlderMatch.

using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.ViewModels;

public partial class MessageViewModel : ObservableObject
{
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool isFirstInGroup;

    public Message Model { get; }

    /// <summary>Older than the loaded list; fetched because a filter pill matches it.
    /// The All pill leaves it out.</summary>
    public bool OlderMatch { get; init; }

    /// <summary>Which folder (and account) the row came from, in the all-mail views;
    /// "" in a folder's own list.</summary>
    public string Origin { get; init; } = "";

    public string Id => Model.Id;
    public string Sender => Model.Sender;
    public string SenderEmail => Model.SenderEmail;
    public string Avatar => Model.Avatar;
    public string Subject => Model.Subject;
    public string Preview => Model.Preview;
    public string Time => Model.Time;
    public string FullTime => string.IsNullOrEmpty(Model.FullTime) ? Model.Time : Model.FullTime;
    public string Group => Model.Group;
    public string To => Model.To;
    public string Cc => Model.Cc;

    // The user's own account addresses, refreshed by MainViewModel.LoadAccounts.
    // Mail sent from one of these lists the recipients instead of the sender —
    // otherwise every Sent row just reads "James". Keyed on the sender rather
    // than the folder so Sent mail in search results and the flagged/priority
    // views reads the same way.
    private static HashSet<string> _ownAddresses = new(StringComparer.OrdinalIgnoreCase);

    public static void SetOwnAddresses(IEnumerable<string> addresses) =>
        _ownAddresses = new HashSet<string>(
            addresses.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()),
            StringComparer.OrdinalIgnoreCase);

    public bool IsFromMe => _ownAddresses.Contains((Model.SenderEmail ?? "").Trim());

    /// <summary>Name shown on the mail-list row: "To: …" for mail the user
    /// sent, the sender otherwise. Falls back to the sender while recipients
    /// are unknown (cache-painted rows, see <see cref="Message.ToNames"/>).</summary>
    public string ListName
    {
        get
        {
            if (!IsFromMe) return Model.Sender;
            var to = !string.IsNullOrWhiteSpace(Model.ToNames) ? Model.ToNames : Model.To;
            return string.IsNullOrWhiteSpace(to) ? Model.Sender : "To: " + to;
        }
    }

    public bool Unread => Model.Unread;
    public bool Flagged => Model.Flagged;
    public bool Priority => Model.Priority;
    public bool Important => Model.Important;
    public bool HasAttachments => Model.Attachments.Count > 0;
    public System.Collections.Generic.IReadOnlyList<Attachment> Attachments => Model.Attachments;

    public string BodyHtml => Model.BodyHtml;
    public string BodyPlain => Model.BodyPlain;
    public string BodyDisplay =>
        !string.IsNullOrEmpty(Model.BodyHtml) ? Model.BodyHtml :
        !string.IsNullOrEmpty(Model.BodyPlain) ? Model.BodyPlain :
        Model.Preview;

    /// <summary>Shown in the reading pane while the email has no text yet: "Loading…",
    /// or why it couldn't be opened (FIX-2026-12-30-007).</summary>
    [ObservableProperty] private string bodyNotice = "";

    public Brush AvatarBrush { get; }

    /// <summary>Called by MainViewModel after a body fetch completes so the
    /// reading pane re-binds to BodyDisplay.</summary>
    public void OnBodyLoaded()
    {
        OnPropertyChanged(nameof(BodyHtml));
        OnPropertyChanged(nameof(BodyPlain));
        OnPropertyChanged(nameof(BodyDisplay));
    }

    /// <summary>Re-emit Unread / HasUnread when the read flag flips so the
    /// list row's bold/blue-bar formatting refreshes.</summary>
    public void OnReadStateChanged()
    {
        OnPropertyChanged(nameof(Unread));
    }

    /// <summary>Re-emit Flagged / Priority so the row icons update.</summary>
    public void OnFlagStateChanged()
    {
        OnPropertyChanged(nameof(Flagged));
        OnPropertyChanged(nameof(Priority));
    }

    public MessageViewModel(Message model)
    {
        Model = model;

        var s = model.Color.TrimStart('#');
        if (s.Length == 3) s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        var c = Color.FromRgb(
            System.Convert.ToByte(s.Substring(0, 2), 16),
            System.Convert.ToByte(s.Substring(2, 2), 16),
            System.Convert.ToByte(s.Substring(4, 2), 16));
        var b = new SolidColorBrush(c);
        b.Freeze();
        AvatarBrush = b;
    }
}
