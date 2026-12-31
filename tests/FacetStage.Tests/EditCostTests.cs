using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>What edits of a large project cost in time and memory. Alone, because other tests at the same time would be measured too.</summary>
[Collection(nameof(EditCostTests))]
[CollectionDefinition(nameof(EditCostTests), DisableParallelization = true)]
public sealed class EditCostTests
{
    /// <summary>100,000 keys, and a thousand edits that each keep what was before.</summary>
    [Fact]
    public void ThousandEdits_StayUnder100MB()
    {
        var session = new EditSession(Large(models: 11, keysPerBone: 75));
        var tracks = session.Document.Models[1].Bones.Length;
        var before = GC.GetTotalMemory(forceFullCollection: true);

        for (var i = 0; i < 1000; i++)
        {
            var (bone, frame) = (i % tracks, 1 + (i * 7 % 2000));
            session.GoTo(frame);
            session.Do("回す", d => PoseEdits.SetBone(d, 1, bone, default, Turn(i * 0.001f)));
            session.Do("登録", d => KeyEdits.Register(d, [Bone(bone)], frame, Usual));
        }

        var bytes = GC.GetTotalMemory(forceFullCollection: true) - before;
        TestContext.Current.TestOutputHelper!.WriteLine($"{bytes / 1e6:F1} MB");
        Assert.InRange(bytes, 0, 100_000_000);
        IsWhole(session.Document);
        for (var i = 0; i < 2000; i++)
        {
            Assert.True(session.Undo());
        }

        Assert.False(session.Undo());
        Assert.False(session.IsChanged);
    }

    /// <summary>
    /// What a user can do at most with these 100,000 keys: all bones of a motion that was captured frame by frame are registered again and again, and the curves of all keys of a model are changed.
    /// The history then lets its oldest steps go, so that the memory of the PC is not used up; and no edit takes so long that it is felt as waiting.
    /// </summary>
    [Fact]
    public void LargestEdits_StayWithinTheLimit()
    {
        const int bones = 120;
        var document = Large(models: 11, keysPerBone: 10);
        var key = document.Models[1].Bones[0][1];
        var place = 1_000_000;
        ImmutableArray<PmmBoneKey> dense() => [.. Enumerable.Range(0, 750).Select(k => key with { Frame = k, Turn = Turn(k * 0.01f), Place = k == 0 ? 0 : place++, IsSelected = true })];
        var session = new EditSession(WithModel(document, 1, m => m with { Bones = [.. Enumerable.Range(0, bones).Select(_ => dense())] }));
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var all = Enumerable.Range(0, bones).Select(Bone).ToArray();
        var registering = Times(1000, i => session.Do("登録", d => KeyEdits.Register(d, all, 700 + i, Usual)));
        var registered = GC.GetTotalMemory(forceFullCollection: true) - before;
        session.Select(d => KeySelection.Keys(d, all, 0, 2000, SelectMode.Only));
        var curves = Times(200, i => session.Do("曲線", d => CurveEdits.Set(d, CurveTarget.All, new KeyCurve((byte)(i % 100), 20, 107, 107))));
        var bytes = GC.GetTotalMemory(forceFullCollection: true) - before;
        TestContext.Current.TestOutputHelper!.WriteLine($"register all: {registering:F2} ms, {registered / 1e6:F0} MB for 1000; curves of all: {curves:F2} ms, {bytes / 1e6:F0} MB after 200 more");
        Assert.InRange(bytes, 0, 1_500_000_000);
        Assert.InRange(registering, 0, 50);
        Assert.InRange(curves, 0, 150);
        Assert.True(session.Undo());
        IsWhole(session.Document);

        static double Times(int count, Action<int> act) => Enumerable.Range(0, count).Select(i =>
        {
            var watch = Stopwatch.StartNew();
            act(i);
            return watch.Elapsed.TotalMilliseconds;
        }).Order().ElementAt(count / 2);
    }

    /// <summary>Task 4 wants an edit on the screen within 5 ms, of which this is the part before the drawing.</summary>
    [Fact]
    public void Edit_OfElevenModels_IsQuick()
    {
        var session = new EditSession(Large(models: 11, keysPerBone: 75));
        foreach (var (name, act) in new (string, Action<int>)[]
        {
            ("pose", i => session.Do("回す", d => PoseEdits.SetBone(d, 1, 3, default, Turn(i * 0.01f)))),
            ("register one", i => session.Do("登録", d => KeyEdits.Register(d, [Bone(3)], i + 1, Usual))),
            ("register all bones", i => session.Do("登録", d => KeyEdits.Register(d, [.. Enumerable.Range(0, 120).Select(Bone)], i + 1, Usual))),
            ("move", _ => session.Do("移動", d => KeyEdits.Move(d, 1))),
            ("delete", _ => session.Do("削除", KeyEdits.Delete)),
            ("go", i => session.GoTo(i + 5)),
        })
        {
            var times = Enumerable.Range(0, 101).Select(i =>
            {
                var watch = Stopwatch.StartNew();
                act(i);
                return watch.Elapsed.TotalMilliseconds;
            }).Order().ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine($"{name}: {times[50]:F3} ms, at most {times[^1]:F3}");
            Assert.True(times[50] < 5, $"{name}: {times[50]} ms");
        }

        var full = Stopwatch.StartNew();
        PmmCheck.Problems(session.Document);
        TestContext.Current.TestOutputHelper!.WriteLine($"check of everything: {full.Elapsed.TotalMilliseconds:F3} ms");
    }

    /// <summary>
    /// What changes many keys at once, in twenty models. First with the 9,000 keys that a model has in a large film, then with a million: a motion of five minutes that was captured frame by frame.
    /// All keys of the model are selected. The window stands still meanwhile, so it has to be over before the user wonders.
    /// </summary>
    [Theory]
    [InlineData(75, 100)]
    [InlineData(9000, 1500)]
    public void Batches_AreOverSoon(int keysPerBone, int limit)
    {
        var document = Large(models: 20, keysPerBone: 75);
        var key = document.Models[1].Bones[0][1];
        var place = 1_000_000;

        // Every tenth key is needless.
        document = WithModel(document, 1, m => m with
        {
            Bones = [.. m.Bones.Select(_ => Enumerable.Range(0, keysPerBone).Select(k => key with { Frame = k, Turn = Turn(k % 10 < 3 ? 0 : k * 0.01f), Place = k == 0 ? 0 : place++ }).ToImmutableArray())],
        });
        document = KeyRanges.SelectAll(document, _ => true);
        var copy = KeyClipboard.Copy(document);
        var one = new Vector3(1, 2, 3);
        foreach (var (name, change) in new (string, Func<PmmDocument, PmmDocument>)[]
        {
            ("copy", d =>
            {
                KeyClipboard.Copy(d);
                return KeySelection.None(d);
            }),
            ("paste over", d => copy.Paste(d, 1, PasteKind.Same)), ("paste behind", d => copy.Paste(d, keysPerBone, PasteKind.Same)),
            ("columns", d => KeyRanges.SelectColumns(KeySelection.Keys(d, [Bone(3)], 0, keysPerBone, SelectMode.Only))), ("range", d => KeyRanges.Select(d, KeyRanges.Targets(d)[0], 0, keysPerBone / 2)),
            ("shrink", d => KeyBatches.Scale(d, 0, keysPerBone, 0.5m)), ("grow", d => KeyBatches.Scale(d, 0, keysPerBone, 1.5m)), ("insert", d => KeyBatches.InsertFrame(d, 1, KeyParts.Bones)),
            ("remove", d => KeyBatches.RemoveFrame(d, 1, KeyParts.Bones)), ("needless", d => KeyBatches.RemoveNeedless(d, out _)),
            ("correct", d => KeyCorrections.Correct(d, one, one, one, one)),
        })
        {
            var times = Enumerable.Range(0, 5).Select(_ =>
            {
                var session = new EditSession(document);
                var watch = Stopwatch.StartNew();
                session.Do(name, change);
                var time = watch.Elapsed.TotalMilliseconds;
                Assert.NotSame(document, session.Document);
                return time;
            }).Order().ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine($"{name}: {times[2]:F1} ms, at most {times[^1]:F1}");
            Assert.True(times[2] < limit, $"{name}: {times[2]} ms");
        }
    }

    /// <summary>Models with 120 bones, as they usually are. Their files are missing, which makes no difference here.</summary>
    internal static PmmDocument Large(int models, int keysPerBone)
    {
        var small = Small();
        var model = small.Models[1];
        var key = model.Bones[1][1];
        const int bones = 120;
        var place = 1000;
        return small with
        {
            Models =
            [
                .. Enumerable.Range(0, models).Select(n => model with
                {
                    Number = n,
                    Data = null,
                    BoneNames = [.. Enumerable.Range(0, bones).Select(i => (Cp932Text)$"ボーン{i}")],
                    Bones = [.. Enumerable.Range(0, bones).Select(i => Enumerable.Range(0, keysPerBone).Select(k => key with { Frame = k * 31, Turn = Turn(k * 0.01f), Place = k == 0 ? 0 : place++ }).ToImmutableArray())],
                    IkBones = [],
                    ParentableBones = [-1],
                    Display = [new PmmDisplayKey(0, true, [], [PmmBoneRef.None], false)],
                    Now = new PmmModelNow([.. Enumerable.Repeat(new PmmBoneNow(default, Quaternion.Identity, false, false, false), bones)], model.Now.Morphs, [], [new PmmParentNow(0, 0, PmmBoneRef.None)]),
                }),
            ],
            Settings = small.Settings with { Ranges = [.. Enumerable.Range(0, models).Select(n => (n, 3))] },
        };
    }
}
