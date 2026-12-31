using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>How long the timeline takes with a large project. Alone, because other tests at the same time would be measured too.</summary>
[Collection(nameof(EditCostTests))]
public sealed class TimelineCostTests
{
    /// <summary>100,000 keys in eleven models, all of the shown one selected: painting, and painting after each kind of step that the user makes again and again.</summary>
    [Theory]
    [InlineData(1f, SideColumn.Wide)]
    [InlineData(2f, SideColumn.Wide)]
    [InlineData(1f, 595)]
    [InlineData(2f, 595)]
    public void Paint_LargeProject_Under8ms(float scale, int width)
    {
        var document = EditCostTests.Large(models: 11, keysPerBone: 76);

        // On every frame, so that the picture is as full as it can be.
        document = document with { Models = [.. document.Models.Select(m => m with { Bones = [.. m.Bones.Select(keys => keys.Select((key, i) => key with { Frame = i }).ToImmutableArray())] })] };
        Assert.True(document.Models.Sum(m => m.Bones.Sum(b => b.Length)) > 100_000);
        document = KeySelection.Keys(document, [.. EditRules.TracksShown(document)], 0, KeyEdits.LastFrame, SelectMode.Only);

        // As in the usual window of 1280 x 800, with the timeline as MMD has it at first, and as wide as in the recordings.
        using var hand = new TimelineHand(document, scale, width - 17, 480);
        using var picture = new Bitmap(hand.View.Width, hand.View.Height);
        hand.ClickName(TimelineTexts.Bones);
        Measure("closed groups", i => hand.View.FirstFrame = i % 30);
        hand.ClickName(TimelineTexts.Bones, isMark: true);
        Assert.True(hand.View.Rows.Length > 100);
        Assert.Contains(hand.View.Rows, r => r.IsSelected);
        Measure("paint", _ => { });
        var (view, marks) = (hand.View, 0);
        Span<KeyMarks> row = stackalloc KeyMarks[view.Places.Frames];
        for (var i = view.FirstRow; i < view.FirstRow + view.Places.Rows; i++)
        {
            RowMarks.Read(document, view.Rows[i], view.FirstFrame, row);
            marks += row.Length - row.Count(KeyMarks.None);
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{marks} marks");
        Assert.True(marks > view.Places.Rows * view.Places.Frames * 0.85, $"{marks}");
        Measure("scroll frames", i => hand.View.FirstFrame = i % 30);
        Measure("scroll rows", i => hand.View.FirstRow = i % 90);
        Measure("step a frame", i => hand.View.ShowFrame(i % 20));
        (hand.View.FirstRow, hand.View.FirstFrame) = (0, 0);
        var bone = hand.View.Rows.First(r => r.IsMember).Name;
        hand.Down(bone, 0);
        Measure("drag all keys", i => hand.MoveTo(bone, 1 + (i % 9)));
        Assert.True(hand.View.GiveUp());
        Measure("other project", i => hand.Edit.GoTo(i + 1));

        void Measure(string name, Action<int> step)
        {
            var times = Enumerable.Range(0, 201).Select(i =>
            {
                var watch = Stopwatch.StartNew();
                step(i);
                var before = watch.Elapsed;
                hand.View.DrawToBitmap(picture, new Rectangle(default, hand.View.Size));
                return (All: watch.Elapsed.TotalMilliseconds, Step: before.TotalMilliseconds);
            }).OrderBy(t => t.All).ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine($"{name}: {times[100].All:F2} ms, at most {times[^1].All:F2}; before the painting {times[100].Step:F2}");

            // To go to another frame costs an edit of its own, which another test measures.
            var median = name == "other project" ? times.Select(t => t.All - t.Step).Order().ElementAt(100) : times[100].All;
            Assert.True(median < 8, $"{name}: {median} ms");
        }
    }
}
