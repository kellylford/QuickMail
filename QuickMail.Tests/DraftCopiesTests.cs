using System.Collections.Generic;
using System.Linq;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The one rule for which copies of a message being written stay (#1349), as a table. Each case
/// lists the copies the window knows of, the stage it is at, and the copies the rule removes.
/// <list type="bullet">
/// <item><c>D</c>: the draft the window was opened from (the user's, revision <see cref="DraftCopy.Opened"/>).</item>
/// <item><c>A…</c>: copies auto-save wrote on the server. <c>S…</c>: copies an explicit save wrote.</item>
/// <item><c>R</c>: the window's Outbox row, with the server copies it carries.</item>
/// </list>
/// </summary>
public class DraftCopiesTests
{
    private static DraftCopy Opened(string id) => new(DraftPlace.Server, id, DraftCopy.Opened, 0, IsUsers: true);
    private static DraftCopy Auto(string id, int revision, int sequence) => new(DraftPlace.Server, id, revision, sequence, IsUsers: false);
    private static DraftCopy Saved(string id, int revision, int sequence) => new(DraftPlace.Server, id, revision, sequence, IsUsers: true);
    private static DraftCopy Row(string id, int revision, int sequence, bool users, params string[] carries) =>
        new(DraftPlace.Outbox, id, revision, sequence, users, Carries: carries);

    private static string[] Removed(DraftStage stage, params DraftCopy[] copies) =>
        [.. DraftCopies.Settle(copies, stage).Remove.Select(c => c.Id).Order()];

    // ── Editing ────────────────────────────────────────────────────────────────

    [Fact]
    public void EditingKeepsTheOpenedDraftBesideAnAutoSave() =>
        Assert.Empty(Removed(DraftStage.Editing, Opened("D"), Auto("A", 5, 1)));

    [Fact]
    public void EditingRemovesAnOlderAutoSave() =>
        Assert.Equal(["A1"], Removed(DraftStage.Editing, Opened("D"), Auto("A1", 3, 1), Auto("A2", 5, 2)));

    [Fact]
    public void EditingRemovesTheOpenedDraftOnceAnExplicitSaveReplacesIt() =>
        Assert.Equal(["D"], Removed(DraftStage.Editing, Opened("D"), Saved("S", 3, 1), Auto("A", 5, 2)));

    [Fact]
    public void EditingKeepsTheDraftAnAutoOnlyRowCarries() =>
        Assert.Empty(Removed(DraftStage.Editing, Opened("D"), Row("R", 5, 1, users: false, "D")));

    [Fact]
    public void EditingRemovesAnAutoOnlyRowANewerServerCopySupersedes() =>
        Assert.Equal(["R"], Removed(DraftStage.Editing, Row("R", 3, 1, users: false), Auto("A", 5, 2)));

    [Fact]
    public void EditingKeepsTheUsersRowBesideANewerAutoSave() =>
        Assert.Empty(Removed(DraftStage.Editing, Row("R", 3, 0, users: true), Auto("A", 5, 2)));

    [Fact]
    public void EditingRemovesTheUsersRowWhenAnExplicitSaveWithTheSameEditGoesUpLater() =>
        // Ctrl+S offline, then Ctrl+S again once online with nothing typed between: the later write wins.
        Assert.Equal(["R"], Removed(DraftStage.Editing, Row("R", 5, 2, users: true), Saved("S", 5, 3)));

    [Fact]
    public void EditingRemovesALateCopyTheRowWrittenMeanwhileDoesNotCarry() =>
        Assert.Equal(["L"], Removed(DraftStage.Editing, Row("R", 5, 2, users: false), Auto("L", 5, 1)));

    // ── Kept: a clean close, or Yes ────────────────────────────────────────────

    [Fact]
    public void KeptLeavesOnlyTheNewestCopy() =>
        Assert.Equal(["D"], Removed(DraftStage.Kept, Opened("D"), Auto("A", 5, 1)));

    [Fact]
    public void KeptLeavesTheCopiesANewerRowCarriesForItsUpload() =>
        Assert.Empty(Removed(DraftStage.Kept, Opened("D"), Auto("A", 5, 1), Row("R", 7, 2, users: true, "A", "D")));

    [Fact]
    public void KeptRemovesACopyANewerRowDoesNotCarry() =>
        Assert.Equal(["A"], Removed(DraftStage.Kept, Opened("D"), Auto("A", 5, 3), Row("R", 7, 2, users: true, "D")));

    [Fact]
    public void KeptPrefersTheRowOverALateCopyHoldingTheSameEdit() =>
        // Review finding 6: after the close the row may already be uploading.
        Assert.Equal(["L"], Removed(DraftStage.Kept, Auto("L", 5, 1), Row("R", 5, 2, users: false)));

    [Fact]
    public void KeptAfterYesRemovesAHungAutoSaveThatLandsLate() =>
        // Review finding 5: Yes wrote S; the auto-save begun before it holds the same edit at most.
        Assert.Equal(["L"], Removed(DraftStage.Kept, Saved("S", 5, 2), Auto("L", 5, 1)));

    // ── Discarded: No ──────────────────────────────────────────────────────────

    [Fact]
    public void DiscardedRemovesOnlyWhatAutoSaveWrote() =>
        Assert.Equal(["A1", "A2"], Removed(DraftStage.Discarded, Opened("D"), Saved("S", 3, 1), Auto("A1", 4, 2), Auto("A2", 5, 3)));

    [Fact]
    public void DiscardedRemovesAnAutoOnlyRowAndKeepsTheDraftItCarried() =>
        Assert.Equal(["R"], Removed(DraftStage.Discarded, Opened("D"), Row("R", 5, 1, users: false, "D")));

    [Fact]
    public void DiscardedRemovesAnAutoSaveEvenWhenTheUsersRowCarriesIt() =>
        Assert.Equal(["A"], Removed(DraftStage.Discarded, Auto("A", 3, 1), Row("R", 5, 2, users: true, "A")));

    // ── Sent ───────────────────────────────────────────────────────────────────

    [Fact]
    public void SentRemovesEveryServerCopy() =>
        Assert.Equal(["A", "D"], Removed(DraftStage.Sent, Opened("D"), Auto("A", 5, 1)));

    [Fact]
    public void SentRemovesEveryRowButTheQueuedSend() =>
        Assert.Equal(["U"], Removed(DraftStage.Sent, Row("U", 3, 1, users: true), Row("Q", 6, 2, users: true)));

    [Fact]
    public void SentLeavesTheQueuedSendAndTheCopiesItCarries() =>
        Assert.Equal(["L"], Removed(DraftStage.Sent, Opened("D"), Auto("A", 5, 1), Row("Q", 6, 3, users: true, "A", "D"), Auto("L", 4, 2)));

    // ── Edges ──────────────────────────────────────────────────────────────────

    [Fact]
    public void NoCopiesRemovesNothing()
    {
        foreach (var stage in new[] { DraftStage.Editing, DraftStage.Kept, DraftStage.Discarded, DraftStage.Sent })
            Assert.Empty(Removed(stage));
    }

    [Fact]
    public void EveryCopyIsEitherKeptOrRemoved()
    {
        DraftCopy[] copies = [Opened("D"), Auto("A1", 3, 1), Auto("A2", 5, 2), Row("R", 4, 3, users: false, "A1", "D")];
        foreach (var stage in new[] { DraftStage.Editing, DraftStage.Kept, DraftStage.Discarded, DraftStage.Sent })
        {
            var settled = DraftCopies.Settle(copies, stage);
            Assert.Equal(copies.Length, settled.Keep.Count + settled.Remove.Count);
            Assert.Empty(settled.Keep.Intersect(settled.Remove));
        }
    }

    [Fact]
    public void NewestOrdersByRevisionThenByWhenTheWriteBegan()
    {
        var copies = new List<DraftCopy> { Auto("old", 3, 9), Auto("tieEarly", 5, 1), Auto("tieLate", 5, 2) };
        Assert.Equal("tieLate", DraftCopies.Newest(copies)!.Id);
    }
}
