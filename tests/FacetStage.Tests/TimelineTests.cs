using System.Collections.Immutable;
using System.Drawing;
using System.Text.Json;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>The timeline without the window around it: its rows, where things are, what the mouse does, and what is to be seen.</summary>
public sealed class TimelineTests
{
    private const int Shift = TimelineHand.Shift, Ctrl = TimelineHand.Ctrl;

    private static readonly JsonSerializerOptions Fields = new() { IncludeFields = true };

    private static readonly TrackRef Angry = new(TrackKind.Morph, 1, 1), Display = new(TrackKind.Display, 1, 0);

    /// <summary>The one that <see cref="Small"/> has, with its bones in groups: センター in the first, 頭 and 足ＩＫ in 体, 髪 in none.</summary>
    private static PmmDocument Grouped(params bool[] open)
    {
        var document = Small();
        return WithModel(document, 1, m => m with
        {
            Data = With(m.Data!,
            [
                new DisplayFrame("Root", "", true, [new DisplayElement(false, 0)]),
                new DisplayFrame("表情", "", true, [new DisplayElement(true, 0), new DisplayElement(true, 1)]),
                new DisplayFrame("体", "", false, [new DisplayElement(false, 1), new DisplayElement(false, 2)]),
            ]),
            Panel = m.Panel with { OpenFrames = open.Length == 4 ? [.. open] : [false, false, false, true] },
        });
    }

    private static ModelData With(ModelData model, DisplayFrame[] frames) =>
        new() { Name = model.Name, Bones = model.Bones, IkOrder = model.IkOrder, Morphs = model.Morphs, RigidBodies = model.RigidBodies, DisplayFrames = frames };

    /// <summary>Two arrays in a tuple are the same for the test framework only when they are one.</summary>
    private static void AllEqual<T>(T expected, T actual) => Assert.Equal(JsonSerializer.Serialize(expected, Fields), JsonSerializer.Serialize(actual, Fields));

    private static string[] Names(IEnumerable<TimelineRow> rows) => [.. rows.Select(r => (r.IsGroup ? r.IsOpen ? "-" : "+" : r.IsMember ? "  " : " ") + r.Name)];

    // Rows

    /// <summary>The project of the picture 左上.png of MMD's own timeline.</summary>
    [Fact]
    public void Rows_FollowTheDisplayFrames()
    {
        var miku = EditRecordings.StartOf("move_onto").Before;
        var rows = TimelineRows.Of(miku);
        Assert.Equal(
        [
            " センター", " 表示・IK・外親", "+表情", "-ＩＫ", "  ﾈｸﾀｲＩＫ", "  左髪ＩＫ", "  右髪ＩＫ", "  左足ＩＫ", "  右足ＩＫ", "  左つま先ＩＫ", "  右つま先ＩＫ",
            "-体(上)", "  上半身", "  首", "  頭", "  左目", "  右目", "  両目", "  ﾈｸﾀｲ１", "  ﾈｸﾀｲ２", "  ﾈｸﾀｲ３", "+髪", "+腕", "+指", "-体(下)",
        ], Names(rows).Take(25));
        Assert.Equal("+" + TimelineTexts.InNoGroup, Names(rows)[^1]);

        // What is in no group is reached too; so each bone stands in a row, and each only once.
        AllOnce(miku);

        // IA has two bones in its first group. Both are to be seen without opening anything.
        var ia = PmmFiles.ReadUserFile("check_ia.pmm");
        ia = ia with { View = ia.View with { IsEditingCamera = false, SelectedModel = 0 } };
        Assert.Equal([" " + ia.Models[0].BoneNames[0].Text, " " + ia.Models[0].BoneNames[1].Text, " 表示・IK・外親", "+表情", "+ＩＫ", "+体(上)", "+髪"], Names(TimelineRows.Of(ia)).Take(7));
        AllOnce(ia);

        static void AllOnce(PmmDocument document)
        {
            var tracks = TimelineRows.Of(document).Where(r => !r.IsMember).SelectMany(r => r.Tracks).ToArray();
            Assert.Equal(EditRules.TracksShown(document).ToHashSet(), [.. tracks]);
            Assert.Equal(tracks.Length, tracks.Distinct().Count());
        }
    }

    [Fact]
    public void Rows_CameraMode()
    {
        var document = Small().InCameraMode();
        var rows = TimelineRows.Of(document);
        Assert.Equal([" カメラ", " 照明", " セルフ影", " 重力", " " + document.Accessories[0].Name.Text], Names(rows));
        Assert.Equal(EditRules.TracksShown(document), rows.Select(r => Assert.Single(r.Tracks)));
        Assert.DoesNotContain(rows, r => r.IsSelected);
        Assert.Equal("照明", Assert.Single(TimelineRows.Of(document, TimelineMarks.None with { Chosen = new(TrackKind.Light, 0, 0) }), r => r.IsSelected).Name);
    }

    [Fact]
    public void Rows_WithoutTheModelFile_AreAllThere()
    {
        var document = WithModel(Small(), 1, m => m with { Data = null });
        var rows = TimelineRows.Of(document);
        Assert.Equal([" 表示・IK・外親", "+表情", "+" + TimelineTexts.Bones], Names(rows));
        Assert.Equal(EditRules.TracksShown(document).ToHashSet(), [.. rows.SelectMany(r => r.Tracks)]);
        Assert.Empty(TimelineRows.Of(document with { Models = [], View = document.View with { SelectedModel = 3, IsEditingCamera = true } }).Where(r => r.IsGroup));
    }

    /// <summary>The PMM has "?" for what Shift_JIS lacks; the user sees the name of the model file.</summary>
    [Fact]
    public void Rows_ShowTheNameOfTheModel()
    {
        var document = Grouped();
        var data = document.Models[1].Data!;
        var bones = data.Bones.Select((b, i) => i == 1 ? new Bone { Name = "뼈" } : b).ToArray();
        document = WithModel(document, 1, m => m with
        {
            Data = new ModelData { Bones = bones, Morphs = data.Morphs, DisplayFrames = data.DisplayFrames, IkOrder = data.IkOrder }, BoneNames = m.BoneNames.SetItem(1, "?"),
        });
        Assert.Contains("  뼈", Names(TimelineRows.Of(document)));
    }

    /// <summary>A file has one mark for each group, 255 at most. All others are kept beside it, so that nothing is written that MMD does not expect.</summary>
    [Fact]
    public void Groups_OpenAndClose()
    {
        var document = Grouped(false, false, false, false);
        var rows = TimelineRows.Of(document);
        Assert.Equal([" センター", " 表示・IK・外親", "+表情", "+体", "+" + TimelineTexts.InNoGroup], Names(rows));
        var (opened, marks) = TimelineRows.SetOpen(document, TimelineMarks.None, rows[3].Group, true);
        Assert.Equal((4, true), (opened.Models[1].Panel.OpenFrames.Length, opened.Models[1].Panel.OpenFrames[3]));
        Assert.Same(TimelineMarks.None, marks);
        Assert.Equal(["-体", "  頭", "  足ＩＫ", "+" + TimelineTexts.InNoGroup], Names(TimelineRows.Of(opened)).Skip(3));

        (var same, marks) = TimelineRows.SetOpen(document, marks, rows[4].Group, true);
        Assert.Same(document, same);
        Assert.Equal(["-" + TimelineTexts.InNoGroup, "  髪"], Names(TimelineRows.Of(document, marks)).Skip(4));
        (_, marks) = TimelineRows.SetOpen(document, marks, rows[4].Group, false);
        Assert.Equal(5, TimelineRows.Of(document, marks).Length);

        // The other model has its own.
        Assert.False(opened.Models[0].Panel.OpenFrames.Any(o => o));

        var many = WithModel(document, 1, m => m with
        {
            Data = With(m.Data!, [m.Data!.DisplayFrames[0], .. Enumerable.Range(0, 300).Select(i => new DisplayFrame($"枠{i}", "", false, [new DisplayElement(false, 1)]))]),
            Panel = m.Panel with { OpenFrames = [.. new bool[255]] },
        });
        rows = TimelineRows.Of(many);
        var last = rows.Single(r => r.Name == "枠299");
        (many, marks) = TimelineRows.SetOpen(many, TimelineMarks.None, last.Group, true);
        Assert.Equal(255, many.Models[1].Panel.OpenFrames.Length);
        Assert.Equal((rows.Length + 1, true), (TimelineRows.Of(many, marks).Length, TimelineRows.Of(many, marks).Single(r => r.Name == "枠299").IsOpen));
        IsWhole(many);
    }

    /// <summary>As in MMD's picture: what is selected is red, a closed group too when it is in it, an open one not.</summary>
    [Fact]
    public void Rows_SelectedAreMarked()
    {
        var document = KeySelection.Row(Grouped(), TimelineRows.Of(Grouped()).Single(r => r.Name == "頭"));
        Assert.Equal(["頭"], TimelineRows.Of(document).Where(r => r.IsSelected).Select(r => r.Name));
        var closed = TimelineRows.SetOpen(document, TimelineMarks.None, 3, false).Document;
        Assert.Equal(["体"], TimelineRows.Of(closed).Where(r => r.IsSelected).Select(r => r.Name));
    }

    // Keys in the rows

    [Fact]
    public void ClosedGroup_ShowsItsKeys()
    {
        var document = Grouped(false, false, false, false).Select(Foot, 25);
        var group = TimelineRows.Of(document)[3];
        var marks = new KeyMarks[42];
        RowMarks.Read(document, group, 0, marks);
        Assert.Equal([0, 10, 20, 25, 40], marks.Index().Where(m => m.Item != KeyMarks.None).Select(m => m.Index));
        Assert.Equal((KeyMarks.Diamond, KeyMarks.Diamond | KeyMarks.Selected), (marks[20], marks[25]));
        Assert.Equal(KeyMarks.Diamond, RowMarks.At(document, group, 600_000));

        // An open one leaves them to its rows.
        var open = TimelineRows.Of(TimelineRows.SetOpen(document, TimelineMarks.None, 3, true).Document);
        RowMarks.Read(document, open[3], 0, marks);
        Assert.All(marks, m => Assert.Equal(KeyMarks.None, m));
        Assert.Equal(KeyMarks.Diamond, RowMarks.At(document, open[4], 20));
    }

    /// <summary>× where physics goes on moving the bone; without physics, and for all bones that it never moves, a diamond.</summary>
    [Fact]
    public void Marks_TellThePhysics()
    {
        var document = Grouped();
        document = WithModel(document, 1, m => m with { Bones = m.Bones.SetItem(3, [m.Bones[3][0], m.Bones[3][0] with { Frame = 7, IsPhysicsOff = true }]) });
        var hair = TimelineRows.Of(document).Single(r => r.Name == TimelineTexts.InNoGroup);
        Assert.Equal((KeyMarks.Cross, KeyMarks.Diamond), (RowMarks.At(document, hair, 0), RowMarks.At(document, hair, 7)));
        Assert.Equal(KeyMarks.Diamond, RowMarks.At(document, TimelineRows.Of(document).Single(r => r.Name == "頭"), 0));
    }

    // Where things are

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void HitTest_FindsTheKey(float scale)
    {
        using var hand = new TimelineHand(Grouped(), scale);
        var (view, layout) = (hand.View, hand.View.Places);
        Assert.Equal((int)Math.Round(13 * scale, MidpointRounding.AwayFromZero), layout.FrameWidth);
        Assert.True(layout.RowHeight >= 15 * scale && layout.Frames >= 10 && layout.Rows >= 8, $"{layout.RowHeight} {layout.Frames} {layout.Rows}");
        view.FirstFrame = 5;
        view.FirstRow = 1;
        layout = view.Places;

        // Every pixel of the place of a key means that key, and the next pixel the neighbour.
        var place = layout.CellOf(4, 10);
        Assert.Equal("頭", view.Rows[4].Name);
        foreach (var x in new[] { place.Left, place.Right - 1 })
        {
            foreach (var y in new[] { place.Top, place.Bottom - 1 })
            {
                Assert.Equal(new TimelineHit(TimelinePart.Cell, 4, 10), layout.Hit(new Point(x, y), view.Rows.Length));
            }
        }

        Assert.Equal((9, 11), (layout.Hit(new Point(place.Left - 1, place.Top), 9).Frame, layout.Hit(new Point(place.Right, place.Top), 9).Frame));
        Assert.Equal((3, 5), (layout.Hit(new Point(place.Left, place.Top - 1), 9).Row, layout.Hit(new Point(place.Left, place.Bottom), 9).Row));
        Assert.Equal(new TimelineHit(TimelinePart.Scale, -1, 10), layout.Hit(new Point(place.Left, 1), 9));
        Assert.Equal((TimelinePart.Mark, 3), (layout.Hit(new Point(1, layout.CellOf(3, 5).Top), 9).Part, layout.Hit(new Point(1, layout.CellOf(3, 5).Top), 9).Row));
        Assert.Equal(TimelinePart.Name, layout.Hit(new Point(layout.NameWidth - 1, place.Top), 9).Part);
        Assert.Equal(new TimelineHit(TimelinePart.Cell, -1, 5), layout.Hit(new Point(layout.NameWidth, layout.CellOf(8, 5).Bottom), 9));

        // And there the key is to be seen: the middle of it is bright, that of the frame beside it is not.
        using var picture = hand.Picture();
        Assert.True(Bright(place) > 200 && Bright(layout.CellOf(4, 11)) < 90, $"{Bright(place)} {Bright(layout.CellOf(4, 11))}");

        float Bright(Rectangle cell) => picture.GetPixel(cell.Left + (cell.Width / 2), cell.Top + (cell.Height / 2)) is var c ? (c.R + c.G + c.B) / 3f : 0;
    }

    /// <summary>By what is painted: a × reaches into the corners and leaves the middle of its upper edge free; with a diamond it is the other way.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void Paint_TellsTheCrossFromTheDiamond(float scale)
    {
        // Beside the lines of each fifth frame.
        var document = Grouped();
        document = WithModel(document, 1, m => m with { Bones = m.Bones.SetItem(3, [m.Bones[3][0], m.Bones[3][0] with { Frame = 7, IsPhysicsOff = true }, m.Bones[3][0] with { Frame = 8 }]) });
        using var hand = new TimelineHand(document, scale);
        Check(TimelineTexts.InNoGroup);
        hand.ClickName(TimelineTexts.InNoGroup, isMark: true);
        Check("髪");
        hand.Edit.Select(d => d.Select(Hair, 7, 8));
        Check("髪");

        void Check(string row)
        {
            using var picture = hand.Picture();
            Assert.True(Bright(8, -3.5f, -3.5f) > Bright(8, 0, -3) + 30, $"× {Bright(8, -3.5f, -3.5f)} {Bright(8, 0, -3)}");
            Assert.True(Bright(7, 0, -3) > Bright(7, -3.5f, -3.5f) + 30, $"diamond {Bright(7, 0, -3)} {Bright(7, -3.5f, -3.5f)}");

            float Bright(int frame, float x, float y)
            {
                var cell = hand.View.Places.CellOf(hand.Row(row), frame);
                var pixel = picture.GetPixel((int)Math.Round(cell.Left + (cell.Width / 2f) + (x * scale)), (int)Math.Round(cell.Top + ((cell.Height - 1) / 2f) + (y * scale)));
                return (pixel.R + pixel.G + pixel.B) / 3f;
            }
        }
    }

    /// <summary>They are copied from small pictures. Each kind looks as if it were drawn there: the same but for the rounding of a smooth edge.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(1.75f)]
    [InlineData(2f)]
    public void Paint_MarksAreAsDrawn(float scale)
    {
        // Frames without a blue line, and those from 11 on without a key. Three of the same side by side are copied at once.
        (int Frame, bool IsCross, bool IsSelected)[] keys = [(1, true, false), (2, false, false), (3, false, false), (4, false, false), (6, true, true), (7, true, true), (8, false, true), (9, true, false)];
        var document = Grouped();
        document = WithModel(document, 1, m => m with
        {
            Bones = m.Bones.SetItem(3, [m.Bones[3][0], .. keys.Select(k => m.Bones[3][0] with { Frame = k.Frame, IsPhysicsOff = !k.IsCross, IsSelected = k.IsSelected })]),
        });
        using var hand = new TimelineHand(document, scale);
        Check(TimelineTexts.InNoGroup, Color.FromArgb(142, 142, 104), Color.FromArgb(206, 84, 72));
        hand.ClickName(TimelineTexts.InNoGroup, isMark: true);
        Check("髪", Color.FromArgb(255, 255, 240), Color.FromArgb(255, 60, 48));

        void Check(string row, Color plain, Color selected)
        {
            using var picture = hand.Picture();
            var empty = hand.View.Places.CellOf(hand.Row(row), 11);
            foreach (var (frame, isCross, isSelected) in keys)
            {
                using var expected = picture.Clone(empty, picture.PixelFormat);
                using (var graphics = Graphics.FromImage(expected))
                {
                    graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using var brush = new SolidBrush(isSelected ? selected : plain);
                    using var pen = new Pen(brush, 2 * scale);
                    var (x, y, half, arm) = (empty.Width / 2f, (empty.Height - 1) / 2f, 5 * scale, 4 * scale);
                    if (isCross)
                    {
                        graphics.DrawLine(pen, x - arm, y - arm, x + arm, y + arm);
                        graphics.DrawLine(pen, x - arm, y + arm, x + arm, y - arm);
                    }
                    else
                    {
                        graphics.FillPolygon(brush, [new PointF(x, y - half), new PointF(x + half, y), new PointF(x, y + half), new PointF(x - half, y)]);
                    }
                }

                using var seen = picture.Clone(hand.View.Places.CellOf(hand.Row(row), frame), picture.PixelFormat);
                Assert.InRange(Furthest(expected, seen), 0, 1);
            }
        }
    }

    /// <summary>What is kept from one picture for the next never shows something old: whatever was done before, the picture is that of a new timeline in the same state.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void Paint_ShowsNothingOld(float scale)
    {
        using var hand = new TimelineHand(Grouped(), 1.75f, 500);
        var view = hand.View;
        Check("other scale");
        view.Rescale(scale);
        Check("scaled");
        using var font = new Font(WindowFonts.For(scale), FontStyle.Regular);
        view.Font = font;
        Check("font");
        hand.ClickName(TimelineTexts.InNoGroup, isMark: true);
        Check("open");
        for (var i = 1; i <= 7; i++)
        {
            view.FirstFrame = i;
            Check($"frame {i}");
        }

        view.FirstRow = 1;
        Check("row");
        view.Size = new Size(view.Width - 13, view.Height - 40);
        Check("size");
        hand.Edit.Select(d => d.Select(Hair, 0).Select(Head, 10));
        Check("selected");
        hand.Edit.Do("名前", d => WithModel(d, 1, m => m with { Data = null, BoneNames = m.BoneNames.SetItem(1, "あたま") }));
        Check("name");
        hand.ClickName(TimelineTexts.Bones, isMark: true);
        Check("closed");

        void Check(string what)
        {
            using var expected = AsNew(view, hand.Document);
            using var seen = hand.Picture();
            Assert.Equal((what, 0), (what, Furthest(expected, seen)));
        }
    }

    /// <summary>While keys are dragged only those that are to be seen are moved. The picture is that of all of them moved, also after the wheel has brought other rows.</summary>
    [Fact]
    public void Drag_ShowsWhatMovingAllGives()
    {
        var document = Grouped([true, true, true, true]);
        document = KeySelection.Keys(document, [.. EditRules.TracksShown(document)], 1, 1000, SelectMode.Only);
        using var hand = new TimelineHand(document, height: 70);
        hand.View.FirstRow = 2;
        var view = hand.View;
        Assert.True(view.LastFirstRow >= 4, $"{view.LastFirstRow}");
        var row = view.Rows[view.FirstRow..].First(r => r.Tracks is [var track] && document.SelectedFrames(track) is { Length: > 0 });
        var from = document.SelectedFrames(row.Tracks[0])[0];
        hand.Down(row.Name, from);
        foreach (var frames in new[] { 3, 5, -4 })
        {
            hand.MoveTo(row.Name, from + frames);
            var moved = KeyEdits.Move(document, frames);
            for (var first = 0; first <= view.LastFirstRow; first++)
            {
                view.FirstRow = first;
                using var expected = AsNew(view, moved);
                using var seen = hand.Picture();
                Assert.Equal((frames, first, 0), (frames, first, Furthest(expected, seen)));
            }

            view.FirstRow = 2;
        }

        hand.Up();
        AllEqual(AllTracks(document).Select(KeyEdits.Move(document, -4).SelectedFrames), AllTracks(document).Select(hand.Document.SelectedFrames));
    }

    /// <summary>What a timeline shows that has painted nothing before, with the same rows open and scrolled to the same place.</summary>
    private static Bitmap AsNew(TimelineView view, PmmDocument document)
    {
        using var other = new TimelineView { Size = view.Size, Font = view.Font };
        Assert.NotEqual(0, other.Handle);
        other.Rescale(view.Places.Scale);
        other.Show(document, true);
        foreach (var row in view.Rows.Where(r => r.IsGroup))
        {
            var same = other.Rows.Single(r => r.IsGroup && r.Group == row.Group);
            if (same.IsOpen != row.IsOpen)
            {
                other.ClickRow(same, isMark: true);
            }
        }

        (other.FirstRow, other.FirstFrame) = (view.FirstRow, view.FirstFrame);
        Assert.Equal(view.Places, other.Places);
        Assert.Equal(view.Rows.Select(r => (r.Name, r.IsOpen, r.IsSelected)), other.Rows.Select(r => (r.Name, r.IsOpen, r.IsSelected)));
        var picture = new Bitmap(view.Width, view.Height);
        other.DrawToBitmap(picture, new Rectangle(default, view.Size));
        return picture;
    }

    /// <summary>The largest difference of a colour.</summary>
    private static int Furthest(Bitmap a, Bitmap b)
    {
        Assert.Equal(a.Size, b.Size);
        var furthest = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var (one, two) = (a.GetPixel(x, y), b.GetPixel(x, y));
                furthest = Math.Max(furthest, Math.Max(Math.Abs(one.R - two.R), Math.Max(Math.Abs(one.G - two.G), Math.Abs(one.B - two.B))));
            }
        }

        return furthest;
    }

    /// <summary>A name that does not fit is to be read in whole when the mouse is on it.</summary>
    [Fact]
    public void Names_ThatAreCut_HaveATip()
    {
        const string name = "とても長い名前の左スカート前の先";
        var document = Grouped();
        document = WithModel(document, 1, m => m with { Data = null, BoneNames = m.BoneNames.SetItem(1, name) });
        using var hand = new TimelineHand(document);
        hand.ClickName(TimelineTexts.Bones, isMark: true);
        Over(name);
        Assert.Equal(name, hand.View.Tip);
        Over("髪");
        Assert.Equal("", hand.View.Tip);
        Over(name);
        hand.Send(TimelineHand.MouseMove, hand.View.Places.CellOf(hand.Row(name), 3).Location);
        Assert.Equal("", hand.View.Tip);

        void Over(string row) => hand.Send(TimelineHand.MouseMove, new Point(hand.View.Places.NameWidth / 2, hand.View.Places.CellOf(hand.Row(row), 0).Top + 4));
    }

    // The mouse

    /// <summary>Recorded: a click selects this key and no other, a click where nothing is selects nothing. With Shift one key more, or less.</summary>
    [Fact]
    public void Click_Selects()
    {
        using var hand = new TimelineHand(Grouped());
        hand.Click("頭", 10);
        Assert.Equal([10], hand.Selected(Head));
        hand.Click("頭", 0);
        Assert.Equal([0], hand.Selected(Head));
        hand.Click(TimelineTexts.Display, 0, Shift);
        AllEqual(([0], [0]), (hand.Selected(Head), hand.Selected(Display)));
        hand.Click("頭", 0, Shift);
        AllEqual(([], [0]), (hand.Selected(Head), hand.Selected(Display)));
        hand.Click("頭", 5, Shift);
        Assert.Equal([0], hand.Selected(Display));
        hand.Click("頭", 5);
        Assert.Empty(hand.Selected(Display));

        // In a closed group: all that lie there.
        hand.Click("表情", 0);
        AllEqual(([0], [0]), (hand.Selected(Angry), hand.Selected(Angry with { Item = 0 })));

        // Of several selected ones a click leaves that one, and none of this is an edit.
        hand.Drag(("頭", 0), ("足ＩＫ", 10));
        Assert.Equal([0, 10], hand.Selected(Head));
        hand.Click("頭", 10);
        AllEqual(([10], []), (hand.Selected(Head), hand.Selected(Foot)));
        Assert.Equal((false, null), (hand.Edit.IsChanged, hand.Edit.UndoName));
    }

    [Fact]
    public void Rectangle_SelectsOnlyInside()
    {
        // The other model has keys at the same frames, and one row between is an open group.
        var before = Grouped(false, false, true, true).Select(Centre, 0).Select(Bone(3), 0);
        before = WithModel(before, 0, m => m with { Bones = m.Bones.SetItem(1, [m.Bones[1][0] with { IsSelected = true }]) });
        using var hand = new TimelineHand(before);
        hand.Drag(("怒り", 9), ("頭", 11));
        AllEqual(([10], [10]), (hand.Selected(Angry), hand.Selected(Head)));
        Assert.All([Centre, Display, Foot, Hair, Angry with { Item = 0 }], track => Assert.Empty(hand.Selected(track)));
        Assert.True(hand.Document.Models[0].Bones[1][0].IsSelected);

        // Backwards is the same, and on a key that is not selected it begins as well.
        hand.Drag(("頭", 20), ("頭", 9));
        AllEqual(([], [10, 20]), (hand.Selected(Angry), hand.Selected(Head)));
        hand.Drag(("頭", 1), ("頭", 4));
        Assert.Empty(hand.Selected(Head));
        Assert.False(hand.Edit.IsChanged);
    }

    [Fact]
    public void Rectangle_ShiftCtrl_Removes()
    {
        using var hand = new TimelineHand(Grouped());
        hand.Drag(("頭", 9), ("頭", 11));
        hand.Drag(("足ＩＫ", 1), ("足ＩＫ", 0), Shift);
        AllEqual(([10], [0]), (hand.Selected(Head), hand.Selected(Foot)));
        hand.Drag(("頭", 0), ("頭", 9), Shift);
        Assert.Equal([0, 10], hand.Selected(Head));

        // Also when it begins on a selected key it is a rectangle, not a move.
        hand.Drag(("頭", 10), ("足ＩＫ", 9), Shift | Ctrl);
        AllEqual(([0], [0]), (hand.Selected(Head), hand.Selected(Foot)));
        hand.Click("頭", 0, Shift | Ctrl);
        AllEqual(([], [0], false), (hand.Selected(Head), hand.Selected(Foot), hand.Edit.IsChanged));
    }

    [Fact]
    public void Drag_MovesTheKeys_OneUndo()
    {
        using var hand = new TimelineHand(Grouped().Select(Head, 10).Select(Angry, 10));
        var before = hand.Document;
        hand.Down("頭", 10);
        foreach (var frame in new[] { 11, 13, 9, 12 })
        {
            hand.MoveTo("頭", frame);

            // It is to be seen, but the project has it only when the button is let go.
            Assert.Equal([0, frame, 20, 40], hand.View.Shown!.Frames(Head));
            Assert.Same(before, hand.Document);
        }

        hand.Up();
        AllEqual(([0, 12, 20, 40], [0, 12, 30]), (hand.Document.Frames(Head), hand.Document.Frames(Angry)));
        AllEqual((Texts.MovingKeys, [12]), (hand.Edit.UndoName, hand.Selected(Head)));
        Assert.Same(hand.Document, hand.View.Shown);
        Assert.True(hand.Edit.Undo());
        Assert.Same(before, hand.Document);
        Assert.False(hand.Edit.Undo());

        // Back where it began: nothing has happened, also to the selection.
        hand.Down("頭", 10);
        hand.MoveTo("頭", 13);
        hand.MoveTo("頭", 10);
        hand.Up();
        Assert.Same(before, hand.Document);

        // Keys that are not selected stop it, and the first one stays: that is the core's.
        hand.Drag(("頭", 10), ("頭", 11));
        hand.Drag(("頭", 11), ("頭", 0));
        Assert.Equal([0, 1, 20, 40], hand.Document.Frames(Head));
    }

    /// <summary>A hand that trembles moves no key.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Drag_OfAFewPixels_IsAClick(float scale)
    {
        using var hand = new TimelineHand(Grouped().Select(Head, 10, 20), scale);
        var place = hand.View.Places.CellOf(hand.Row("頭"), 10);
        hand.Send(TimelineHand.LeftDown, new Point(place.Right - 1, place.Top + 3));
        hand.Send(TimelineHand.MouseMove, new Point(place.Right + 1, place.Top + 3));
        hand.Send(TimelineHand.LeftUp, new Point(place.Right + 1, place.Top + 3));
        AllEqual(([0, 10, 20, 40], [10], false), (hand.Document.Frames(Head), hand.Selected(Head), hand.Edit.IsChanged));
    }

    /// <summary>The same for a rectangle, also when the few pixels lead over the edge of a cell.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void Click_ThatTrembles_IsAClick(float scale)
    {
        using var hand = new TimelineHand(Grouped(), scale);
        var place = hand.View.Places.CellOf(hand.Row("頭"), 10);
        foreach (var (x, y) in new[] { (5, 0), (0, 5), (-5, -5), (5, 5) })
        {
            hand.Click("足ＩＫ", 0);
            var from = new Point(x < 0 ? place.Left + 1 : place.Right - 2, y < 0 ? place.Top + 1 : place.Bottom - 2);
            hand.Send(TimelineHand.LeftDown, from);
            hand.Send(TimelineHand.MouseMove, from + new Size((int)(x * scale), (int)(y * scale)));
            hand.Up();
            AllEqual(([10], []), (hand.Selected(Head), hand.Selected(Foot)));
        }
    }

    /// <summary>One key stands at the last frame that there can be, so none can go further.</summary>
    [Fact]
    public void Drag_Refused_LeavesTheSelectionAndSaysWhy()
    {
        var document = Grouped();
        document = WithModel(document, 1, m => m with { Bones = m.Bones.SetItem(1, [.. m.Bones[1], m.Bones[1][^1] with { Frame = KeyEdits.LastFrame }]) });
        using var hand = new TimelineHand(document.Select(Head, 10, 20, KeyEdits.LastFrame));
        var before = hand.Document;
        hand.Drag(("頭", 10), ("頭", 13));
        Assert.Same(before, hand.Document);
        Assert.Equal(Assert.Throws<EditException>(() => KeyEdits.Move(before, 3)).Message, Assert.Single(hand.Refused));

        // Only where they are let go counts.
        hand.Down("頭", 10);
        hand.MoveTo("頭", 13);
        hand.MoveTo("頭", 10);
        hand.Up();
        Assert.Same(before, hand.Document);
        hand.Down("頭", 20);
        hand.MoveTo("頭", 23);
        hand.MoveTo("頭", 18);
        hand.Up();
        Assert.Single(hand.Refused);
        Assert.Equal([0, 8, 18, 40, KeyEdits.LastFrame - 2], hand.Document.Frames(Head));
    }

    /// <summary>The keys go as far as they were seen to go. What is said must not be that they have not moved.</summary>
    [Fact]
    public void Drag_RefusedOnTheWay_SaysThatTheyMoved()
    {
        var document = Grouped();
        document = WithModel(document, 1, m => m with { Bones = m.Bones.SetItem(1, [.. m.Bones[1], m.Bones[1][^1] with { Frame = KeyEdits.LastFrame - 5 }]) });
        using var hand = new TimelineHand(document.Select(Head, 10, KeyEdits.LastFrame - 5));

        hand.Down("頭", 10);
        hand.MoveTo("頭", 13);
        hand.MoveTo("頭", 17);
        hand.Up();

        Assert.Equal([0, 13, 20, 40, KeyEdits.LastFrame - 2], hand.Document.Frames(Head));
        var said = Assert.Single(hand.Refused);
        Assert.DoesNotContain("動かしませんでした", said);
        Assert.Contains("途中まで", said);
        Assert.Contains("600,000", said);
        Assert.True(hand.Edit.Undo());
        Assert.False(hand.Edit.Undo());

        // To the left neither of these two can go, as each is beside another one: nothing has moved, and that is what is said.
        var still = WithModel(document, 1, m => m with
        {
            Bones = m.Bones.SetItem(1, [m.Bones[1][0], m.Bones[1][1] with { Frame = 1 }, m.Bones[1][2] with { Frame = KeyEdits.LastFrame - 1 }, m.Bones[1][^1] with { Frame = KeyEdits.LastFrame }]),
        }).Select(Head, 1, KeyEdits.LastFrame);
        using var stuck = new TimelineHand(still);
        stuck.Down("頭", 1);
        stuck.MoveTo("頭", 0);
        stuck.MoveTo("頭", 4);
        stuck.Up();
        Assert.Same(still, stuck.Document);
        Assert.Contains("動かしませんでした", Assert.Single(stuck.Refused));
    }

    /// <summary>A hand easily goes far beside the narrow timeline. Nothing is selected there that the user has not seen.</summary>
    [Theory]
    [InlineData(300, 100)]
    [InlineData(300, -100)]
    [InlineData(-300, 100)]
    [InlineData(4000, 4000)]
    public void Rectangle_LetGoOutside_TakesOnlyWhatWasShown(int x, int y)
    {
        var document = Grouped(false, false, true, true);
        document = WithModel(document, 1, m => m with
        {
            Bones = [.. m.Bones.Select(keys => Enumerable.Range(0, 200).Select(f => keys[0] with { Frame = f, Place = 0 }).ToImmutableArray())],
        });
        using var hand = new TimelineHand(document, height: 70);
        hand.View.FirstFrame = 60;
        hand.View.FirstRow = 1;
        var (layout, rows) = (hand.View.Places, hand.View.Rows);
        hand.Send(TimelineHand.LeftDown, Middle(3, 70));
        hand.Send(TimelineHand.MouseMove, Outside());
        hand.Up();
        Only(60, 60 + layout.Frames, 1, 1 + layout.Rows);

        // What it has scrolled over counts, and no more than that.
        hand.Send(TimelineHand.LeftDown, Middle(3, 70));
        hand.Send(TimelineHand.MouseMove, Outside());
        hand.View.ScrollOn();
        hand.View.ScrollOn();
        var (first, firstRow) = (hand.View.FirstFrame, hand.View.FirstRow);
        Assert.NotEqual(60, first);
        hand.Up();
        Only(Math.Min(60, first), Math.Max(60, first) + layout.Frames, Math.Min(1, firstRow), Math.Max(1, firstRow) + layout.Rows);
        Assert.Contains(x > 0 ? first + layout.Frames - 1 : first, Shown().SelectMany(hand.Selected));

        Point Middle(int row, int frame) => layout.CellOf(row, frame) is var cell ? new(cell.Left + (cell.Width / 2), cell.Top + (cell.Height / 2)) : default;

        Point Outside() => new(x > 0 ? hand.View.Width + x : x, y > 0 ? hand.View.Height + y : y);

        IEnumerable<TrackRef> Shown() => rows.SelectMany(r => r.KeyTracks);

        // The last row and frame are cut off at the edge, but to be seen.
        void Only(int from, int to, int top, int bottom) => Assert.All(rows.Index(), row => Assert.All(row.Item.KeyTracks.SelectMany(hand.Selected), frame =>
            Assert.True(frame >= from && frame <= to && row.Index >= top && row.Index <= bottom, $"{row.Item.Name} {frame}, but shown were {from} to {to}, rows {top} to {bottom}")));
    }

    /// <summary>The press itself can confirm a number that was half typed, and the picture gets there while the button is held.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Frame_ThatCameDuringADrag_IsShownAfterwards(bool isGivenUp)
    {
        using var hand = new TimelineHand(Grouped());
        hand.Down("頭", 3);
        hand.View.ShowFrame(5000);
        Assert.Equal(0, hand.View.FirstFrame);
        if (isGivenUp)
        {
            Assert.True(hand.View.GiveUp());
        }

        hand.Up();
        Assert.InRange(5000 - hand.View.FirstFrame, 0, hand.View.Places.Frames - 1);

        // If none came, the user stays where he is.
        hand.View.FirstFrame = 0;
        hand.Click("頭", 10);
        Assert.Equal(0, hand.View.FirstFrame);
    }

    /// <summary>Esc, a capture that is lost, and an edit that comes from elsewhere: nothing of the drag is left, and the next one works.</summary>
    [Theory]
    [InlineData("escape")]
    [InlineData("capture")]
    [InlineData("edit")]
    [InlineData("play")]
    public void Drag_GivenUp_ChangesNothing(string how)
    {
        using var hand = new TimelineHand(Grouped().Select(Head, 10));
        foreach (var isMove in new[] { true, false })
        {
            var frames = hand.Document.Frames(Head);
            hand.Down(isMove ? "頭" : "足ＩＫ", isMove ? 10 : 3);
            hand.MoveTo("頭", 15);
            Assert.True(hand.View.IsDragging);
            switch (how)
            {
                case "escape":
                    Assert.True(hand.View.GiveUp());
                    break;
                case "capture":
                    hand.Send(TimelineHand.CaptureChanged, default);
                    break;
                case "edit":
                    hand.Edit.Select(d => d with { View = d.View with { TimelineWidth = d.View.TimelineWidth + 1 } });
                    break;
                default:
                    hand.CanEdit = false;
                    break;
            }

            Assert.False(hand.View.IsDragging);
            Assert.Same(hand.Document, hand.View.Shown);
            hand.MoveTo("頭", 17);
            hand.Up();
            AllEqual((frames, [10], false), (hand.Document.Frames(Head), hand.Selected(Head), hand.Edit.IsChanged));
            hand.CanEdit = true;
            Assert.False(hand.View.GiveUp());
        }

        hand.Drag(("頭", 10), ("頭", 12));
        Assert.Equal([0, 12, 20, 40], hand.Document.Frames(Head));
    }

    /// <summary>Held beside the frames, it goes on that way as long as it is held.</summary>
    [Fact]
    public void Drag_OutOfTheControl_ScrollsOn()
    {
        using var hand = new TimelineHand(Grouped().Select(Head, 40));
        hand.View.FirstFrame = 35;
        hand.Down("頭", 40);
        hand.Send(TimelineHand.MouseMove, new Point(hand.View.Width + 60, hand.View.Places.CellOf(hand.Row("頭"), 40).Top + 3));
        for (var i = 0; i < 20; i++)
        {
            hand.View.ScrollOn();
        }

        var first = hand.View.FirstFrame;
        Assert.InRange(first, 55, 35 + (20 * TimelineView.FastestScroll));
        hand.Up();
        Assert.False(hand.View.IsDragging);
        hand.View.ScrollOn();
        Assert.Equal(first, hand.View.FirstFrame);

        // The key is as far to the right of the first frame as the mouse is.
        var layout = hand.View.Places;
        Assert.InRange(hand.Document.Frames(Head)[^1], first + layout.Frames, first + layout.Frames + 6);

        // A rectangle also goes up and down, and to the left no further than the first frame.
        using var small = new TimelineHand(Grouped(false, false, true, true), height: 100);
        small.View.FirstFrame = 3;
        small.Down(TimelineTexts.Display, 10);
        small.Send(TimelineHand.MouseMove, new Point(-20, 200));
        for (var i = 0; i < 40; i++)
        {
            small.View.ScrollOn();
        }

        Assert.Equal((0, small.View.LastFirstRow), (small.View.FirstFrame, small.View.FirstRow));
        small.Up();
        AllEqual(([0, 10], [0]), (small.Selected(Head), small.Selected(Foot)));
        Assert.Equal([0, 10], small.Selected(Angry));
    }

    /// <summary>Recorded: the name of a bone selects just this one and never takes it away; that of a group selects all its bones; the mark opens and closes.</summary>
    [Fact]
    public void Names_SelectBones()
    {
        using var hand = new TimelineHand(Grouped(false, false, false, true));
        hand.ClickName("体");
        Assert.Equal([1, 2], Selected());
        hand.ClickName("頭");
        AllEqual(([1], 1), (Selected(), hand.Document.Models[1].Panel.SelectedBone));
        hand.ClickName("頭");
        Assert.Equal([1], Selected());
        hand.ClickName("足ＩＫ", Shift);
        Assert.Equal([2], Selected());

        hand.ClickName("体", isMark: true);
        AllEqual((false, [2]), (hand.Document.Models[1].Panel.OpenFrames[3], Selected()));

        // Windows calls the second of two quick clicks another name.
        hand.Send(TimelineHand.LeftDoubleClick, new Point(2, hand.View.Places.CellOf(hand.Row("体"), 0).Top + 2));
        hand.Send(TimelineHand.LeftUp, new Point(2, hand.View.Places.CellOf(hand.Row("体"), 0).Top + 2));
        Assert.True(hand.Document.Models[1].Panel.OpenFrames[3]);
        hand.ClickName(TimelineTexts.InNoGroup, isMark: true);
        hand.ClickName("髪");
        Assert.Equal([3], Selected());

        // An expression is the one that its panel shows.
        hand.ClickName("表情", isMark: true);
        hand.ClickName("怒り");
        AllEqual((1, [3]), (hand.Document.Models[1].Panel.SelectedMorphs[0], Selected()));
        Assert.Equal((false, null), (hand.Edit.IsChanged, hand.Edit.UndoName));

        int[] Selected() => [.. hand.Document.Models[1].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => b.Index)];
    }

    [Fact]
    public void Names_InCameraMode_AreChosen()
    {
        using var hand = new TimelineHand(Small().InCameraMode());
        hand.ClickName("重力");
        Assert.Equal((new TrackRef(TrackKind.Gravity, 0, 0), "重力"), (hand.View.Marks.Chosen, Assert.Single(hand.View.Rows, r => r.IsSelected).Name));
        hand.ClickName(hand.Document.Accessories[0].Name);
        Assert.Equal((new TrackRef(TrackKind.Accessory, 0, 0), 0), (hand.View.Marks.Chosen, hand.Document.AccessoryPanel.Selected));

        // Another project has nothing of it.
        hand.View.Show(ModelEdits.NewProject(), true);
        Assert.Null(hand.View.Marks.Chosen);
    }

    /// <summary>The picture follows, but the project goes there only at the end: giving it up brings back the pose that was not registered.</summary>
    [Fact]
    public void Scale_DragsTheFrame()
    {
        using var hand = new TimelineHand(Grouped());
        hand.Send(TimelineHand.LeftDown, Above(4));
        hand.Send(TimelineHand.MouseMove, Above(7));
        AllEqual((["grab", "4", "7"], 7), (hand.Frames, hand.View.Frame));
        hand.Send(TimelineHand.LeftUp, Above(7));
        Assert.Equal(["grab", "4", "7", "kept"], hand.Frames);

        // Beyond the right edge it goes on, and the frame stays at the edge.
        hand.Frames.Clear();
        hand.Send(TimelineHand.LeftDown, Above(4));
        hand.Send(TimelineHand.MouseMove, new Point(hand.View.Width + 5, 3));
        hand.View.ScrollOn();
        hand.View.ScrollOn();
        var layout = hand.View.Places;
        Assert.True(layout.FirstFrame >= 2);
        Assert.InRange(hand.View.Frame, layout.FirstFrame + layout.Frames - 1, layout.FirstFrame + layout.Frames);
        Assert.True(hand.View.GiveUp());
        Assert.Equal("given up", hand.Frames[^1]);

        // While a film plays only this works.
        hand.CanEdit = false;
        hand.Frames.Clear();
        hand.Send(TimelineHand.LeftDown, Above(4 + layout.FirstFrame));
        hand.Send(TimelineHand.LeftUp, Above(4 + layout.FirstFrame));
        Assert.Equal(["grab", $"{4 + layout.FirstFrame}", "kept"], hand.Frames);
        hand.View.FirstFrame = 0;
        hand.Click("頭", 10);
        hand.ClickName("頭");
        Assert.Empty(hand.Selected(Head));
        Assert.False(hand.Document.Models[1].Now.Bones[1].IsSelected);

        Point Above(int frame) => new(hand.View.Places.CellOf(0, frame).Left + 2, 3);
    }

    // Scrolling

    [Fact]
    public void Scroll_KeepsTheFrame()
    {
        using var hand = new TimelineHand(Grouped(false, false, true, true), height: 100);
        var view = hand.View;
        view.ShowFrame(6);
        view.FirstFrame = 100;
        view.FirstRow = 2;
        Assert.Equal((100, 2, 6), (view.FirstFrame, view.FirstRow, view.Frame));

        // The same frame once more, as the window says it 30 times a second, does not take the user back; nor does an edit.
        view.ShowFrame(6);
        hand.Edit.Select(d => d.Select(Head, 10));
        Assert.Equal((100, 2, 6, 0), (view.FirstFrame, view.FirstRow, view.Frame, hand.Document.Settings.CurrentFrame));

        // Another one is brought into the middle as in MMD, but only when it is not to be seen.
        view.ShowFrame(1000);
        var first = view.FirstFrame;
        Assert.InRange(1000 - first, view.Places.Frames / 2, (view.Places.Frames / 2) + 1);
        view.ShowFrame(1001);
        Assert.Equal(first, view.FirstFrame);
        view.FirstFrame = 0;
        view.ShowCurrentFrame();
        Assert.Equal(first + 1, view.FirstFrame);

        // The wheel is for the rows, with Shift for the frames.
        view.FirstRow = 0;
        hand.Send(TimelineHand.Wheel, default, -120 << 16);
        Assert.Equal((Math.Min(WheelRows, view.LastFirstRow), 1001), (view.FirstRow, view.Frame));
        hand.Send(TimelineHand.Wheel, default, 120 << 16);
        Assert.Equal(0, view.FirstRow);
        hand.Send(TimelineHand.Wheel, default, (-120 << 16) | Shift);
        Assert.True(view.FirstFrame > first + 1);

        // Never further than there is something.
        view.FirstRow = 9999;
        view.FirstFrame = -5;
        Assert.Equal((view.LastFirstRow, 0), (view.FirstRow, view.FirstFrame));
        hand.ClickName("体", isMark: true);
        Assert.Equal((2, 2), (view.LastFirstRow, view.FirstRow));
    }

    private static int WheelRows => System.Windows.Forms.SystemInformation.MouseWheelScrollLines is > 0 and var lines ? lines : 3;

    // What is to be seen

    /// <summary>The current frame, a selected key and the rectangle can be told from everything else at every scaling.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void Paint_ShowsSelectionFrameAndDrag(float scale)
    {
        using var hand = new TimelineHand(Grouped().Select(Head, 10), scale);
        var layout = hand.View.Places;
        using var plain = hand.Picture();
        hand.Edit.Select(d => d.Select(Head, Array.Empty<int>()));
        using var unselected = hand.Picture();
        var key = Middle(layout.CellOf(hand.Row("頭"), 10));
        var (red, white) = (plain.GetPixel(key.X, key.Y), unselected.GetPixel(key.X, key.Y));
        Assert.True(red.R > 200 && red.G < 120 && white.G > 220, $"{red} {white}");

        hand.View.ShowFrame(6);
        using var moved = hand.Picture();
        var line = Middle(layout.CellOf(hand.Row("足ＩＫ"), 6));
        Assert.NotEqual(unselected.GetPixel(line.X, line.Y), moved.GetPixel(line.X, line.Y));

        hand.Down("足ＩＫ", 1);
        hand.MoveTo("頭", 4);
        using var dragged = hand.Picture();
        var corner = Middle(layout.CellOf(hand.Row("足ＩＫ"), 2));
        Assert.NotEqual(moved.GetPixel(corner.X, corner.Y - 2), dragged.GetPixel(corner.X, corner.Y - 2));

        static Point Middle(Rectangle cell) => new(cell.Left + (cell.Width / 2), cell.Top + (cell.Height / 2));
    }

    /// <summary>Without a project, without a model, in any size it paints and takes clicks.</summary>
    [Fact]
    public void Paint_AnySize_AnyProject()
    {
        foreach (var document in new[] { null, Grouped(), Small().InCameraMode(), ModelEdits.NewProject(), Small() with { Models = [] } })
        {
            using var hand = new TimelineHand(document);
            foreach (var size in new[] { new Size(1, 1), new Size(30, 400), new Size(300, 10), new Size(300, 400) })
            {
                hand.View.Size = size;
                using var picture = hand.Picture();
                hand.Send(TimelineHand.LeftDown, new Point(size.Width / 2, size.Height / 2));
                hand.Send(TimelineHand.MouseMove, new Point(size.Width, size.Height));
                hand.View.ScrollOn();
                hand.Send(TimelineHand.LeftUp, new Point(size.Width, size.Height));
            }
        }
    }
}
