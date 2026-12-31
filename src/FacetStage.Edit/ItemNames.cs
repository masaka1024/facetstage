using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// The names of the bones, the expressions or the accessories, for finding one again in another model. The names of the project are not enough: a name with a letter that Shift_JIS lacks
/// is empty there, or "???" from an earlier FacetStage, and a long one is cut, so that different bones have the same. The model file has the real ones. Without it a name that can mean several is not guessed.
/// </summary>
internal sealed class ItemNames
{
    /// <summary>What <see cref="Cp932Text.ForProject(int)"/> writes for a letter that is lost.</summary>
    public const char Lost = '?';

    private readonly string[] _names, _shown;

    /// <summary>Whether the name stands in the model file, so that nothing of it is lost.</summary>
    private readonly bool[] _isReal;

    /// <summary>For each name that is known where it stands, in their order.</summary>
    private readonly Dictionary<string, List<int>> _places = [];

    /// <param name="shown">Those for the user, when they are others: with half a letter at the end a name can still be told from one that is as long as the rest.</param>
    private ItemNames(string[] names, bool[] isReal, string[]? shown = null)
    {
        (_names, _isReal, _shown) = (names, isReal, shown ?? names);
        var counts = names.CountBy(name => name).ToDictionary();
        foreach (var (item, name) in names.Index())
        {
            if (!string.IsNullOrWhiteSpace(name) && (isReal[item] || (counts[name] == 1 && !name.Contains(Lost))))
            {
                if (!_places.TryAdd(name, [item]))
                {
                    _places[name].Add(item);
                }
            }
        }
    }

    public static ItemNames OfBones(PmmModel model) => Of(model.BoneNames, model.Data is null ? null : ProjectBones.PlacesInFile(model)?.Bones, place => model.Data!.Bones[place].Name);

    public static ItemNames OfMorphs(PmmModel model) => Of(model.MorphNames, model.Data is null ? null : ProjectBones.PlacesInFile(model)?.Morphs, place => model.Data!.Morphs[place].Name);

    /// <summary>They have no other names than those of the project. The same one can be there several times, which is no doubt.</summary>
    public static ItemNames OfAccessories(PmmDocument document)
    {
        string[] names = [.. document.Accessories.Select(a => a.Name.Text)];
        return new(names, Array.ConvertAll(names, name => !name.Contains(Lost)));
    }

    private static ItemNames Of(IReadOnlyList<Cp932Text> inProject, int[]? places, Func<int, string> nameInFile)
    {
        bool[] isReal = [.. Enumerable.Range(0, inProject.Count).Select(i => places is not null && places[i] >= 0)];
        return new([.. inProject.Select((name, i) => isReal[i] ? nameInFile(places![i]) : name.Text)], isReal, [.. inProject.Select((name, i) => isReal[i] ? nameInFile(places![i]) : name.ToShow())]);
    }

    /// <summary>
    /// Whether two models are the same file, so that a bone stands at the same place in both, whatever it is called. When the file of one is not there, only the names of the project are compared.
    /// </summary>
    public static bool AreOfOneFile(PmmModel a, PmmModel b) => (a.File == b.File || (a.Data is not null && a.Data == b.Data))
        && ((a.BoneNames.AsSpan().SequenceEqual(b.BoneNames.AsSpan()) && a.MorphNames.AsSpan().SequenceEqual(b.MorphNames.AsSpan())) || (IsAsItsFile(a) && IsAsItsFile(b)))
        && (a.Data == b.Data || a.Data is null || b.Data is null || (a.Data.Bones.Select(x => x.Name).SequenceEqual(b.Data.Bones.Select(x => x.Name))
            && a.Data.Morphs.Select(x => x.Name).SequenceEqual(b.Data.Morphs.Select(x => x.Name))));

    /// <summary>Then two projects can have other names for the same: an earlier FacetStage wrote "???", and MMD nothing.</summary>
    private static bool IsAsItsFile(PmmModel model) => model.Data is { } data && NameMap.IsUnchanged([.. model.BoneNames.Select(n => n.Text)], [.. data.Bones.Select(b => b.Name)])
        && NameMap.IsUnchanged([.. model.MorphNames.Select(n => n.Text)], [.. data.Morphs.Select(m => m.Name)]);

    /// <summary>For the user.</summary>
    public string this[int item] => _shown[item];

    /// <summary>The first one with this name; null when there is none, or nobody can say.</summary>
    public int? First(string name) => _places.TryGetValue(name, out var its) ? its[0] : null;

    /// <summary>Which of these is meant by one of another model: the one with the same name, and among several with that name the one with the same number.</summary>
    /// <param name="isMirrored">The one on the other side is meant.</param>
    /// <param name="isSame">The other names are those of the same file: see <see cref="AreOfOneFile"/>.</param>
    /// <returns>Null when there is none, or nobody can say which.</returns>
    public int? Find(ItemNames other, int item, bool isMirrored, bool isSame)
    {
        var name = other._names[item];
        var wanted = isMirrored ? PoseCopy.OtherSide(name) : name;
        if (isSame && wanted == name)
        {
            // What MMD has left empty can have had a side. A "?" cannot, as Shift_JIS has the letters for both.
            return isMirrored && !other._isReal[item] && string.IsNullOrWhiteSpace(name) ? null : item;
        }

        return other._places.TryGetValue(name, out var its) && its.IndexOf(item) is >= 0 and var number && _places.TryGetValue(wanted, out var ours) && number < ours.Count ? ours[number] : null;
    }
}
