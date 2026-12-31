using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FacetStage.Formats;

/// <summary>Finds the bones or morphs that a project names in a model file.</summary>
/// <remarks>
/// A project has the names as MMD writes them, <see cref="Cp932Text.AsInMmd"/>, or as FacetStage did until stage 5, <see cref="Cp932Text.ForProject(int)"/>; other programs may write similar
/// letters without cutting. So several bones can have one name there, and an empty one says nothing at all.
/// </remarks>
public static class NameMap
{
    /// <summary>The names in a project were written in Shift_JIS with at most so many bytes.</summary>
    private const int LongestName = 255;

    /// <summary>A name with fewer bytes was not cut, not even without half a letter.</summary>
    private const int LeastOfCut = Cp932Text.MostOfMmd - 1;

    /// <summary>No edit changes the list of the names, so that it stands for what was found with it: a drag asks for that several times with each step.</summary>
    private static readonly ConditionalWeakTable<Cp932Text[], Known> KnownBones = [], KnownMorphs = [];

    private sealed record Known(ModelData Data, ImmutableArray<int> Places, ImmutableArray<bool> IsGuess);

    /// <summary><see cref="Match"/> for <see cref="PmmModel.BoneNames"/>. The same list and model are looked up once.</summary>
    public static (ImmutableArray<int> Places, ImmutableArray<bool> IsGuess) OfBones(ImmutableArray<Cp932Text> project, ModelData model) => Of(KnownBones, project, model, () => model.Bones.Select(b => b.Name));

    /// <summary>The same for <see cref="PmmModel.MorphNames"/>.</summary>
    public static (ImmutableArray<int> Places, ImmutableArray<bool> IsGuess) OfMorphs(ImmutableArray<Cp932Text> project, ModelData model) => Of(KnownMorphs, project, model, () => model.Morphs.Select(m => m.Name));

    private static (ImmutableArray<int> Places, ImmutableArray<bool> IsGuess) Of(ConditionalWeakTable<Cp932Text[], Known> table, ImmutableArray<Cp932Text> project, ModelData model, Func<IEnumerable<string>> names)
    {
        if (project.IsEmpty)
        {
            return ([], []);
        }

        var key = ImmutableCollectionsMarshal.AsArray(project)!;
        if (!table.TryGetValue(key, out var known) || known.Data != model)
        {
            var (places, isGuess) = Match(project.Select(n => n.Text), names());
            table.AddOrUpdate(key, known = new Known(model, [.. places], [.. isGuess]));
        }

        return (known.Places, known.IsGuess);
    }

    /// <summary>For each name of the project its position in the model, or -1. See <see cref="Match"/>.</summary>
    public static int[] Find(IEnumerable<string> project, IEnumerable<string> model) => Match(project, model).Places;

    /// <summary>
    /// For each name of the project its position in the model, or -1. While the model has not changed each keeps its place, whatever became of its name in the project. Else a name goes to the bone
    /// that has just this one, when no other could have it in a project too. All others are found by their number, when there are as many as in the project, or by their place, when that still fits;
    /// and with those nobody can be sure.
    /// </summary>
    /// <returns>With <c>IsGuess</c> for those that can be another bone, for the user to be told.</returns>
    public static (int[] Places, bool[] IsGuess) Match(IEnumerable<string> project, IEnumerable<string> model)
    {
        string[] named = [.. project], own = [.. model];
        if (IsUnchanged(named, own))
        {
            return ([.. Enumerable.Range(0, named.Length)], new bool[named.Length]);
        }

        var (places, isGuess, taken) = (new int[named.Length], new bool[named.Length], new HashSet<int>());
        Array.Fill(places, -1);
        var candidates = new Candidates(own);
        if (StandAtTheirPlaces(named, own))
        {
            // More have come behind them. Whatever is not to be seen by the name alone can have changed too.
            for (var i = 0; i < named.Length; i++)
            {
                Put(i, i, named[i].Length == 0 || own[i] != named[i] || candidates.Of(named[i]).Any(place => own[place] != named[i]));
            }

            return (places, isGuess);
        }

        var groups = named.Index().GroupBy(n => n.Item, n => n.Index).Select(group => (Name: group.Key, Items: group.ToArray(), Places: candidates.Of(group.Key))).ToArray();

        // First those that say all: nobody else is to take their bones.
        foreach (var (name, items, its) in groups.Where(g => g.Name.Length > 0 && g.Places.All(place => own[place] == g.Name)))
        {
            // Of names that can be cut, one too many or too few is that of another bone, and nobody can say which.
            if (items.Length == its.Length || Cp932.Replacing.GetByteCount(name) < LeastOfCut)
            {
                Give(items, its, items.Length != its.Length);
            }
        }

        foreach (var (name, items, all) in groups.Where(g => g.Name.Length == 0 || g.Places.Any(place => own[place] != g.Name)))
        {
            int[] its = [.. all.Where(place => !taken.Contains(place))], whole = [.. its.Where(place => own[place] == name)];
            if (items.Length == its.Length)
            {
                Give(items, its, isUnsure: true);
            }
            else if (name.Length > 0 && items.Length == whole.Length)
            {
                Give(items, whole, isUnsure: true);
            }
        }

        // MMD would not leave the name of such a bone empty, but it can have got another one.
        for (var i = 0; named.Length == own.Length && i < named.Length; i++)
        {
            if (places[i] < 0 && named[i].Length == 0 && !taken.Contains(i))
            {
                Put(i, i, isUnsure: true);
            }
        }

        return (places, isGuess);

        void Give(int[] items, int[] its, bool isUnsure)
        {
            foreach (var (item, place) in items.Zip(its))
            {
                Put(item, place, isUnsure);
            }
        }

        void Put(int item, int place, bool isUnsure)
        {
            (places[item], isGuess[item]) = (place, isUnsure);
            taken.Add(place);
        }
    }

    /// <summary>
    /// Whether all of the names can be those of the model, each at its place: then it is taken for the one that the project was made with. When one whose name is empty or cut has given its place to
    /// another such one, and nothing else has changed, nobody can see that.
    /// </summary>
    public static bool IsUnchanged(IReadOnlyList<string> project, IReadOnlyList<string> model) => project.Count == model.Count && StandAtTheirPlaces(project, model);

    private static bool StandAtTheirPlaces(IReadOnlyList<string> project, IReadOnlyList<string> model) => project.Count <= model.Count && project.Zip(model).All(pair => CanBe(pair.First, pair.Second));

    /// <summary>Whether a project can have this for the name of the model.</summary>
    public static bool CanBe(string written, string name) => written == name || FormsOf(name).Contains(written) || VmdName.KeyOf(written, LongestName) == VmdName.KeyOf(name, LongestName);

    /// <summary>What programs have made of it: MMD, this one until stage 5, and this one for a while with 20 bytes, and with 19 but without half a letter.</summary>
    private static ImmutableArray<string> FormsOf(string name)
    {
        var text = (Cp932Text)name;
        return [text.AsInMmd().Text, text.ForProject().Text, text.AsInMmd(Cp932Text.MostBefore, isWhole: true).Text, text.AsInMmd(isWhole: true).Text];
    }

    /// <summary>Which names of a model a project can mean.</summary>
    private sealed class Candidates
    {
        private readonly Dictionary<string, List<int>> _forms = [], _keys = [];

        public Candidates(string[] own)
        {
            foreach (var (place, name) in own.Index())
            {
                foreach (var form in FormsOf(name).Add(name).Distinct())
                {
                    Add(_forms, form, place);
                }

                Add(_keys, VmdName.KeyOf(name, LongestName), place);
            }

            static void Add(Dictionary<string, List<int>> to, string key, int place)
            {
                if (!to.TryGetValue(key, out var its))
                {
                    to.Add(key, its = []);
                }

                its.Add(place);
            }
        }

        /// <summary>In their order.</summary>
        public int[] Of(string written) => [.. _forms.GetValueOrDefault(written, []).Union(_keys.GetValueOrDefault(VmdName.KeyOf(written, LongestName), [])).Order()];
    }
}
