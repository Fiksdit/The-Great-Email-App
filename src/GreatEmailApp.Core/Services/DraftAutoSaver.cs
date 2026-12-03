// FILE: src/GreatEmailApp.Core/Services/DraftAutoSaver.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Draft auto-save bookkeeping for one compose session (roadmap P2-4). The
// compose window ticks every 30 s; this decides whether to write, and lets
// "Don't save" on close undo the auto-saves: it puts back the draft as the
// user last saved it (Save, or opened from Drafts) or removes a draft the
// user never saved. Auto-save is a safety net for crashes, not a decision.

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Services;

public sealed class DraftAutoSaver
{
    private readonly IDraftStore _store;
    private Draft? _lastUserSaved;
    private string? _lastWritten;

    public DraftAutoSaver(IDraftStore store) => _store = store;

    /// <summary>When the draft was first created (kept across auto-saves).</summary>
    public DateTimeOffset? CreatedAt => _lastUserSaved?.CreatedAt;

    /// <summary>The user saved (Save) or opened (from Drafts) this version.</summary>
    public void MarkUserSaved(Draft draft)
    {
        _lastUserSaved = draft;
        _lastWritten = Fingerprint(draft);
    }

    /// <summary>Write <paramref name="draft"/> if it differs from the last write. True if written.</summary>
    public bool TryAutoSave(Draft draft)
    {
        var fp = Fingerprint(draft);
        if (fp == _lastWritten) return false;
        try { _store.Save(draft); }
        catch { return false; } // best-effort; next tick tries again
        _lastWritten = fp;
        return true;
    }

    /// <summary>"Don't save": restore the user's last saved version, or remove the draft.</summary>
    public void DiscardUnsaved(string draftId)
    {
        try
        {
            if (_lastUserSaved is { } d) _store.Save(d);
            else _store.Delete(draftId);
        }
        catch { /* best-effort */ }
        _lastWritten = _lastUserSaved is { } s ? Fingerprint(s) : null;
    }

    private static string Fingerprint(Draft d) => string.Join("\u001f",
        d.AccountId, d.To, d.Cc, d.Bcc, d.Subject, d.BodyHtml, d.BodyText, d.InReplyToMessageId ?? "",
        string.Join("|", d.AttachmentPaths));
}
