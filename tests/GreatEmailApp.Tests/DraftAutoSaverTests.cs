// FILE: tests/GreatEmailApp.Tests/DraftAutoSaverTests.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// DraftAutoSaver (P2-4): compose auto-save writes only changes, and "Don't
// save" undoes it without losing a draft the user saved earlier.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class DraftAutoSaverTests
{
    private static Draft D(string subject, string body = "", string id = "d1", DateTimeOffset? created = null) => new()
    {
        Id = id, Subject = subject, BodyText = body, CreatedAt = created ?? DateTimeOffset.UtcNow,
    };

    [Fact]
    public void WritesOnlyWhenSomethingChanged()
    {
        var store = new MemDraftStore();
        var saver = new DraftAutoSaver(store);
        Assert.True(saver.TryAutoSave(D("Quote", "Hi")));
        Assert.False(saver.TryAutoSave(D("Quote", "Hi")));     // same content (timestamps don't count)
        Assert.True(saver.TryAutoSave(D("Quote", "Hi Jay")));
        Assert.Equal(2, store.Saves);
        Assert.Equal("Hi Jay", store.Drafts["d1"].BodyText);
    }

    [Fact]
    public void DontSave_RemovesADraftTheUserNeverSaved()
    {
        var store = new MemDraftStore();
        var saver = new DraftAutoSaver(store);
        saver.TryAutoSave(D("Quote"));
        saver.DiscardUnsaved("d1");
        Assert.Empty(store.Drafts);
    }

    [Fact]
    public void DontSave_RestoresTheUsersSavedVersion()
    {
        var store = new MemDraftStore();
        var saver = new DraftAutoSaver(store);
        var v1 = D("Quote v1");
        store.Save(v1);
        saver.MarkUserSaved(v1);
        Assert.False(saver.TryAutoSave(D("Quote v1")));          // unchanged since the user's save
        Assert.True(saver.TryAutoSave(D("Quote v2 (abandoned)")));
        saver.DiscardUnsaved("d1");
        Assert.Equal("Quote v1", store.Drafts["d1"].Subject);
    }

    [Fact]
    public void KeepsTheOriginalCreationDate()
    {
        var created = DateTimeOffset.UtcNow.AddDays(-2);
        var saver = new DraftAutoSaver(new MemDraftStore());
        Assert.Null(saver.CreatedAt);
        saver.MarkUserSaved(D("From Drafts", created: created));
        Assert.Equal(created, saver.CreatedAt);
    }
}
