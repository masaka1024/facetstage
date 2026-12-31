using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using PmmWriter = FacetStage.Formats.PmmWriter;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>Projects to be edited, and short ways to say what is in them.</summary>
internal static class EditProjects
{
    public static readonly RegisterOptions Usual = new(SetsCurves: true, WithPhysics: true);
    private static readonly Curve Bent = new(1, 2, 3, 4), Steep = new(5, 6, 7, 8);

    /// <summary>Bones of all kinds: one with an IK, one that physics moves.</summary>
    internal static ModelData Doll { get; } = new()
    {
        Name = "人形",
        Bones =
        [
            new Bone { Name = "センター", Flags = BoneFlags.Movable }, new Bone { Name = "頭" }, new Bone { Name = "足ＩＫ", Flags = BoneFlags.Ik | BoneFlags.Movable }, new Bone { Name = "髪" },
        ],
        IkOrder = [2],
        Morphs = [new Morph { Name = "笑い", Panel = 3 }, new Morph { Name = "怒り", Panel = 1 }],
        RigidBodies =
        [
            new RigidBody("頭", "", 1, 0, 0, 0, Vector3.One, default, default, 1, 0, 0, 0, 0, Mode: 0),
            new RigidBody("髪", "", 3, 0, 0, 0, Vector3.One, default, default, 1, 0, 0, 0, 0, Mode: 1),
        ],
    };

    /// <summary>
    /// Keys in every kind of track, all with other values, at frame 0 and nothing selected. The numbers of the models are 0 and 5, the second is worked on: its
    /// head has keys at 0, 10, 20 and 40, set in this order.
    /// </summary>
    public static PmmDocument Small()
    {
        var project = new Project { Models = { Model(0), Model(5) } };
        var model = project.Models[1];
        model.Bone("センター", new BoneKey(0, new Vector3(0, 1, 0), Quaternion.Identity), new BoneKey(30, new Vector3(3, 1, 6), Turn(0.5f)) { X = Bent });
        model.Bone("頭", new BoneKey(10, default, Turn(0.1f)) { R = Bent }, new BoneKey(20, default, Turn(0.2f)) { R = Steep }, new BoneKey(40, default, Turn(0.4f)) { R = Bent, PhysicsOff = true });
        model.Bone("足ＩＫ", new BoneKey(25, new Vector3(1, 2, 3), Quaternion.Identity), new BoneKey(600_000, new Vector3(2, 2, 3), Quaternion.Identity));
        model.Morph("怒り", new MorphKey(10, 0.5f), new MorphKey(30, 0.25f));
        model.Display(0);
        model.Display(15, ikOff: ["足ＩＫ"], parents: ("足ＩＫ", new Parent(0, 1)));
        model.Display(50, visible: false);
        project.Camera.Add(new CameraKey(10, -20, new Vector3(1, 2, 3), new Vector3(0.1f, 0.2f, 0.3f)) { Follow = new Parent(5, 1), Perspective = false, ViewAngle = 77, L = Bent });
        project.Camera.Add(new CameraKey(30, -40, new Vector3(3, 4, 5), new Vector3(0.3f, 0.2f, 0.1f)) { L = Steep });
        project.Light.Add(new LightKey(11, new Vector3(0.1f, 0.2f, 0.3f), Vector3.UnitX));
        project.Gravity.Add(new GravityKey(12, 3, Vector3.UnitZ));
        project.SelfShadow.Add(new SelfShadowKey(13, 2, 0.05f));
        var hat = new ProjectAccessory(@"C:\a\hat.x");
        hat.Keys.Add(new AccessoryKey(5, new Vector3(1, 2, 3), new Vector3(4, 5, 6), 7) { Visible = false, Transparency = 33, Parent = new Parent(5, 2) });
        hat.Keys.Add(new AccessoryKey(25, new Vector3(3, 2, 1), default, 3) { Transparency = 53 });
        project.Accessories.Add(hat);
        var document = PmmFiles.Read(Tool.Write(project), _ => Doll);
        return document with { View = document.View with { SelectedModel = 1, IsEditingCamera = false } };

        static ProjectModel Model(int number) => new(new ModelInfo(Doll), $@"C:\{number}.pmx") { Number = number };
    }

    public static Quaternion Turn(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);

    /// <summary>Of the second model of <see cref="Small"/>.</summary>
    public static TrackRef Bone(int item) => new(TrackKind.Bone, 1, item);

    public static readonly TrackRef Centre = Bone(0), Head = Bone(1), Foot = Bone(2), Hair = Bone(3);

    public static IEnumerable<TrackRef> AllTracks(PmmDocument document) =>
    [
        .. document.Models.SelectMany((m, i) => (IEnumerable<TrackRef>)
        [
            .. m.Bones.Select((_, b) => new TrackRef(TrackKind.Bone, i, b)), .. m.Morphs.Select((_, b) => new TrackRef(TrackKind.Morph, i, b)), new(TrackKind.Display, i, 0),
        ]),
        new(TrackKind.Camera, 0, 0), new(TrackKind.Light, 0, 0), new(TrackKind.SelfShadow, 0, 0), new(TrackKind.Gravity, 0, 0),
        .. document.Accessories.Select((_, i) => new TrackRef(TrackKind.Accessory, i, 0)),
    ];

    public static IReadOnlyList<PmmKey> Keys(this PmmDocument document, TrackRef track) => track.Kind switch
    {
        TrackKind.Bone => document.Models[track.Owner].Bones[track.Item],
        TrackKind.Morph => document.Models[track.Owner].Morphs[track.Item],
        TrackKind.Display => document.Models[track.Owner].Display,
        TrackKind.Camera => document.Camera,
        TrackKind.Light => document.Light,
        TrackKind.SelfShadow => document.SelfShadow,
        TrackKind.Gravity => document.Gravity,
        TrackKind.Accessory => document.Accessories[track.Owner].Keys,
        _ => throw new ArgumentException($"{track}"),
    };

    public static int[] Frames(this PmmDocument document, TrackRef track) => [.. document.Keys(track).Select(k => k.Frame)];

    public static int[] SelectedFrames(this PmmDocument document, TrackRef track) => [.. document.Keys(track).Where(k => k.IsSelected).Select(k => k.Frame)];

    /// <summary>Selects just these keys of a track, and leaves the other tracks as they are.</summary>
    public static PmmDocument Select(this PmmDocument document, TrackRef track, params int[] frames) => document.Select(track, k => frames.Contains(k.Frame));

    public static PmmDocument Select(this PmmDocument document, TrackRef track, Func<PmmKey, bool> isSelected)
    {
        return track.Kind switch
        {
            TrackKind.Bone => WithModel(document, track.Owner, m => m with { Bones = m.Bones.SetItem(track.Item, Changed(m.Bones[track.Item])) }),
            TrackKind.Morph => WithModel(document, track.Owner, m => m with { Morphs = m.Morphs.SetItem(track.Item, Changed(m.Morphs[track.Item])) }),
            TrackKind.Display => WithModel(document, track.Owner, m => m with { Display = Changed(m.Display) }),
            TrackKind.Camera => document with { Camera = Changed(document.Camera) },
            TrackKind.Light => document with { Light = Changed(document.Light) },
            TrackKind.SelfShadow => document with { SelfShadow = Changed(document.SelfShadow) },
            TrackKind.Gravity => document with { Gravity = Changed(document.Gravity) },
            _ => document with { Accessories = document.Accessories.SetItem(track.Owner, document.Accessories[track.Owner] with { Keys = Changed(document.Accessories[track.Owner].Keys) }) },
        };

        ImmutableArray<T> Changed<T>(ImmutableArray<T> keys) where T : PmmKey => [.. keys.Select(k => (T)((PmmKey)k with { IsSelected = isSelected(k) }))];
    }

    public static PmmDocument WithModel(PmmDocument document, int index, Func<PmmModel, PmmModel> change) =>
        document with { Models = document.Models.SetItem(index, change(document.Models[index])) };

    /// <summary>The same model with other bodies.</summary>
    public static ModelData WithBodies(ModelData data, params RigidBody[] bodies) =>
        new() { Name = data.Name, Bones = data.Bones, IkOrder = data.IkOrder, Morphs = data.Morphs, DisplayFrames = data.DisplayFrames, RigidBodies = bodies };

    /// <summary>The user works on the camera, the light, the accessories and so on.</summary>
    public static PmmDocument InCameraMode(this PmmDocument document) => document with { View = document.View with { IsEditingCamera = true } };

    public static PmmDocument Written(PmmDocument document)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        stream.Position = 0;
        return PmmReader.Read(stream, name => document.Models.FirstOrDefault(m => m.File.Text == name)?.Data);
    }

    /// <summary>It can be saved, and is the same when it is opened again. Each track has its keys in order and one at the beginning.</summary>
    public static void IsWhole(PmmDocument document, string what = "", int last = KeyEdits.LastFrame)
    {
        var again = Written(document);
        var differences = PmmCompare.Differences(document, again);
        Assert.True(differences.IsEmpty, $"{what}: {string.Join(", ", differences.Take(5))}");
        Assert.DoesNotContain(again.Warnings, w => w.Contains("キー"));
        foreach (var track in AllTracks(document))
        {
            var frames = document.Frames(track);
            Assert.True(frames[0] == 0 && frames.Zip(frames.Skip(1)).All(p => p.First < p.Second) && frames[^1] <= last, $"{what}: {track} {string.Join(",", frames)}");
        }
    }
}
