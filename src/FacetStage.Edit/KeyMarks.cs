using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What a row of the timeline shows at one frame.</summary>
[Flags]
public enum KeyMarks
{
    None = 0,

    /// <summary>A key that is a diamond: all but the following.</summary>
    Diamond = 1,

    /// <summary>A key of a bone that physics moves from there on: an × in MMD.</summary>
    Cross = 2,

    /// <summary>One of them is selected.</summary>
    Selected = 4,
}

/// <summary>Finds the keys of the frames that are to be seen, without going through the others.</summary>
public static class RowMarks
{
    /// <param name="first">The frame of the first entry.</param>
    /// <param name="marks">For each frame from there on.</param>
    public static void Read(PmmDocument document, TimelineRow row, int first, Span<KeyMarks> marks)
    {
        marks.Clear();
        var tracks = row.KeyTracks;
        for (var i = 0; i < tracks.Length; i++)
        {
            var (_, owner, item) = tracks[i];
            var isMoved = row.MovedByPhysics[i];
            switch (tracks[i].Kind)
            {
                case TrackKind.Bone:
                    Add(document.Models[owner].Bones[item], first, marks, isMoved);
                    break;
                case TrackKind.Morph:
                    Add(document.Models[owner].Morphs[item], first, marks);
                    break;
                case TrackKind.Display:
                    Add(document.Models[owner].Display, first, marks);
                    break;
                case TrackKind.Camera:
                    Add(document.Camera, first, marks);
                    break;
                case TrackKind.Light:
                    Add(document.Light, first, marks);
                    break;
                case TrackKind.SelfShadow:
                    Add(document.SelfShadow, first, marks);
                    break;
                case TrackKind.Gravity:
                    Add(document.Gravity, first, marks);
                    break;
                default:
                    Add(document.Accessories[owner].Keys, first, marks);
                    break;
            }
        }
    }

    public static KeyMarks At(PmmDocument document, TimelineRow row, int frame)
    {
        Span<KeyMarks> marks = stackalloc KeyMarks[1];
        Read(document, row, frame, marks);
        return marks[0];
    }

    private static void Add<T>(ImmutableArray<T> keys, int first, Span<KeyMarks> marks, bool isMoved = false) where T : PmmKey
    {
        for (var i = KeyEdits.FirstFrom(keys, first); i < keys.Length && keys[i].Frame - first < marks.Length; i++)
        {
            var isCross = isMoved && keys[i] is PmmBoneKey { IsPhysicsOff: false };
            marks[keys[i].Frame - first] |= (isCross ? KeyMarks.Cross : KeyMarks.Diamond) | (keys[i].IsSelected ? KeyMarks.Selected : KeyMarks.None);
        }
    }
}
