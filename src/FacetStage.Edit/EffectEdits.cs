using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>One line of the window: an object, or a single material of it.</summary>
/// <param name="Id">As the <see cref="EffectEdits"/> call it; on the main screen also <see cref="EmmTab.DefaultId"/>, for what gets no effect by itself.</param>
/// <param name="Material">From 0; null for the whole object.</param>
public readonly record struct EffectPlace(string Id, int? Material);

/// <summary>
/// The edits of which effects a project uses, as MME has them in its window (assign, emd, emd_beside). No file is opened here: what comes from the disk is given.
/// <para>
/// An object is called "Acs1" or "Pmd2" by the number that it has now, from 1 in the order in which all are drawn, whatever numbers the .emm had: <see cref="IdOf"/>. A tab is called "main" or as an
/// offscreen target in the .emm, with its number, such as "MapA(1)"; upper and lower case are the same.
/// </para>
/// <para>
/// With what the objects get by themselves (<see cref="AutomaticEffects"/>), an edit first writes all of it into the list, as MME does when it saves, so that the picture does not change by
/// that alone. Without it, for a caller that has no picture, only the edit itself gets into the list: what the list does not say is still what an object gets by itself.
/// </para>
/// </summary>
/// <remarks>What is not possible is an <see cref="EditException"/>, and nothing has changed.</remarks>
public static class EffectEdits
{
    private static readonly FoundFiles NoFiles = new(new Dictionary<string, string>());

    /// <summary>The name of an object in all the edits here.</summary>
    public static string IdOf(PmmDocument document, ProjectObject item) => ProjectEffects.IdsOf(document)[item];

    /// <summary>ファイル選択. An effect for a whole object also shows it; one for a material says nothing about that (after_2 and after_3 of assign).</summary>
    /// <param name="material">From 0; null for the whole object.</param>
    /// <param name="file">A .fx, .fxsub or .fxm by its full path, or a relative one from MMD's folder.</param>
    public static ProjectContent Assign(ProjectContent content, string tab, string id, int? material, string file, AutomaticEffects? automatic = null) =>
        Assign(content, tab, [new(id, material)], file, automatic);

    /// <summary>The same for several at once. When one is not possible, nothing is changed.</summary>
    /// <param name="notes">With it, objects that have nothing to draw are left out when there are others, and named here.</param>
    public static ProjectContent Assign(ProjectContent content, string tab, IEnumerable<EffectPlace> places, string file, AutomaticEffects? automatic = null, ICollection<string>? notes = null) =>
        Each(content, tab, places, automatic, notes, EmmEffect.File, file, (entry, written) => entry with { Effect = EmmEffect.File, File = written, IsShown = entry.Material is null ? true : entry.IsShown });

    /// <summary>解除: the standard drawing, "none". Whether it is shown stays, and so do the lines of the materials (after_7). ASSUMED for a single material: that it gets "none" too.</summary>
    public static ProjectContent Remove(ProjectContent content, string tab, string id, int? material, AutomaticEffects? automatic = null) => Remove(content, tab, [new(id, material)], automatic);

    /// <inheritdoc cref="Assign(ProjectContent, string, IEnumerable{EffectPlace}, string, AutomaticEffects?, ICollection{string}?)"/>
    public static ProjectContent Remove(ProjectContent content, string tab, IEnumerable<EffectPlace> places, AutomaticEffects? automatic = null, ICollection<string>? notes = null) =>
        Each(content, tab, places, automatic, notes, EmmEffect.None, null, (entry, _) => entry with { Effect = EmmEffect.None, File = null });

    /// <summary>非表示/表示. The effect stays, and with a whole object what its materials say (after_4 to after_6).</summary>
    public static ProjectContent Hide(ProjectContent content, string tab, string id, int? material, bool isShown, AutomaticEffects? automatic = null) =>
        Hide(content, tab, [new(id, material)], isShown, automatic);

    /// <inheritdoc cref="Assign(ProjectContent, string, IEnumerable{EffectPlace}, string, AutomaticEffects?, ICollection{string}?)"/>
    public static ProjectContent Hide(ProjectContent content, string tab, IEnumerable<EffectPlace> places, bool isShown, AutomaticEffects? automatic = null, ICollection<string>? notes = null) =>
        Each(content, tab, places, automatic, notes, null, null, (entry, _) => entry with { IsShown = isShown });

    /// <param name="other">What the "Default" becomes when it is among the places; null when it cannot be.</param>
    /// <param name="change">Gets each entry, and how the list names the file.</param>
    private static ProjectContent Each(
        ProjectContent content, string tab, IEnumerable<EffectPlace> places, AutomaticEffects? automatic, ICollection<string>? notes, EmmEffect? other, string? file,
        Func<EmmEntry, string?, EmmEntry> change)
    {
        var list = new EffectList(content, automatic);
        var place = list.PlaceOf(tab);
        if (notes is not null)
        {
            var empty = places.Select(p => p.Id).Distinct().Select(id => (Id: id, File: list.FileWithoutVertices(id))).Where(o => o.File is not null).ToDictionary(o => o.Id, o => o.File!);
            if (empty.Count > 0 && places.Any(p => !empty.ContainsKey(p.Id)))
            {
                notes.Add(EffectTexts.LeftOut([.. empty.Values]));
                places = [.. places.Where(p => !empty.ContainsKey(p.Id))];
            }
        }

        string? written = null;
        var changed = new List<EffectPlace>();
        foreach (var (id, material) in places)
        {
            var isDefault = id == EmmTab.DefaultId && material is null && other is not null;
            if (!isDefault)
            {
                list.CheckObject(id, material);
            }
            else if (place > 0)
            {
                throw new EditException(EffectTexts.DefaultOfTarget);
            }

            written ??= file is null ? null : list.Written(file);
            if (isDefault)
            {
                list.SetDefault(new EmmEntry(EmmTab.DefaultId, null, other!.Value, written, null));
            }
            else
            {
                changed.Add(new(id, material));
            }
        }

        list.Change(place, changed, entry => change(entry, written));
        return list.Content;
    }

    /// <summary>
    /// default設定でリセット: what is said of the whole object goes, and it has again what it gets by itself. The lines of its materials stay (after_8). ASSUMED: those that its .emd has are as in the
    /// .emd again; no recording can tell whether they were put back or had only stayed.
    /// </summary>
    /// <param name="automatic">As the files are now: whoever wants an .emd counted that was changed since has it read before.</param>
    public static ProjectContent Reset(ProjectContent content, string tab, string id, AutomaticEffects? automatic = null)
    {
        var list = new EffectList(content, automatic);
        var place = list.PlaceOf(tab);
        list.CheckObject(id, null, needsVertices: false);
        var own = list.ByItself(place, id);
        list.Replace(place, id, entry => entry.Material is not null && !own.Any(o => o.Material == entry.Material), own);
        return list.Content;
    }

    /// <summary>The effect for what gets none by itself. As in MME all that is there already stays as it is (after_9): for that the edit has to know what the objects get by themselves.</summary>
    /// <param name="tab">Only the main screen has one: for an offscreen target the effect says it.</param>
    /// <param name="effect"><see cref="EmmEffect.None"/> or <see cref="EmmEffect.File"/>.</param>
    public static ProjectContent SetDefault(ProjectContent content, string tab, EmmEffect effect, string? file, AutomaticEffects? automatic = null)
    {
        var list = new EffectList(content, automatic);
        if (list.PlaceOf(tab) > 0)
        {
            throw new EditException(EffectTexts.DefaultOfTarget);
        }

        if (effect == EmmEffect.File && string.IsNullOrEmpty(file))
        {
            throw new EditException(EffectTexts.DefaultWithoutFile);
        }

        list.SetDefault(effect == EmmEffect.File ? new EmmEntry(EmmTab.DefaultId, null, EmmEffect.File, list.Written(file!), null) : new EmmEntry(EmmTab.DefaultId, null, EmmEffect.None, null, null));
        return list.Content;
    }

    /// <summary>
    /// モデル単位で設定読込: the object gets what the file says in this tab, and nothing of what it had there stays. ASSUMED, as nobody recorded it: that the lines of its materials go too, so that afterwards the
    /// object is as the file has it. Materials that the object has not are left out.
    /// </summary>
    /// <param name="folder">Full path of that of the .emd.</param>
    /// <param name="notes">Gets what the user should know: what of the file was left out, and why. Without it nobody would be told of an effect that cannot be used, so then it is a refusal.</param>
    public static ProjectContent ApplyEmd(ProjectContent content, string tab, string id, EmdData data, string folder, AutomaticEffects? automatic = null, ICollection<string>? notes = null)
    {
        var list = new EffectList(content, automatic);
        var place = list.PlaceOf(tab);
        list.CheckObject(id, null);
        var materials = list.MaterialsOf(id) ?? int.MaxValue;
        var ofObject = data.Tab.Entries.Where(e => e.Id == EmdData.Id).ToLookup(e => e.Material >= materials);
        var lines = new List<EmmEntry>();
        var refusals = new List<EditException>();
        foreach (var line in ofObject[false])
        {
            try
            {
                lines.Add(line with { Id = id, File = line.File is { } file ? Placed(file) : null });
            }
            catch (EditException refusal) when (notes is not null)
            {
                refusals.Add(refusal);
            }
        }

        if (lines.Count == 0)
        {
            throw refusals.Count > 0 ? refusals[0] : new EditException(EffectTexts.NothingToApply);
        }

        foreach (var note in data.Warnings.Concat(ofObject[true].Any() ? [EffectTexts.MaterialsLeftOut([.. ofObject[true].Select(l => l.Material!.Value).Distinct()], materials)] : []).Concat(refusals.Select(EffectTexts.LineLeftOut)))
        {
            notes?.Add(note);
        }

        list.Replace(place, id, _ => false, lines);
        return list.Content;

        string Placed(string file)
        {
            CheckPlace(file);
            return list.Written(ForeignPath.Full(file, folder) ?? file);
        }
    }

    /// <summary>モデル単位で設定保存: what the object has in this tab. A file in the folder of the .emd or in the one above it is named from there, any other in full (emd_paths, beside_paths).</summary>
    /// <param name="folder">Full path of that where the .emd is to be.</param>
    public static EmdData EmdOf(ProjectContent content, string tab, string id, string folder, AutomaticEffects? automatic = null)
    {
        var list = new EffectList(content, automatic);
        var place = list.PlaceOf(tab);
        list.CheckObject(id, null, needsVertices: false);
        folder = EffectNumbers.WithSeparator(folder);
        var above = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) is { } parent ? EffectNumbers.WithSeparator(parent) : null;
        var lines = list.LinesOf(place, id).Select(entry => entry with { Id = EmdData.Id }).Select(entry => entry.File is { } file ? entry with { File = Named(file) } : entry).ToImmutableArray();
        return new EmdData(new EmmTab(EmmTab.MainName, "", null, lines.IsEmpty ? [new EmmEntry(EmdData.Id, null, EmmEffect.None, null, null)] : lines), []);

        string Named(string written)
        {
            var file = Path.IsPathFullyQualified(written) ? Path.GetFullPath(written)
                : ForeignPath.Full(written, automatic?.MmdFolder is { } mmd ? Path.GetFullPath(mmd) : throw new EditException(EffectTexts.MmdFolderNotKnown)) ?? written;
            var name = file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? file[folder.Length..]
                : above is not null && file.StartsWith(above, StringComparison.OrdinalIgnoreCase) ? @"..\" + file[above.Length..] : file;
            CheckWritable(name);
            return name;
        }
    }

    /// <summary>設定を読込: all that another .emm says. Its objects are found by their numbers and files; what it does not say is what an object gets by itself.</summary>
    /// <param name="notes">Gets what the user should know, such as lines about objects that the project has not.</param>
    public static ProjectContent ReplaceAll(ProjectContent content, EmmData effects, AutomaticEffects? automatic = null, ICollection<string>? notes = null) =>
        Guarded(() => content with { Effects = EffectNumbers.For(effects, content.Document, NoFiles, automatic?.MmdFolder, notes ?? [], isOfProject: false) });

    /// <summary>設定を保存, and what each edit begins with: the list as MME would save it now, with a line for each object in each tab. The picture is the same with it.</summary>
    public static EmmData Complete(ProjectContent content, AutomaticEffects? automatic) => new EffectList(content, automatic).Content.Effects!;

    /// <summary>Whether two lists say the same.</summary>
    public static bool AreSame(EmmData a, EmmData b) => EffectNumbers.AreSame(a, b);

    internal static T Guarded<T>(Func<T> make)
    {
        try
        {
            return make();
        }
        catch (WriteException error)
        {
            throw new EditException(Speech.Details(error.Message));
        }
    }

    /// <exception cref="EditException">It is no effect by its ending.</exception>
    internal static void CheckKind(string file)
    {
        switch (Path.GetExtension(file).ToUpperInvariant())
        {
            case ".FX" or ".FXSUB" or ".FXM":
                return;
            case ".FXO":
                throw new EditException(EffectTexts.Compiled(file));
            default:
                throw new EditException(EffectTexts.NoEffect(file));
        }
    }

    internal static void CheckPlace(string file)
    {
        if (ForeignPath.Is(file))
        {
            throw new EditException(EffectTexts.Foreign(file));
        }

        if (ForeignPath.Refusal(file) is { } reason)
        {
            throw new EditException(EffectTexts.BadPlace(file, reason));
        }
    }

    internal static void CheckWritable(string file)
    {
        if (!FoundFiles.CanBeWritten(file, int.MaxValue))
        {
            var letter = file.EnumerateRunes().Select(r => r.ToString()).FirstOrDefault(r => !FoundFiles.CanBeWritten(r, int.MaxValue));
            throw new EditException(EffectTexts.NotWritable(file, letter ?? file));
        }
    }
}
