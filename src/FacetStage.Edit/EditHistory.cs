using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What there was before a step, or for redo after it.</summary>
/// <param name="Bytes">What it alone keeps in memory, about: the rest it shares with the step below it.</param>
internal readonly record struct EditStep(Wording Name, EditState State, long Bytes);

/// <param name="Edits">Which edit made it. Two with the same number differ only in what is looked at: frame and selection.</param>
internal sealed record EditState(ProjectContent Content, long Edits);

/// <summary>
/// The steps that can be taken back, the latest first. Usually one keeps next to nothing, as projects share what did not change. But a change of all keys of a large project keeps all of
/// them again, so when the steps together need more than <paramref name="limit"/> the oldest ones go.
/// </summary>
/// <param name="limit">In bytes. The latest step stays whatever it needs.</param>
internal sealed class EditHistory(long limit)
{
    /// <summary>One gigabyte: some hundred changes of all 100,000 keys of a project, and tens of thousands of usual steps.</summary>
    public const long Usual = 1_000_000_000;

    /// <summary>A key with its curves, a bone as it stands now, and the place of one thing in a list.</summary>
    private const int KeySize = 120, NowSize = 64, PlaceSize = 8;

    private readonly LinkedList<EditStep> _steps = [];
    private long _bytes;

    public EditStep? Latest => _steps.First?.Value;

    /// <summary>The latest first.</summary>
    public IEnumerable<EditStep> Steps => _steps;

    /// <param name="isSure">Off while it can still go again, as in a drag: then no other goes for it before <see cref="LetOldestGo"/>.</param>
    public void Push(Wording name, EditState state, bool isSure = true) => Push(new EditStep(name, state, Between(Latest?.State.Content.Document, state.Content.Document)), isSure);

    /// <summary>One that was in a history before.</summary>
    public void Push(EditStep step, bool isSure = true)
    {
        _steps.AddFirst(step);
        _bytes += step.Bytes;
        if (isSure)
        {
            LetOldestGo();
        }
    }

    /// <summary>As many as there is no room for.</summary>
    public void LetOldestGo()
    {
        while (_bytes > limit && _steps.Count > 1)
        {
            _bytes -= _steps.Last!.Value.Bytes;
            _steps.RemoveLast();
        }
    }

    public EditStep? Pop()
    {
        if (Latest is not { } step)
        {
            return null;
        }

        _steps.RemoveFirst();
        _bytes -= step.Bytes;
        return step;
    }

    /// <summary>What the later one does not have from the earlier one.</summary>
    private static long Between(PmmDocument? before, PmmDocument after)
    {
        if (before is null || ReferenceEquals(before, after))
        {
            return 0;
        }

        var bytes = Of(before.Camera, after.Camera) + Of(before.Light, after.Light) + Of(before.SelfShadow, after.SelfShadow) + Of(before.Gravity, after.Gravity);
        foreach (var accessory in after.Accessories)
        {
            var old = before.Accessories.FirstOrDefault(a => a.Number == accessory.Number);
            bytes += Of(old?.Keys ?? [], accessory.Keys) + SizeOf(old?.Data, accessory.Data);
        }

        // One that was removed or came is there as a whole.
        foreach (var model in after.Models)
        {
            var old = before.Models.FirstOrDefault(m => m.Number == model.Number);
            if (ReferenceEquals(old, model))
            {
                continue;
            }

            bytes += SizeOf(old?.Data, model.Data) + OfAll(old?.Bones ?? [], model.Bones) + OfAll(old?.Morphs ?? [], model.Morphs) + Of(old?.Display ?? [], model.Display);
            if (old is null || old.Now.Bones != model.Now.Bones)
            {
                bytes += model.Now.Bones.Length * NowSize;
            }

            if (old is null || old.Now.Morphs != model.Now.Morphs)
            {
                bytes += model.Now.Morphs.Length * sizeof(float);
            }
        }

        return bytes;
    }

    /// <summary>What was read of the file of a model that has come or gone, about: it is kept for undo.</summary>
    private static long SizeOf(ModelData? before, ModelData? after) => after is null || ReferenceEquals(before?.Vertices, after.Vertices) ? 0
        : ((long)after.Vertices.Length * Unsafe.SizeOf<Vertex>()) + ((long)after.Indices.Length * sizeof(int)) + ((long)(after.VertexColors?.Length ?? 0) * Unsafe.SizeOf<Vector4>());

    private static long OfAll<T>(ImmutableArray<ImmutableArray<T>> before, ImmutableArray<ImmutableArray<T>> after) where T : PmmKey
    {
        var bytes = 0L;
        for (var i = 0; before != after && i < after.Length; i++)
        {
            bytes += Of(i < before.Length ? before[i] : [], after[i]);
        }

        return bytes;
    }

    private static long Of<T>(ImmutableArray<T> before, ImmutableArray<T> after) where T : PmmKey
    {
        if (before == after)
        {
            return 0;
        }

        // Most edits change little in the middle, so the same at both ends is left out first, without a look into the keys.
        var (from, end, shorter) = (0, 0, Math.Min(before.Length, after.Length));
        while (from < shorter && ReferenceEquals(before[from], after[from]))
        {
            from++;
        }

        while (end < shorter - from && ReferenceEquals(before[^(end + 1)], after[^(end + 1)]))
        {
            end++;
        }

        var a = before.AsSpan()[from..^end];

        // Both are in the order of their frames, so what is in both is found in one go.
        var (bytes, j) = ((long)after.Length * PlaceSize, 0);
        foreach (var key in after.AsSpan()[from..^end])
        {
            while (j < a.Length && a[j].Frame < key.Frame)
            {
                j++;
            }

            bytes += j < a.Length && ReferenceEquals(a[j], key) ? 0 : KeySize;
        }

        return bytes;
    }
}
