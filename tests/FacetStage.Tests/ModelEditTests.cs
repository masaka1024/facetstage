using System.Text;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>What is in a project, and the steps from key to key.</summary>
public sealed class ModelEditTests
{
    private static PmmDocument Small { get; } = EditProjects.Small();

    /// <summary>MMD saved it right after it was started, and after 新規.</summary>
    [Fact]
    public void New_IsWhatMmdSaves()
    {
        var recording = EditRecordings.Get("new_project");
        foreach (var saved in new[] { recording.After, recording.Project("after_2") })
        {
            Assert.Empty(PmmCompare.Differences(saved, ModelEdits.NewProject()));
        }

        EditProjects.IsWhole(ModelEdits.NewProject());
    }

    /// <summary>Each is a project of its own: an edit of one never gets into the other.</summary>
    [Fact]
    public void New_IsAnotherOneEachTime() => Assert.False(ModelEdits.NewProject().IsOfSameProject(ModelEdits.NewProject()));

    /// <summary>With bones selected their keys count, else all that the timeline shows; in camera mode those of the camera and so on.</summary>
    [Fact]
    public void Steps_GoFromKeyToKey()
    {
        // Head: 0, 10, 20 and 40.
        var head = Selected(1);
        Assert.Equal((10, 20, 40, null), (FrameSteps.NextKey(head, 0), FrameSteps.NextKey(head, 15), FrameSteps.NextKey(head, 20), FrameSteps.NextKey(head, 40)));
        Assert.Equal((20, 0, null), (FrameSteps.KeyBefore(head, 40), FrameSteps.KeyBefore(head, 7), FrameSteps.KeyBefore(head, 0)));

        // The centre has one at 30 in between, the display at 15 and 50, the foot at 25.
        var none = Selected();
        int[] ways = [.. Way(none)];
        Assert.Equal([10, 15, 20, 25, 30, 40, 50, 600_000], ways);
        Assert.Equal([5, 10, 11, 12, 13, 25, 30], Way(none.InCameraMode()));
        Assert.Equal(600_000, FrameSteps.LastKey(none));
        Assert.Equal((null, 0), (FrameSteps.NextKey(ModelEdits.NewProject(), 0), FrameSteps.LastKey(ModelEdits.NewProject())));

        static IEnumerable<int> Way(PmmDocument document)
        {
            for (var frame = FrameSteps.NextKey(document, 0); frame is { } at; frame = FrameSteps.NextKey(document, at))
            {
                yield return at;
            }
        }

        static PmmDocument Selected(params int[] bones) => EditProjects.WithModel(Small, 1, m => m with
        {
            Now = m.Now with { Bones = [.. m.Now.Bones.Select((b, i) => b with { IsSelected = bones.Contains(i) })] },
        });
    }
}
