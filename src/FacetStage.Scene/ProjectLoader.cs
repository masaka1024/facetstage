using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>Reads a project and the files it names. See <see cref="Project.Load(string, AssetLocator)"/>.</summary>
/// <param name="name">Full path that the project has, or is to have.</param>
/// <param name="effects">Its list of effects, which need not be there; null for none.</param>
internal sealed class ProjectLoader(string name, string? effects, AssetLocator locator)
{
    private const int UsualWidth = 1280, UsualHeight = 720;
    private const string WithoutSound = "音なしで再生します。";

    private readonly List<string> _warnings = [];

    /// <summary>By the name in the project.</summary>
    private readonly Dictionary<string, string> _modelFiles = [];

    private readonly Dictionary<string, ModelData> _accessoryFiles = [];

    /// <summary>The accessories whose warnings were given: each file once.</summary>
    private readonly HashSet<string> _told = [];

    /// <summary>Full path of each effect that is there, and why another one is not, by their names in the .emm and the .emd files.</summary>
    private readonly Dictionary<string, string> _effectFiles = [], _missingEffects = [];

    public ProjectLoader(string pmm, AssetLocator locator)
        : this(pmm, Path.ChangeExtension(pmm, ".emm"), locator)
    {
    }

    /// <summary>What was read already; null when nothing was.</summary>
    private readonly Project? _before;

    private readonly CancellationToken _cancel;

    /// <summary>For <see cref="Project.For"/>.</summary>
    public ProjectLoader(Project before, CancellationToken cancel)
        : this(before.File, null, before.Locator) => (_before, _cancel) = (before, cancel);

    public PmmDocument ReadDocument() => ReadDocument(name);

    /// <param name="pmm">Where it stands now, for example a copy.</param>
    public PmmDocument ReadDocument(string pmm)
    {
        using var file = File.OpenRead(pmm);
        return PmmReader.Read(file, FindModel);
    }

    /// <summary>What <see cref="ReadDocument"/> has read.</summary>
    public Project BuildRead(PmmDocument document)
    {
        var project = Build(CameraInFile.Read(document), document.CameraNow);

        // So that one that is removed can come back when its file has gone meanwhile, as with the models.
        var data = project.Accessories.ToDictionary(a => a.Index, a => a.Data);
        return project.With(project.Document with { Accessories = [.. project.Document.Accessories.Select((a, i) => a with { Data = data.GetValueOrDefault(i) })] });
    }

    /// <param name="cameraAsRead">See <see cref="Project.CameraAsRead"/>.</param>
    public Project Build(PmmDocument document, PmmCameraNow? cameraAsRead = null) => Build(document, cameraAsRead, drawn => LoadEffects(document, drawn));

    /// <summary>For one of which something was read already: other models, accessories and effects.</summary>
    public Project Build(PmmDocument document, EmmData? emm)
    {
        // Two of these can run at once, when the user is quicker than the files are read.
        lock (locator)
        {
            return Build(document, _before!.CameraAsRead, _ => FilesOf(emm, document));
        }
    }

    /// <param name="loadEffects">Gets the objects whose files are there.</param>
    private Project Build(PmmDocument document, PmmCameraNow? cameraAsRead, Func<HashSet<ProjectObject>, (EmmData?, IReadOnlyDictionary<string, ProjectObject>)> loadEffects)
    {
        _warnings.AddRange(document.Warnings);
        _warnings.AddRange(document.Notes);
        var played = document.Models.Select(m => _before?.Models.FirstOrDefault(p => ModelMotion.AreOfOneModel(p.Source, m))).ToArray();
        var scenes = document.Models.Select((m, i) => played[i]?.Model ?? (m.Data is null ? null : new SceneModel(m.Data))).ToArray();
        var parents = new Parents(document, scenes, _warnings);
        var models = ImmutableArray.CreateBuilder<PlayedModel>();
        foreach (var (index, source) in document.Models.Index())
        {
            if (scenes[index] is { } scene)
            {
                var findParent = parents.For(($"モデル「{source.ShownName}」の外部親", $"the outside parent of the model \"{source.ShownNameEnglish}\""), $", on which the model \"{source.ShownNameEnglish}\" hangs");
                var motion = played[index]?.Motion.With(source, findParent) ?? new ModelMotion(source, scene.Data, findParent, _warnings);
                _warnings.AddRange(played[index] is null ? [] : motion.Warnings);
                models.Add(new PlayedModel(index, played[index]?.File ?? FileOf(source), source, scene, motion));
            }
        }

        foreach (var model in models.DistinctBy(m => m.File))
        {
            _warnings.AddRange(model.Model.Data.Warnings.Concat(model.Model.Warnings).Select(w => $"{Path.GetFileName(model.File)}: {w}"));
        }

        var accessories = document.Accessories.Index().Select(a => LoadAccessory(a.Index, a.Item, parents)).OfType<ProjectAccessory>().ToImmutableArray();
        var settings = document.Settings;
        if (settings.ScreenCapture is < 0 or > (int)ScreenCapture.Film)
        {
            _warnings.Add($"画面の取り込みの設定 {settings.ScreenCapture} は、MMDの画像とまだ比べていません。「しない」と同じように描きます。");
        }

        var sound = settings.PlaysSound ? Find("音", settings.SoundFile, WithoutSound) : settings.SoundFile.Text.Length > 0 ? locator.Find(settings.SoundFile) : null;
        var soundTime = sound is null ? default : File.GetLastWriteTimeUtc(sound);
        var (effects, objects) = loadEffects([.. models.Select(m => new ProjectObject(false, m.Index)), .. accessories.Select(a => new ProjectObject(true, a.Index))]);
        var beside = new Dictionary<string, EffectsBeside>(StringComparer.OrdinalIgnoreCase);
        var effectsBeside = models.Select(m => (Item: new ProjectObject(false, m.Index), File: m.File, Data: m.Model.Data)).Concat(accessories.Select(a => (Item: new ProjectObject(true, a.Index), File: a.File, Data: a.Data)))
            .ToDictionary(o => o.Item, o => beside.TryGetValue(o.File, out var known) ? known : beside[o.File] = FindBeside(o.File, o.Data));
        var (width, height) = Size(document.View);
        var camera = new ProjectCamera(document.Camera, parents.For(("カメラの追従先", "what the camera follows"), ", which the camera follows")).With(document.Camera, document.CameraNow, document.View.ViewAngle);
        var light = new ProjectLight(document.Light);
        var gravity = new ProjectGravity(document.Gravity);
        var selfShadow = new ProjectSelfShadow(document.SelfShadow);
        return new Project
        {
            File = name,
            Document = document,
            CameraAsRead = cameraAsRead,
            Width = width,
            Height = height,
            Models = models.ToImmutable(),
            Accessories = accessories,
            Camera = camera,
            Light = light,
            Gravity = gravity,
            SelfShadow = selfShadow,
            LastFrame = Project.LastFrameOf(models.ToImmutable(), accessories, camera, light, gravity, selfShadow),
            Sound = settings.PlaysSound && sound is not null ? _before?.Sound is { } known && _before.SoundFile == sound && _before.SoundTime == soundTime ? known : LoadSound(sound) : null,
            SoundFile = sound,
            SoundTime = soundTime,
            Picture = FindBackground("背景の画像", settings.Picture, settings.Picture.IsShown),
            Film = FindBackground("背景の動画", settings.Film, settings.Film.IsShown || settings.ScreenCapture == (int)ScreenCapture.Film),
            Effects = effects,
            EffectObjects = objects,
            EffectFiles = _effectFiles,
            MissingEffects = _missingEffects,
            EffectsBeside = effectsBeside,
            Warnings = [.. _warnings],
            Locator = locator,
        };
    }

    /// <summary>Where the file of a model is that was read before this project was made. When it has gone meanwhile the model is still there, with all that was read of it.</summary>
    private string FileOf(PmmModel source)
    {
        if (_modelFiles.TryGetValue(source.File, out var file))
        {
            return file;
        }

        if (_before is null)
        {
            return "";
        }

        if (locator.Find(source.File) is { } found)
        {
            return found;
        }

        WarnGone(($"モデル「{source.ShownName}」", $"the model \"{source.ShownNameEnglish}\""), source.File);
        return source.File;
    }

    private void WarnGone(Both what, string file) =>
        _warnings.Add(Notice.Of($"{what.Japanese}のファイル「{file}」がなくなっています。読み込んであった形で表示し、キーもそのまま残します。保存しても、次に開くときにはファイルが必要です。",
            $"The file \"{file}\" of {what.English} is not there any more. It is shown as it was loaded, and its keys stay. The project can be saved, but needs the file when it is opened again."));

    /// <summary>What <see cref="PmmReader"/> asks for. It adds the warning itself.</summary>
    private ModelData? FindModel(string written)
    {
        if (locator.Find(written) is not { } file)
        {
            return null;
        }

        var model = ModelLoader.Load(file);
        if (model.IsAccessory)
        {
            throw new FormatException("モデルではなく、アクセサリのファイルです。");
        }

        _modelFiles[written] = file;
        return model;
    }

    private ProjectAccessory? LoadAccessory(int index, PmmAccessory source, Parents parents)
    {
        const string Without = "このアクセサリだけを除きます。";
        _cancel.ThrowIfCancellationRequested();
        var what = $"アクセサリ「{source.Name}」";
        var english = $"the accessory {Notice.Named(source.Name.Text)}";
        var findParent = parents.For(($"{what}の親", $"the parent of {english}"), $", on which {english} hangs");
        if (_before?.Accessories.FirstOrDefault(a => a.Source.Number == source.Number && a.Source.File == source.File) is { } known)
        {
            return With(new LocatedAccessory(known.File, null, known.NamedFile), known.Data);
        }

        if (locator.FindAccessory(source.File) is not { File: var file } located)
        {
            if (source.Data is { } kept)
            {
                WarnGone((what, english), source.File);
                return With(new LocatedAccessory(source.File, null, source.File), kept);
            }

            WarnMissing(what, source.File, Without);
            return null;
        }

        try
        {
            if (source.Data is { IsAccessory: true } own)
            {
                return With(located, own);
            }

            if (!_accessoryFiles.TryGetValue(file, out var data))
            {
                data = ModelLoader.Load(file);
                _accessoryFiles.Add(file, data);
            }

            if (data.IsAccessory)
            {
                return With(located, data);
            }

            _warnings.Add($"{what}のファイル「{file}」は、アクセサリではなくモデルです。{Without}");
        }
        catch (Exception error) when (IsBadFile(error))
        {
            _warnings.Add($"{what}のファイル「{file}」を読めません。{FileProblem.Reason(error)}{Without}");
        }

        return null;

        ProjectAccessory With(LocatedAccessory file, ModelData data)
        {
            if (_told.Add(file.File))
            {
                _warnings.AddRange(data.Warnings.Select(w => $"{Path.GetFileName(file.File)}: {w}"));
            }

            return new ProjectAccessory(index, file, data, source, findParent);
        }
    }

    private WavData? LoadSound(string file)
    {
        _cancel.ThrowIfCancellationRequested();
        try
        {
            using var stream = File.OpenRead(file);
            return WavReader.Read(stream);
        }
        catch (Exception error) when (IsBadFile(error))
        {
            _warnings.Add($"音のファイル「{file}」を読めません。{FileProblem.Reason(error)}{WithoutSound}");
            return null;
        }
    }

    private (EmmData?, IReadOnlyDictionary<string, ProjectObject>) LoadEffects(PmmDocument document, HashSet<ProjectObject> drawn)
    {
        if (effects is not { } path || !File.Exists(path))
        {
            return (null, new Dictionary<string, ProjectObject>());
        }

        EmmData emm;
        try
        {
            using var stream = File.OpenRead(path);
            emm = EmmReader.Read(stream);
        }
        catch (Exception error) when (IsBadFile(error))
        {
            _warnings.Add($"エフェクトの割り当て「{path}」を読めません。{FileProblem.Reason(error)}標準の描き方で表示します。");
            return (null, new Dictionary<string, ProjectObject>());
        }

        _warnings.AddRange(emm.Warnings);
        var objects = EmmObjects.Match(emm, document, _warnings);
        FindEffects(emm);
        return (ProjectEffects.WithoutLostOwners(emm, objects, document, drawn), objects);
    }

    /// <summary>For a list that is no file: the objects have the numbers that they have in the project.</summary>
    private (EmmData?, IReadOnlyDictionary<string, ProjectObject>) FilesOf(EmmData? emm, PmmDocument document)
    {
        if (emm is null)
        {
            return (null, new Dictionary<string, ProjectObject>());
        }

        _warnings.AddRange(emm.Warnings);
        FindEffects(emm);
        return (emm, EmmObjects.Match(emm, document, _warnings));
    }

    private void FindEffects(EmmData emm)
    {
        foreach (var written in emm.Tabs.SelectMany(t => t.Entries.Append(t.Default)).Select(e => e?.File).OfType<string>())
        {
            FindEffect(written);
        }
    }

    private void FindEffect(string written)
    {
        if (_effectFiles.ContainsKey(written) || _missingEffects.ContainsKey(written))
        {
            return;
        }

        _cancel.ThrowIfCancellationRequested();
        var told = _warnings.Count;
        if ((_before?.EffectFiles.GetValueOrDefault(written) ?? Find("エフェクト", written, "このエフェクトは使いません。")) is { } file)
        {
            _effectFiles.Add(written, file);
        }
        else
        {
            _missingEffects.Add(written, _warnings.Count > told ? _warnings[^1] : "エフェクトのファイルの名前がありません。");
        }
    }

    /// <summary>
    /// What an object gets by itself from the files of its name. An .emd that cannot be read counts as none, and never keeps the project from opening. One that was read before and is still the same is
    /// not read again.
    /// </summary>
    private EffectsBeside FindBeside(string file, ModelData data)
    {
        _cancel.ThrowIfCancellationRequested();
        if (file.Length == 0)
        {
            return new EffectsBeside(null, [], null);
        }

        var (emd, fx) = (Path.ChangeExtension(file, ".emd"), Path.ChangeExtension(file, ".fx"));
        fx = File.Exists(fx) ? fx : null;
        var info = new FileInfo(emd);
        if (!info.Exists)
        {
            return new EffectsBeside(null, [], fx);
        }

        try
        {
            var stamp = (info.LastWriteTimeUtc, info.Length);
            if (_before?.EffectsBeside.Values.FirstOrDefault(b => b.Emd == emd && b.Stamp == stamp) is { } known)
            {
                foreach (var effect in known.Lines.Select(l => l.File).OfType<string>())
                {
                    FindEffect(effect);
                }

                _warnings.AddRange(known.Warnings);
                return known.Fx == fx ? known : known with { Fx = fx };
            }

            using var stream = info.OpenRead();
            var read = EmdReader.Read(stream);
            var folder = Path.GetDirectoryName(emd)!;
            var lines = ImmutableArray.CreateBuilder<EmmEntry>();
            var isOutside = false;
            foreach (var line in read.Tab.Entries)
            {
                if (line.Material >= data.Materials.Length)
                {
                    isOutside = true;
                    continue;
                }

                // One that must not be opened stays as it is written; looking for it says why.
                var place = line.File is { } written ? ForeignPath.Is(written) ? written : ForeignPath.Full(written, folder) ?? written : null;
                lines.Add(place is null ? line : line with { File = place });
                if (place is not null)
                {
                    FindEffect(place);
                }
            }

            var warnings = read.Warnings.Select(w => $"{Path.GetFileName(emd)}: {w}").ToList();
            if (isOutside)
            {
                warnings.Add($"エフェクトの割り当て「{emd}」に、モデルにない材質の番号があります（材質は{data.Materials.Length}個）。その行は使いません。");
            }

            _warnings.AddRange(warnings);
            return new EffectsBeside(emd, lines.ToImmutable(), fx) { Stamp = stamp, Warnings = [.. warnings] };
        }
        catch (Exception error) when (IsBadFile(error))
        {
            _warnings.Add($"エフェクトの割り当て「{emd}」を読めません。{FileProblem.Reason(error)}このファイルはないものとして表示します。");
            return new EffectsBeside(null, [], fx);
        }
    }

    /// <summary>Also one that is not shown: it can be switched on, and must not be written over.</summary>
    /// <param name="isSeen">Else the user is not told when it is missing.</param>
    private string? FindBackground(string what, PmmBackground background, bool isSeen) =>
        isSeen ? Find(what, background.File, "背景なしで再生します。") : background.File.Text.Length > 0 ? locator.Find(background.File) : null;

    private string? Find(string what, string written, string consequence)
    {
        if (written.Length == 0)
        {
            return null;
        }

        var file = locator.Find(written);
        if (file is null)
        {
            WarnMissing(what, written, consequence);
        }

        return file;
    }

    private void WarnMissing(string what, string written, string consequence)
    {
        var search = locator.Missing.FirstOrDefault(m => m.Written == written);
        _warnings.Add(search is { IsThere: true } ? $"{what}の{search.Refusal}{consequence}" : $"{what}のファイル「{written}」が見つかりません。{search?.Refusal}{consequence}");
    }

    private (int, int) Size(PmmView view)
    {
        if (Project.SizeOf(view) is { } size)
        {
            return size;
        }

        _warnings.Add($"画面の大きさ {view.Width}×{view.Height} は使えません。{UsualWidth}×{UsualHeight} にします。");
        return (UsualWidth, UsualHeight);
    }

    private static bool IsBadFile(Exception error) => error is FormatException or IOException or UnauthorizedAccessException;

    /// <summary>Turns the bones that a project names by numbers into bones of the models that are played.</summary>
    private sealed class Parents(PmmDocument document, SceneModel?[] scenes, List<string> warnings)
    {
        private readonly ProjectBones _bones = new(document);

        /// <param name="what">What looks for its parent, for the user; one warning is enough for each.</param>
        /// <param name="use">What the bone is for, behind its English name.</param>
        public Func<PmmBoneRef, OutsideParent> For(Both what, string use)
        {
            var (isSaid, isGuessSaid) = (false, false);
            return reference =>
            {
                // On the ground a bone stands like one without a parent.
                var parent = Find(reference);
                if (parent.IsNone && reference.IsBone && !isSaid)
                {
                    isSaid = true;
                    warnings.Add(Notice.Of($"{what.Japanese}になるモデル（番号 {reference.Model}）かボーンがありません。その間は、親なしで動かします。",
                        $"{char.ToUpperInvariant(what.English[0])}{what.English[1..]} is a model (number {reference.Model}) or a bone that is not there. As long as that is so, it moves without a parent."));
                }

                if (!isGuessSaid && !parent.IsNone && _bones.Match(reference) is (var model, var bone, true))
                {
                    isGuessSaid = true;
                    var name = ModelMotion.Few(("ボーン", "bone"), [ModelMotion.NameOf(scenes[model]!.Data.Bones[bone])]);
                    warnings.Add(ModelMotion.Guessed(document.Models[model], ($"{what.Japanese}になる{name.Japanese}", name.English + use), areMany: false));
                }

                return parent;
            };
        }

        private OutsideParent Find(PmmBoneRef reference) =>
            _bones.Find(reference) is var (model, bone) && scenes[model] is { } scene ? new OutsideParent(scene, bone) : OutsideParent.None;
    }
}
