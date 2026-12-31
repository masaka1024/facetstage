using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

public sealed class EditSessionTests
{
    private static PmmDocument Nod(PmmDocument document, float angle) => PoseEdits.SetBone(document, 1, 1, default, Turn(angle));

    private static PmmDocument Set(PmmDocument document) => KeyEdits.Register(document, [Head], document.Settings.CurrentFrame, Usual);

    /// <summary>Undo leads to something that cannot be shown: the way back is to do it again, and nothing that was done later is lost.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Return_AfterUndo_KeepsLaterWork(int added)
    {
        var session = new EditSession(Small());
        for (var i = 0; i < added; i++)
        {
            session.Do("add", document => ModelEdits.AddModel(document, $@"C:\{i}.pmx", Doll));
        }

        var with = session.Document.Models.Length;
        session.Do("remove", document => ModelEdits.RemoveModel(document, 1));
        var removed = session.Document;
        for (var i = 1; i <= 10; i++)
        {
            session.Do("edit", document => ModelEdits.SetEdgeSize(document, 0, 1 + i));
        }

        var last = session.Document;
        for (var i = 0; i < 11; i++)
        {
            Assert.True(session.Undo());
        }

        Assert.Equal(with, session.Document.Models.Length);
        Assert.True(session.Return(document => document.Models.Length != with));
        Assert.Same(removed, session.Document);
        Assert.Equal(("remove", "edit"), (session.UndoName, session.RedoName));
        for (var i = 0; i < 10; i++)
        {
            Assert.True(session.Redo());
        }

        Assert.Same(last, session.Document);
        Assert.False(session.Redo());
    }

    /// <summary>The same the other way round; and an edit that has just been made goes for good.</summary>
    [Fact]
    public void Return_AfterRedoOrAnEdit()
    {
        var session = new EditSession(Small());
        var small = session.Document;
        session.Do("add", document => ModelEdits.AddModel(document, @"C:\a.pmx", Doll));
        session.Do("edit", document => ModelEdits.SetEdgeSize(document, 0, 2));
        var last = session.Document;
        Assert.True(session.Undo() && session.Undo() && session.Redo());
        Assert.True(session.Return(document => document.Models.Length == 2));
        Assert.Same(small, session.Document);
        Assert.Equal("add", session.RedoName);
        Assert.True(session.Redo() && session.Redo());
        Assert.Same(last, session.Document);

        // Undo with nothing that can be shown but further back.
        Assert.True(session.Undo());
        Assert.True(session.Return(document => document.Models.Length == 2));
        Assert.Same(small, session.Document);
        Assert.True(session.Redo() && session.Redo());
        Assert.Same(last, session.Document);

        session.Do("again", document => ModelEdits.AddModel(document, @"C:\b.pmx", Doll));
        Assert.True(session.Return(document => document.Models.Length < 4));
        Assert.Equal((last, "edit", null), (session.Document, session.UndoName, session.RedoName));
        Assert.False(session.Return(_ => false));
        Assert.Same(last, session.Document);
    }

    /// <summary>An edit that cannot be shown, or whose picture nobody waits for, takes nothing with it, also not what could be done again.</summary>
    [Fact]
    public void Return_FromTheLastEdit_BringsRedoBack()
    {
        var session = new EditSession(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll));
        session.Do("one", document => ModelEdits.SetEdgeSize(document, 0, 2));
        session.Do("two", document => ModelEdits.SetEdgeSize(document, 0, 3));
        Assert.True(session.Undo() && session.Undo());
        var (before, edits) = (session.Document, session.Edits);
        session.Do("add", document => ModelEdits.AddModel(document, @"C:\b.pmx", Doll));
        Assert.True(session.Return(document => document.Models.Length == 1));
        Assert.Same(before, session.Document);
        Assert.Equal((edits, false, null, "one"), (session.Edits, session.IsChanged, session.UndoName, session.RedoName));
        Assert.True(session.Redo() && session.Redo());
        Assert.Equal(3, session.Document.Models[0].EdgeSize);
    }

    /// <summary>Over several frames too. Not when something was done there, and not when what was seen last has nothing to do with it.</summary>
    [Fact]
    public void ComeBack_IsAsIfNobodyHadGone()
    {
        var session = new EditSession(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll));
        session.Do("move", document => PoseEdits.SetBone(document, 0, 0, new System.Numerics.Vector3(1, 0, 0), System.Numerics.Quaternion.Identity));
        session.Do("edge", document => ModelEdits.SetEdgeSize(document, 0, 2));
        session.Undo();
        var before = session.Document;
        Assert.False(session.ComeBack(before));
        session.GoTo(5);
        var between = session.Document;
        session.GoTo(9);
        Assert.False(session.ComeBack(session.Document));
        Assert.True(session.ComeBack(before));
        Assert.Same(before, session.Document);
        Assert.Equal(("move", "edge"), (session.UndoName, session.RedoName));
        Assert.False(session.ComeBack(before));

        // Of an older frame nothing is known. But an edit that had no picture yet stays, and with it what was seen before it.
        session.GoTo(9);
        Assert.False(session.ComeBack(between));
        Assert.True(session.ComeBack(before with { Version = before.Version }));
        Assert.Same(before, session.Document);

        session.GoTo(5);
        session.Do("edge", document => ModelEdits.SetEdgeSize(document, 0, 3));
        Assert.False(session.ComeBack(before));
        Assert.Equal(5, session.Frame);
    }

    /// <summary>A picture can still show a frame from which the project has come back. That is no edit which waits for its picture; one that was made before or after it is.</summary>
    [Fact]
    public void HasOnlyGoneFrom_KnowsAnEditFromAnotherFrame()
    {
        var session = new EditSession(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll));
        var seen = session.Document;
        Assert.True(session.HasOnlyGoneFrom(seen));
        session.GoTo(5);
        var between = session.Document;
        session.GoTo(9);
        var last = session.Document;
        Assert.True(session.HasOnlyGoneFrom(seen) && session.HasOnlyGoneFrom(between) && session.HasOnlyGoneFrom(last));
        Assert.True(session.ComeBack(seen));
        Assert.True(session.HasOnlyGoneFrom(seen) && session.HasOnlyGoneFrom(between) && session.HasOnlyGoneFrom(last));

        // Also when somebody goes on from there, and comes back again.
        session.GoTo(7);
        session.Forget(last);
        Assert.True(session.HasOnlyGoneFrom(last));
        Assert.True(session.ComeBack(seen));
        Assert.True(session.HasOnlyGoneFrom(seen) && session.HasOnlyGoneFrom(last));

        session.Do("edge", document => ModelEdits.SetEdgeSize(document, 0, 3));
        Assert.False(session.HasOnlyGoneFrom(seen) || session.HasOnlyGoneFrom(last));
        session.GoTo(5);
        Assert.False(session.HasOnlyGoneFrom(seen));
        Assert.True(session.ComeBack(seen));
        Assert.False(session.HasOnlyGoneFrom(seen) || session.HasOnlyGoneFrom(last));
    }

    /// <summary>Whoever drags through a thousand frames has not to keep them all: only from what was seen last on.</summary>
    [Fact]
    public void Forget_KeepsTheWayBackFromWhatIsSeen()
    {
        var session = new EditSession(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll));
        var first = session.Document;
        session.GoTo(5);
        var seen = session.Document;
        session.GoTo(6);
        session.Forget(seen);
        session.GoTo(7);
        Assert.False(session.ComeBack(first));
        Assert.True(session.ComeBack(seen));
        Assert.Same(seen, session.Document);
    }

    /// <summary>A frame can have been shown twice: with a pose that is in no key, and later without it.</summary>
    [Fact]
    public void ComeBack_AfterThereAndBack_KeepsWhatWasSeenLast()
    {
        var session = new EditSession(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll));
        session.Do("move", document => PoseEdits.SetBone(document, 0, 0, new System.Numerics.Vector3(1, 0, 0), System.Numerics.Quaternion.Identity));
        var posed = session.Document;
        session.GoTo(1);
        session.GoTo(0);
        var (seen, undo) = (session.Document, session.UndoName);
        Assert.NotSame(posed, seen);
        session.GoTo(500);
        Assert.True(session.ComeBack(seen));
        Assert.Same(seen, session.Document);
        Assert.Equal(undo, session.UndoName);
        Assert.True(session.Undo());
        Assert.Same(posed, session.Document);
    }

    [Fact]
    public void Undo_GivesTheSameDocument()
    {
        var first = Small();
        var session = new EditSession(first);
        Assert.False(session.Undo() || session.Redo());
        Assert.Equal((null, null), (session.UndoName, session.RedoName));
        session.Do("回す", d => Nod(d, 1));
        var second = session.Document;
        session.Do("登録", Set);
        var third = session.Document;
        Assert.Equal(("登録", null), (session.UndoName, session.RedoName));

        Assert.True(session.Undo());
        Assert.Same(second, session.Document);
        Assert.Equal(("回す", "登録"), (session.UndoName, session.RedoName));
        Assert.True(session.Undo());
        Assert.Same(first, session.Document);
        Assert.False(session.Undo());

        Assert.True(session.Redo() && session.Redo());
        Assert.Same(third, session.Document);
        Assert.False(session.Redo());
    }

    [Fact]
    public void Redo_AfterNewEdit_IsGone()
    {
        var session = new EditSession(Small());
        session.Do("回す", d => Nod(d, 1));
        session.Undo();
        Assert.Equal("回す", session.RedoName);

        session.Do("回す", d => Nod(d, 2));

        Assert.Null(session.RedoName);
        Assert.False(session.Redo());
    }

    /// <summary>Looking around is no edit: what was undone can still be done again.</summary>
    [Fact]
    public void Redo_AfterLookingAround_IsThere()
    {
        var session = new EditSession(Small());
        session.Do("回す", d => Nod(d, 1));
        session.Do("登録", Set);
        var done = session.Document;
        session.Undo();

        session.Select(d => d.Select(Head, 10));
        session.GoTo(10);

        Assert.True(session.Redo());
        Assert.Same(done, session.Document);
    }

    [Fact]
    public void Gesture_IsOneStep()
    {
        var first = Small();
        var session = new EditSession(first);
        using (session.BeginGesture("ドラッグ"))
        {
            for (var i = 1; i <= 100; i++)
            {
                session.Do("回す", d => Nod(d, i / 100f));
            }

            Assert.Throws<InvalidOperationException>(() => session.BeginGesture("もう1つ"));
            Assert.False(session.Undo() || session.Redo());
        }

        Assert.Equal("ドラッグ", session.UndoName);
        Assert.Equal(Turn(1), session.Document.Models[1].Now.Bones[1].Turn);
        session.Do("回す", d => Nod(d, 2));
        Assert.True(session.Undo());
        Assert.Equal("ドラッグ", session.UndoName);
        Assert.True(session.Undo());
        Assert.Same(first, session.Document);

        // One in which nothing happens leaves everything as it is, also what can be done again.
        session.BeginGesture("何も").Dispose();
        Assert.Equal((null, "ドラッグ"), (session.UndoName, session.RedoName));
    }

    /// <summary>
    /// A key that is dragged against others and back: each edit of a gesture starts from where it began, not from where the key was stopped. Then it was no edit.
    /// </summary>
    [Fact]
    public void Gesture_ThatComesBack_LeavesNothing()
    {
        var session = new EditSession(Small().Select(Head, 10));
        session.Do("回す", d => Nod(d, 1));
        session.Undo();
        var first = session.Document;
        using (session.BeginGesture("ドラッグ"))
        {
            session.Do("移動", d => KeyEdits.Move(d, 10));
            Assert.Equal([0, 19, 20, 40], session.Document.Frames(Head));
            Assert.True(session.IsChanged);
            session.Do("移動", d => KeyEdits.Move(d, 15));
            Assert.Equal([0, 19, 20, 40], session.Document.Frames(Head));
            session.Do("移動", d => KeyEdits.Move(d, -50));
            Assert.Equal([0, 1, 20, 40], session.Document.Frames(Head));
            session.Do("移動", d => KeyEdits.Move(d, 0));
            Assert.Same(first, session.Document);
        }

        Assert.Equal((null, "回す", false), (session.UndoName, session.RedoName, session.IsChanged));

        using (session.BeginGesture("ドラッグ"))
        {
            session.Do("移動", d => KeyEdits.Move(d, 0));
            session.Do("移動", d => KeyEdits.Move(d, 10));
            session.Do("移動", d => KeyEdits.Move(d, 0));
            session.Do("移動", d => KeyEdits.Move(d, 3));
        }

        Assert.Equal([0, 13, 20, 40], session.Document.Frames(Head));
        Assert.Equal(("ドラッグ", null, true), (session.UndoName, session.RedoName, session.IsChanged));
        Assert.True(session.Undo());
        Assert.Same(first, session.Document);
        Assert.False(session.IsChanged);
    }

    /// <summary>What is selected during a gesture is not lost with its next edit. The frame stays, as the edits are meant for it.</summary>
    [Fact]
    public void Gesture_KeepsTheSelection()
    {
        var session = new EditSession(Small().Select(Head, 10));
        using var gesture = session.BeginGesture("ドラッグ");
        session.Do("移動", d => KeyEdits.Move(d, 3));
        session.Select(d => d with { View = d.View with { TimelineWidth = 333 } });
        Assert.Equal([0, 13, 20, 40], session.Document.Frames(Head));

        session.Do("移動", d => KeyEdits.Move(d, 4));

        Assert.Equal((333, 4), (session.Document.View.TimelineWidth, session.Document.Frames(Head).Length));
        Assert.Throws<InvalidOperationException>(() => session.GoTo(5));
        session.Do("移動", d => KeyEdits.Move(d, 0));
        Assert.Equal((333, null, false), (session.Document.View.TimelineWidth, session.UndoName, session.IsChanged));
    }

    [Fact]
    public void Gesture_TellsItsEnd()
    {
        var session = new EditSession(Small());
        var ends = 0;
        session.GestureEnded += () =>
        {
            Assert.False(session.IsInGesture);
            ends++;
        };
        var gesture = session.BeginGesture("ドラッグ");
        session.Do("回す", d => Nod(d, 1));
        Assert.Equal(0, ends);
        gesture.Dispose();
        gesture.Dispose();
        Assert.Equal(1, ends);
        Assert.True(session.Resume(gesture));
        gesture.Dispose();
        Assert.Equal(2, ends);
    }

    [Fact]
    public void Gesture_GoesOnAfterItsEnd()
    {
        var session = new EditSession(Small());
        session.Do("回す", d => Nod(d, 5));
        session.Undo();
        var first = session.Document;
        var gesture = session.BeginGesture("ホイール");
        session.Do("回す", d => Nod(d, 1));
        Assert.False(session.Resume(gesture));
        gesture.Dispose();

        Assert.True(session.Resume(gesture));
        session.Do("回す", d => Nod(d, 2));
        gesture.Dispose();
        Assert.Equal(("ホイール", null), (session.UndoName, session.RedoName));

        // Back at its beginning, though it ended in between.
        Assert.True(session.Resume(gesture));
        session.Do("回す", (PmmDocument d) => d);
        gesture.Dispose();
        Assert.Same(first, session.Document);
        Assert.Equal((null, "回す", false), (session.UndoName, session.RedoName, session.IsChanged));

        Assert.True(session.Resume(gesture));
        session.Do("回す", d => Nod(d, 3));
        gesture.Dispose();
        session.Do("回す", d => Nod(d, 4));
        Assert.False(session.Resume(gesture));
        session.Undo();
        session.Undo();
        Assert.False(session.Resume(gesture));
        Assert.Same(first, session.Document);
    }

    /// <summary>Something else was done and undone: the project is that of its end again, but to go on would leave a redo that brings back less than there was.</summary>
    [Fact]
    public void Gesture_IsOverAfterAnUndo()
    {
        var session = new EditSession(Small());
        var gesture = session.BeginGesture("ホイール");
        session.Do("回す", d => Nod(d, 1));
        gesture.Dispose();
        var end = session.Document;
        session.Do("回す", d => Nod(d, 2));
        session.Undo();
        Assert.Same(end, session.Document);
        Assert.False(session.Resume(gesture));

        // Undone and done again itself.
        session.Undo();
        session.Redo();
        Assert.Same(end, session.Document);
        Assert.False(session.Resume(gesture));
        Assert.Equal("回す", session.RedoName);
    }

    /// <summary>When the steps need more memory than there may be the oldest go, never the latest, and what was undone can all be done again.</summary>
    [Fact]
    public void History_LetsTheOldestGo()
    {
        // Another place for each of 100 keys: more than 12,000 bytes a step.
        var start = WithModel(Small(), 1, m => m with { Bones = m.Bones.SetItem(1, [.. Enumerable.Range(0, 100).Select(i => m.Bones[1][0] with { Frame = i, Place = i == 0 ? 0 : 5000 + i })]) });
        var session = new EditSession(start, limit: 100_000);
        for (var i = 1; i <= 50; i++)
        {
            Edit(i);
        }

        var steps = 0;
        while (session.Undo())
        {
            steps++;
        }

        Assert.InRange(steps, 5, 9);
        Assert.Equal(50 - steps, session.Document.Models[1].Bones[1][7].Move.X);
        Assert.True(session.IsChanged);
        while (session.Redo())
        {
            steps--;
        }

        Assert.Equal((0, 50), (steps, session.Document.Models[1].Bones[1][7].Move.X));

        // One that is larger than all there may be can be taken back all the same.
        session = new EditSession(start, limit: 1);
        Edit(1);
        Edit(2);
        Assert.True(session.Undo());
        Assert.Equal(1, session.Document.Models[1].Bones[1][7].Move.X);
        Assert.False(session.Undo());

        void Edit(int i) => session.Do("動かす", d => WithModel(d, 1, m => m with { Bones = m.Bones.SetItem(1, [.. m.Bones[1].Select(k => k with { Move = new Vector3(i, 0, 0) })]) }));
    }

    /// <summary>Many times there and back: what undo has given back counts no more, so as many steps are kept as if nobody had gone back.</summary>
    [Fact]
    public void History_ToAndFro_CostsNothing()
    {
        var (straight, turning) = (Many(), Many());
        for (var i = 1; i <= 50; i++)
        {
            MoveAll(straight, i);
            MoveAll(turning, i);
            for (var j = 0; j < 4 && turning.Undo(); j++)
            {
            }

            for (var j = 0; j < 4 && turning.Redo(); j++)
            {
            }

            // What is undone for good, too.
            MoveAll(turning, 1000 + i);
            Assert.True(turning.Undo());
        }

        MoveAll(straight, 60);
        MoveAll(turning, 60);
        var steps = StepsBack(straight);
        Assert.InRange(steps, 5, 9);
        Assert.Equal(steps, StepsBack(turning));
    }

    /// <summary>A drag that is given up or comes back to its start is as if it had never been, also when there is no room for another step. One that is kept costs the oldest.</summary>
    [Fact]
    public void History_AGestureThatIsGivenUp_CostsNoStep()
    {
        var session = Many();
        for (var i = 1; i <= 50; i++)
        {
            MoveAll(session, i);
        }

        var steps = StepsBack(session);
        while (session.Redo())
        {
        }

        using (session.BeginGesture("引く"))
        {
            for (var i = 60; i < 90; i++)
            {
                MoveAll(session, i);
            }

            session.Do("引く", (PmmDocument document) => document);
        }

        Assert.Equal(steps, StepsBack(session));
        while (session.Redo())
        {
        }

        Assert.Equal(50, session.Document.Models[1].Bones[1][7].Move.X);
        for (var turn = 0; turn < 20; turn++)
        {
            using (session.BeginGesture("引く"))
            {
                MoveAll(session, 100 + turn);
            }
        }

        Assert.InRange(StepsBack(session), steps - 1, steps + 1);
    }

    /// <summary>Another place for each of 100 keys is more than 12,000 bytes a step.</summary>
    private static EditSession Many() => new(
        WithModel(Small(), 1, m => m with { Bones = m.Bones.SetItem(1, [.. Enumerable.Range(0, 100).Select(i => m.Bones[1][0] with { Frame = i, Place = i == 0 ? 0 : 5000 + i })]) }), limit: 100_000);

    private static void MoveAll(EditSession session, int to) =>
        session.Do("動かす", d => WithModel(d, 1, m => m with { Bones = m.Bones.SetItem(1, [.. m.Bones[1].Select(k => k with { Move = new Vector3(to, 0, 0) })]) }));

    private static int StepsBack(EditSession session)
    {
        var steps = 0;
        while (session.Undo())
        {
            steps++;
        }

        return steps;
    }

    /// <summary>The end of an old gesture must not end the next one.</summary>
    [Fact]
    public void Gesture_EndedTwice()
    {
        var session = new EditSession(Small());
        var first = session.BeginGesture("1");
        first.Dispose();
        using var second = session.BeginGesture("2");
        first.Dispose();
        session.Do("回す", d => Nod(d, 1));
        session.Do("回す", d => Nod(d, 2));
        second.Dispose();

        Assert.True(session.Undo());
        Assert.False(session.Undo());
    }

    [Fact]
    public void UndoToSaved_IsUnchanged()
    {
        var session = new EditSession(Small());
        Assert.False(session.IsChanged);
        session.Do("回す", d => Nod(d, 1));
        Assert.True(session.IsChanged);
        session.MarkSaved();
        Assert.False(session.IsChanged);
        session.Do("回す", d => Nod(d, 2));
        session.Undo();
        Assert.False(session.IsChanged);
        session.Undo();
        Assert.True(session.IsChanged);
        session.Redo();
        Assert.False(session.IsChanged);

        // The same place by another way is not the saved one.
        session.Undo();
        session.Do("回す", d => Nod(d, 1));
        Assert.True(session.IsChanged);
    }

    [Fact]
    public void SelectOnly_IsUnchanged()
    {
        var session = new EditSession(Small());

        session.Select(d => d.Select(Head, 10));
        session.GoTo(12);

        Assert.Equal([10], session.Document.SelectedFrames(Head));
        Assert.False(session.IsChanged);
        Assert.Null(session.UndoName);
        session.Do("削除", KeyEdits.Delete);
        session.Undo();
        Assert.Equal((12, false), (session.Frame, session.IsChanged));
        Assert.Equal([10], session.Document.SelectedFrames(Head));
    }

    [Fact]
    public void FailingChange_ChangesNothing()
    {
        var first = Small();
        var session = new EditSession(first);
        session.Do("回す", d => Nod(d, 1));
        session.Undo();
        var raised = 0;
        session.Changed += (_, _) => raised++;

        Assert.Throws<EditException>(() => session.Do("登録", d => KeyEdits.Register(d, [Head], 600_001, Usual)));
        Assert.ThrowsAny<Exception>(() => session.Do("回す", d => PoseEdits.SetBone(d, 7, 0, default, Quaternion.Identity)));
        Assert.Throws<InvalidOperationException>(() => session.Do("外", (PmmDocument d) =>
        {
            session.Do("中", e => Nod(e, 3));
            return d;
        }));
        using (session.BeginGesture("ドラッグ"))
        {
            Assert.Throws<EditException>(() => session.Do("回す", d => Nod(d, float.NaN)));
        }

        Assert.Same(first, session.Document);
        Assert.Equal((null, "回す", false, 0), (session.UndoName, session.RedoName, session.IsChanged, raised));

        // It still works, and an edit that does nothing is none.
        session.Do("何も", (PmmDocument d) => d);
        Assert.Equal((null, 0), (session.UndoName, raised));
        Assert.True(session.Redo());
    }

    [Fact]
    public void Changed_TellsBeforeAndAfter()
    {
        var session = new EditSession(Small());
        var seen = new List<(PmmDocument Before, PmmDocument After)>();
        session.Changed += (before, after) =>
        {
            Assert.Same(session.Document, after);
            seen.Add((before, after));
        };
        var documents = new List<PmmDocument> { session.Document };
        foreach (var act in new Action[] { () => session.Do("回す", d => Nod(d, 1)), () => session.GoTo(5), () => session.Select(d => d.Select(Head, 10)), () => session.Undo(), () => session.Redo() })
        {
            act();
            documents.Add(session.Document);
        }

        Assert.Equal(documents.Zip(documents.Skip(1)), seen);
        session.MarkSaved();
        session.GoTo(session.Frame);
        Assert.Equal(5, seen.Count);
    }

    /// <summary>What an effect was assigned to comes back with the model.</summary>
    [Fact]
    public void Effects_GoWithTheDocument()
    {
        var effects = new EmmData { Version = 3, Objects = [new EmmObject("Pmd1", false, 1, "a.pmx")], Tabs = [], Warnings = [] };
        var session = new EditSession(Small(), effects);
        var raised = 0;
        session.Changed += (_, _) => raised++;

        session.Do("割り当て", (ProjectContent c) => c with { Effects = c.Effects! with { Objects = [] } });
        Assert.Empty(session.Effects!.Objects);
        Assert.Equal((true, 1), (session.IsChanged, raised));
        session.Do("回す", d => Nod(d, 1));
        Assert.Empty(session.Effects!.Objects);
        session.Undo();
        session.Undo();

        Assert.Same(effects, session.Effects);
        Assert.Null(new EditSession(Small()).Effects);
    }

    [Fact]
    public void GoTo_DropsThePose()
    {
        var session = new EditSession(Small());
        session.GoTo(5);
        session.Do("回す", d => PoseEdits.SetMorph(Nod(d, 1), 1, 1, 0.9f));
        var posed = session.Document;

        session.GoTo(10);
        Assert.Equal((10, 10), (session.Frame, session.Document.Settings.CurrentFrame));
        Assert.Equal((Turn(0.1f), false), (session.Document.Models[1].Now.Bones[1].Turn, session.Document.Models[1].Now.Bones[1].IsEdited));
        Assert.Equal([0, 0.5f], session.Document.Models[1].Now.Morphs);

        // Undo brings it back, at its frame.
        Assert.True(session.Undo());
        Assert.Same(posed, session.Document);
        Assert.True(session.Undo());
        Assert.Equal((5, null, false), (session.Frame, session.UndoName, session.IsChanged));
    }

    /// <summary>All panels follow the motion, and what the user chose stays.</summary>
    [Fact]
    public void GoTo_ShowsTheMotionEverywhere()
    {
        var session = new EditSession(Small());
        var before = session.Document;

        session.GoTo(20);

        var after = session.Document;
        var model = after.Models[1];
        Assert.Equal(new Vector3(2, 1, 4).X, model.Now.Bones[0].Move.X, 3f);
        Assert.Equal(new Vector3(0, 1, 4), model.Now.Bones[0].Move with { X = 0 }, (a, b) => Vector3.Distance(a, b) < 1e-4f);
        Assert.Equal([0, 0.375f], model.Now.Morphs);
        Assert.Equal((true, false), (model.IsVisible, model.Now.Ik[0]));
        var hanging = Assert.Single(model.Now.Parents, p => !p.Parent.IsNone);
        Assert.Equal(new PmmParentNow(15, 50, new PmmBoneRef(0, 1)), hanging);
        Assert.Equal((new Vector3(1.5f, 2.5f, 3.5f), true, new PmmBoneRef(5, 1)), (Halved(after.CameraNow.Position), after.CameraNow.IsPerspectiveOff, after.CameraNow.Follow));
        // With a bone to follow MMD has the position there too, as the recording orders shows.
        Assert.Equal(after.CameraNow.Position, after.CameraNow.Eye);
        Assert.True(after.View.ViewAngle is > 30 and < 77);
        Assert.Equal((new Vector3(0.1f, 0.2f, 0.3f), Vector3.UnitX), (after.LightNow.Color, after.LightNow.Direction));
        Assert.Equal((3, Vector3.UnitZ), (after.GravityNow.Strength, after.GravityNow.Direction));
        Assert.Equal(0.05f, after.Settings.SelfShadowDistance);
        var hat = after.Accessories[0].Now;
        Assert.Equal((false, 48, 4, new Vector3(1, 2, 3), new Vector3(4, 5, 6), new PmmBoneRef(5, 2)), (hat.IsVisible, hat.Transparency, (int)hat.Size, hat.Position, hat.Turn, hat.Parent));
        Assert.Equal(before.Models[1].Now.Bones.Select(b => b.IsSelected), model.Now.Bones.Select(b => b.IsSelected));
        Assert.False(session.IsChanged);
        IsWhole(after);
        session.GoTo(50);
        Assert.False(session.Document.Models[1].IsVisible);
        Assert.Equal(-40, session.Document.CameraNow.Eye.Z);

        // The curves of the camera's position are straight here, so half of the way is half of the time.
        static Vector3 Halved(Vector3 position) => position - new Vector3(0.5f, 0.5f, 0.5f);
    }

    [Fact]
    public void Edit_ThatAddsAProblem_IsRefused()
    {
        var session = new EditSession(Small());
        var nowhere = new PmmBoneRef(9, 0);

        var error = Assert.Throws<EditException>(() => session.Do("追従", d => d with { CameraNow = d.CameraNow with { Follow = nowhere } }));
        Assert.Contains("9 番", error.Message);
        // A model that others hang on: the check looks at them although they did not change.
        Assert.Throws<EditException>(() => session.Do("消す", d => d with
        {
            Models = d.Models.RemoveAt(0), View = d.View with { SelectedModel = 0 }, Settings = d.Settings with { Ranges = [(5, 3)] },
        }));
        Assert.Throws<EditException>(() => session.Select(d => d with { View = d.View with { SelectedModel = 2 } }));
        Assert.Null(session.UndoName);
    }

    /// <summary>A project that leads nowhere from the start can be worked on, also at the bad place itself.</summary>
    [Fact]
    public void Edit_OfAProjectWithProblems_Works()
    {
        var nowhere = new PmmBoneRef(9, 0);
        var document = Small();
        document = document with
        {
            Camera = document.Camera.SetItem(1, document.Camera[1] with { Follow = nowhere, IsSelected = true }),
            View = document.View with { IsEditingCamera = true },
        };
        Assert.NotEmpty(PmmCheck.Problems(document));
        var session = new EditSession(document);

        session.Do("移動", d => KeyEdits.Move(d, 3));
        session.GoTo(13);
        session.Do("登録", d => KeyEdits.Register(d, [new(TrackKind.Camera, 0, 0)], 15, Usual));

        Assert.Equal([13, 15], session.Document.Camera.Where(k => k.Follow == nowhere).Select(k => k.Frame));
        Assert.Throws<EditException>(() => session.Do("別の間違い", d => d with { CameraNow = d.CameraNow with { Follow = new PmmBoneRef(8, 0) } }));
    }

    /// <summary>MMD gives the number of a model that was removed to the next one, and what still hangs on the old one meets that.</summary>
    [Fact]
    public void Edit_ThatGivesABadReferenceAModel_Works()
    {
        var nowhere = new PmmBoneRef(9, 5000);
        var document = Small();
        document = document with { Camera = document.Camera.SetItem(1, document.Camera[1] with { Follow = nowhere }) };
        var session = new EditSession(document);

        session.Do("追加", d => d with
        {
            Models = d.Models.Add(d.Models[1] with { Number = 9 }), Settings = d.Settings with { Ranges = [.. d.Settings.Ranges!.Value, (9, 3)] },
        });

        Assert.Equal(3, session.Document.Models.Length);
        Assert.True(session.Undo());
        Assert.Throws<EditException>(() => session.Do("追従", d => d with { CameraNow = d.CameraNow with { Follow = new PmmBoneRef(9, 4) } }));
    }

    /// <summary>なし and 地面 look the same, but MMD writes them differently, so it is a change like any other.</summary>
    [Fact]
    public void Ground_IsAnotherValueThanNone()
    {
        var session = new EditSession(Small());
        session.GoTo(5);
        session.Do("外部親", d => WithModel(d, 1, m => m with { Now = m.Now with { Parents = m.Now.Parents.SetItem(0, m.Now.Parents[0] with { Parent = PmmBoneRef.Ground }) } }));
        var changed = session.Document;

        session.GoTo(6);

        Assert.Equal(PmmBoneRef.None, session.Document.Models[1].Now.Parents[0].Parent);
        Assert.Equal("フレームの移動", session.UndoName);
        session.Undo();
        Assert.Same(changed, session.Document);

        session.Do("登録", d => KeyEdits.Register(d, [new TrackRef(TrackKind.Display, 1, 0)], 5, Usual));
        Assert.Equal(new PmmParentNow(5, 15, PmmBoneRef.Ground), session.Document.Models[1].Now.Parents[0]);
        Assert.Equal(PmmBoneRef.Ground, Written(session.Document).Models[1].Display[1].Parents[0]);
    }

    /// <summary>Registering what is there already is no edit.</summary>
    [Fact]
    public void Register_Again_IsNoEdit()
    {
        var session = new EditSession(Small());
        session.GoTo(20);
        var tracks = AllTracks(session.Document).ToArray();
        session.Do("登録", d => KeyEdits.Register(d, tracks, 20, Usual));
        session.MarkSaved();
        var first = session.Document;

        session.Do("登録", d => KeyEdits.Register(d, tracks, 20, Usual));
        Assert.Same(first, session.Document);
        Assert.False(session.IsChanged);

        // A camera key has whole degrees, and the panel shows what was registered.
        session.Do("視野角", d => d with { View = d.View with { ViewAngle = 30.4f } });
        session.Do("登録", d => KeyEdits.Register(d, tracks, 20, Usual));
        Assert.Equal(30, session.Document.View.ViewAngle);
        session.GoTo(21);
        Assert.Equal("登録", session.UndoName);
    }

    /// <summary>The quick check finds the same as a full one.</summary>
    [Fact]
    public void Check_OfAnEdit_FindsWhatTheFullOneFinds()
    {
        var good = Small();
        var nowhere = new PmmBoneRef(9, 0);
        PmmDocument Model(Func<PmmModel, PmmModel> change) => WithModel(good, 1, change);
        var hat = good.Accessories[0];
        PmmDocument[] bad =
        [
            Model(m => m with { Number = 0 }), Model(m => m with { IkBones = [77] }), Model(m => m with { ParentableBones = m.ParentableBones.SetItem(0, 77) }),
            Model(m => m with { Panel = m.Panel with { SelectedBone = 77 } }), Model(m => m with { Display = m.Display.SetItem(1, m.Display[1] with { Parents = m.Display[1].Parents.SetItem(0, nowhere) }) }),
            Model(m => m with { Bones = m.Bones.SetItem(1, m.Bones[1].SetItem(0, m.Bones[1][0] with { Frame = -3 })) }),
            good with { Settings = good.Settings with { Ranges = [(0, 3), (7, 3)] } },
            good with { Camera = good.Camera.SetItem(1, good.Camera[1] with { Follow = nowhere }) },
            good with { Accessories = [hat with { Keys = hat.Keys.SetItem(1, hat.Keys[1] with { Parent = nowhere }) }] },
            good with { Accessories = [hat with { Now = hat.Now with { Parent = nowhere } }] },
            good with { Light = good.Light.SetItem(0, good.Light[0] with { Frame = -5 }) }, good with { AccessoryPanel = new PmmAccessoryPanel(4, 0) },
        ];
        Assert.Empty(PmmCheck.Added(good, good));
        foreach (var document in bad)
        {
            Assert.NotEmpty(PmmCheck.Problems(document));
            Assert.Equal(PmmCheck.Problems(document), PmmCheck.Added(good, document));
            Assert.Empty(PmmCheck.Added(document, good));
            Assert.Empty(PmmCheck.Added(document, document));
        }
    }

    /// <summary>Every edit, in any order, gives a project that can be saved and is the same afterwards; undo and redo go the same way back and forth.</summary>
    [Fact]
    public void RandomEdits_AreAlwaysWhole()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            var first = Small();
            var last = KeyEdits.LastFrame;
            if (seed % 2 == 1)
            {
                // Problems that came with the file: what is followed is not there, and a key is too far behind.
                last = 700_000;
                first = WithModel(first, 1, m => m with { Bones = m.Bones.SetItem(1, m.Bones[1].SetItem(3, m.Bones[1][3] with { Frame = last })) });
                first = first with { Camera = first.Camera.SetItem(1, first.Camera[1] with { Follow = new PmmBoneRef(9, 5000) }) };
            }

            var session = new EditSession(first);
            // What undo has to bring back, one entry for each step, and what redo has to.
            var (undo, redo) = (new Stack<PmmDocument>(), new Stack<PmmDocument>());
            for (var step = 0; step < 120; step++)
            {
                var what = $"seed {seed}, step {step}";
                var before = session.Document;
                var isEdit = false;
                switch (random.Next(13))
                {
                    case 0 or 1:
                        isEdit = Try(d => PoseEdits.SetBone(d, random.Next(2), random.Next(4), Vector(random), Quaternion.Normalize(new Quaternion(Vector(random), 1))));
                        break;
                    case 2:
                        isEdit = Try(d => PoseEdits.SetMorph(d, random.Next(2), random.Next(2), random.NextSingle()));
                        break;
                    case 3 or 4 or 5:
                        var tracks = AllTracks(before).Where(_ => random.Next(3) == 0).ToArray();
                        var frame = random.Next(3) == 0 ? Frame(random) : session.Frame;
                        var options = new RegisterOptions(random.Next(2) == 0, random.Next(2) == 0);
                        isEdit = Try(d => KeyEdits.Register(d, tracks, frame, options));
                        break;
                    case 6:
                        isEdit = Try(KeyEdits.Delete);
                        break;
                    case 7:
                        var frames = random.Next(-30, 31);
                        isEdit = Try(d => KeyEdits.Move(d, frames));
                        break;
                    case 8:
                        session.Select(d => AllTracks(d).Aggregate(d, (now, track) => now.Select(track, _ => random.Next(5) == 0)) with
                        {
                            View = d.View with { SelectedModel = random.Next(2), IsEditingCamera = random.Next(2) == 0 },
                        });
                        break;
                    case 9:
                        session.GoTo(Frame(random));
                        // It is a step when undo leads back to before it.
                        if (!ReferenceEquals(before, session.Document) && session.Undo())
                        {
                            if (ReferenceEquals(before, session.Document))
                            {
                                undo.Push(before);
                            }

                            Assert.True(session.Redo());
                        }

                        break;
                    case 12:
                        // Each edit is one of the project at the beginning, whatever came before it.
                        using (session.BeginGesture(what))
                        {
                            for (var i = random.Next(5); i >= 0; i--)
                            {
                                var way = random.Next(-9, 10);
                                PmmDocument Drag(PmmDocument d) => way % 2 == 0 ? KeyEdits.Move(d, way) : PoseEdits.SetMorph(d, 1, 1, way);
                                try
                                {
                                    session.Do(what, Drag);
                                    Assert.Empty(PmmCompare.Differences(Drag(before), session.Document));
                                }
                                catch (EditException)
                                {
                                }
                            }
                        }

                        isEdit = !ReferenceEquals(before, session.Document);
                        break;
                    case 10:
                        Assert.Equal(undo.Count > 0, session.Undo());
                        if (undo.TryPop(out var expected))
                        {
                            Assert.Same(expected, session.Document);
                            redo.Push(before);
                        }

                        break;
                    default:
                        Assert.Equal(redo.Count > 0, session.Redo());
                        if (redo.TryPop(out expected))
                        {
                            Assert.Same(expected, session.Document);
                            undo.Push(before);
                        }

                        break;
                }

                if (isEdit)
                {
                    undo.Push(before);
                    redo.Clear();
                }

                Assert.Empty(PmmCheck.Added(first, session.Document));
                IsWhole(session.Document, what, last);

                bool Try(Func<PmmDocument, PmmDocument> change)
                {
                    try
                    {
                        session.Do(what, change);
                    }
                    catch (EditException)
                    {
                        Assert.Same(before, session.Document);
                    }

                    return !ReferenceEquals(before, session.Document);
                }
            }

            while (session.Undo())
            {
            }

            Assert.Empty(PmmCompare.Differences(undo.Count > 0 ? undo.Last() : session.Document, session.Document));
        }

        static Vector3 Vector(Random random) => new(random.NextSingle(), random.NextSingle() * 10, -random.NextSingle());
        static int Frame(Random random) => random.Next(10) == 0 ? random.Next(KeyEdits.LastFrame + 1) : random.Next(60);
    }
}
