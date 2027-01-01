using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>A motion or a pose out of a file puts the model at once where it has not come by moving. Dragged there in one step, hair and clothes fly about and can stay tangled: so they begin anew.</summary>
public sealed class LoadedPoseTests
{
    private const int Frame = 0;
    private double _seconds;

    private static readonly ImmutableArray<byte> Straight = KeyCurves.ToVmdBone([new(20, 20, 107, 107), new(20, 20, 107, 107), new(20, 20, 107, 107), new(20, 20, 107, 107)], false);

    private static readonly Quaternion Around = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 3);
    private static readonly Vector3 Away = new(8, 0, -6);

    private static PmmDocument WithMotion(PmmDocument document, string bone) => MotionFiles.LoadMotion(document, 0, new VmdData
    {
        ModelName = document.Models[0].Data!.Name,
        Bones = [new VmdTrack<VmdBoneKey>(VmdName.ToWrite(bone, VmdName.TrackSize), [new VmdBoneKey(0, Away, Around, Straight)])],
        Morphs = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [],
    }, Frame, []);

    private static PmmDocument WithPose(PmmDocument document, string bone) => MotionFiles.LoadPose(document, 0, new("", [new(bone, Away, Around)], []));

    /// <summary>As the window shows it while the project stands still.</summary>
    private ProjectPlayer Standing(PhysicsMode mode, Func<PmmDocument, PmmDocument>? edit = null)
    {
        var project = ProjectFiles.Load("physics_2");
        var document = new NowValues(project.Document with { View = project.Document.View with { IsEditingCamera = false, SelectedModel = 0 } }).At(Frame);
        var player = new ProjectPlayer(project.With(edit is null ? document : edit(document)), mode, () => _seconds);
        player.Evaluate(Frame, playing: false, PoseSource.Now);
        return player;
    }

    private static string FirstBone(PmmDocument document) => document.Models[0].Data!.Bones[0].Name;

    private static void Use(ProjectPlayer player, PmmDocument document) => player.Use(player.Physics.Project.With(document));

    /// <summary>The farthest that any bone is from where it belongs, in the next two seconds.</summary>
    private float FarthestFrom(ProjectPlayer expected, ProjectPlayer player)
    {
        var (there, farthest) = (expected.Physics.Project.Models[0].Model.Worlds.ToArray(), 0f);
        for (var i = 0; i < 120; i++)
        {
            _seconds += 1 / 60.0;
            player.Evaluate(Frame, playing: false, PoseSource.Now);
            farthest = Math.Max(farthest, there.Zip(player.Physics.Project.Models[0].Model.Worlds.ToArray(), (a, b) => Vector3.Distance(a.Translation, b.Translation)).Max());
        }

        return farthest;
    }

    [Theory]
    [InlineData(PhysicsMode.Always, false)]
    [InlineData(PhysicsMode.Always, true)]
    [InlineData(PhysicsMode.PlayingOnly, false)]
    [InlineData(PhysicsMode.Trace, false)]
    public void Load_WhileStopped_PutsTheBodiesAnew_AlsoWithUndoAndRedo(PhysicsMode mode, bool isPose)
    {
        PmmDocument Load(PmmDocument document) => isPose ? WithPose(document, FirstBone(document)) : WithMotion(document, FirstBone(document));
        var (before, after, player) = (Standing(mode), Standing(mode, Load), Standing(mode));
        var edit = new EditSession(player.Physics.Project.Document);
        edit.Do("読み込み", (PmmDocument document) => Load(document));
        Use(player, edit.Document);
        Assert.InRange(FarthestFrom(after, player), 0, 0.001f);
        edit.Undo();
        Use(player, edit.Document);
        Assert.InRange(FarthestFrom(before, player), 0, 0.001f);
        edit.Redo();
        Use(player, edit.Document);
        Assert.InRange(FarthestFrom(after, player), 0, 0.001f);
    }

    /// <summary>A bone that is moved by hand draws the hair after it, as before, also after a motion was loaded.</summary>
    [Fact]
    public void MoveByHand_AfterLoading_DrawsTheBodiesAlong()
    {
        var player = Standing(PhysicsMode.Always);
        Use(player, WithMotion(player.Physics.Project.Document, FirstBone(player.Physics.Project.Document)));
        player.Evaluate(Frame, playing: false, PoseSource.Now);
        PmmDocument Move(PmmDocument document) => PoseEdits.SetBone(document, 0, 0, Away + new Vector3(3, 0, 0), Around);
        var expected = Standing(PhysicsMode.Always, document => Move(WithMotion(document, FirstBone(document))));
        Use(player, Move(player.Physics.Project.Document));
        Assert.True(FarthestFrom(expected, player) > 0.1f);
    }

    /// <summary>The calculation of the first picture is given up, and the same edit comes again.</summary>
    [Fact]
    public void Load_GivenUpAndShownLater_PutsTheBodiesAnew()
    {
        PmmDocument Load(PmmDocument document) => WithMotion(document, FirstBone(document));
        var (after, player) = (Standing(PhysicsMode.Always, Load), Standing(PhysicsMode.Always));
        var (last, loaded) = (player.Last!, player.Physics.Project.With(Load(player.Physics.Project.Document)));
        using var cancel = new CancellationTokenSource();
        player.Cancel = cancel.Token;
        cancel.Cancel();
        player.Use(loaded);
        Assert.Throws<OperationCanceledException>(() => player.Evaluate(Frame, playing: false, PoseSource.Now));
        player.Cancel = default;
        player.GoBack(last, loaded);
        Assert.InRange(FarthestFrom(after, player), 0, 0.001f);
    }
}
