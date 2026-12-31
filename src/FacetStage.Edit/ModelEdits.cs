using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What is in a project: its models and accessories.</summary>
/// <remarks>
/// What MMD does is known from the recordings new_project, model_add, model_delete, orders, parent_keep and parent_none; 編集の働き.md has it in a chapter of its own. A model or an accessory
/// that comes or goes changes what the .emm says too: <see cref="Do"/> does both.
/// </remarks>
public static partial class ModelEdits
{
    /// <summary>The file has one byte for the number, for each order, and for how many there are.</summary>
    private const int MostObjects = byte.MaxValue;

    /// <summary>What MMD 9.32 saves when nothing was done since it was started, or since 新規: the recording new_project.</summary>
    public static PmmDocument NewProject()
    {
        var camera = EditRules.DeletedFirstKey(new PmmCameraKey(0, 0, default, default, PmmBoneRef.None, [], false, 30, false));
        var light = EditRules.DeletedFirstKey(new PmmLightKey(0, default, default, false));
        var gravity = EditRules.DeletedFirstKey(new PmmGravityKey(0, false, 0, 0, default, false));
        var shadow = EditRules.DeletedFirstKey(new PmmSelfShadowKey(0, 1, 0, false));
        return new PmmDocument
        {
            Version = 2,
            View = new PmmView(1280, 720, 250, camera.ViewAngle, true, [true, true, true, true, true, true], 0),
            Models = [],
            Accessories = [],
            AccessoryPanel = new PmmAccessoryPanel(0, 0),
            Camera = [camera],
            CameraNow = new PmmCameraNow(camera.Position, new Vector3(0, 0, camera.Distance), camera.Angle, camera.IsPerspectiveOff, camera.Follow),
            Light = [light],
            LightNow = new PmmLightNow(light.Color, light.Direction),
            Gravity = [gravity],
            GravityNow = new PmmGravityNow(gravity.Strength, gravity.Noise, gravity.Direction, gravity.UsesNoise),
            SelfShadow = [shadow],
            Settings = new PmmSettings { TimelineState = [0, 0, 2], ShowsAxes = true, FirstAccessoryAfterModels = 1 },
            Unknown = [],
            Notes = [],
            Warnings = [],
        };
    }

    /// <summary>表示: whether the model is seen now. A key of the display makes it stay.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>; so in all of these.</param>
    public static PmmDocument Show(PmmDocument document, int place, bool isVisible) =>
        With(document, place, document.Models[place].IsVisible == isVisible, model => model with { IsVisible = isVisible });

    /// <summary>加算.</summary>
    public static PmmDocument SetAdditive(PmmDocument document, int place, bool isAdditive) =>
        With(document, place, document.Models[place].IsAdditive == isAdditive, model => model with { IsAdditive = isAdditive });

    /// <summary>セルフ影.</summary>
    public static PmmDocument SetSelfShadow(PmmDocument document, int place, bool hasShadow) =>
        With(document, place, document.Models[place].HasSelfShadow == hasShadow, model => model with { HasSelfShadow = hasShadow });

    /// <summary>エッジ太さ, for all outlines of the model: 1 is as its file has them.</summary>
    /// <exception cref="EditException">It is no size.</exception>
    public static PmmDocument SetEdgeSize(PmmDocument document, int place, float size) => size == document.Models[place].EdgeSize || (float.IsFinite(size) && size >= 0)
        ? With(document, place, document.Models[place].EdgeSize == size, model => model with { EdgeSize = size }) : throw new EditException(Speech.Say("エッジの太さは0以上です。変えませんでした。", "The thickness of the edge must be 0 or more. Nothing was changed."));

    /// <summary>Whether an IK is on now.</summary>
    /// <param name="ik">Position in <see cref="PmmModel.IkBones"/>.</param>
    public static PmmDocument SetIk(PmmDocument document, int place, int ik, bool isOn) =>
        With(document, place, document.Models[place].Now.Ik[ik] == isOn, model => model with { Now = model.Now with { Ik = model.Now.Ik.SetItem(ik, isOn) } });

    /// <summary>
    /// A model from a file, as MMD puts it in: at rest at frame 0, seen, drawn and calculated after all others, and it is the one that is worked on then. It gets the smallest number that is free,
    /// also one that a removed model had, and stands in the project in the order of the numbers (model_delete, after_2). A number that something names although no model has it is not free: only
    /// damaged files and those of other programs have such, and all of it would hang on the new model.
    /// </summary>
    /// <param name="file">The whole path.</param>
    /// <exception cref="EditException">The project cannot name this file, or it has as many models as the file of a project can hold.</exception>
    public static PmmDocument AddModel(PmmDocument document, string file, ModelData data)
    {
        CheckFile(file);
        CheckCount(document.Models.Length, Speech.Say("モデル", "models"));
        var number = FreeNumber(document.Models.Select(m => m.Number), NamedModels(document));
        var place = document.Models.Count(m => m.Number < number);
        var (bones, morphs) = ProjectNames.Of(data);
        ImmutableArray<int> parentable = [.. ModelInProject.ParentableBones(data)], iks = [.. data.IkOrder];
        ImmutableArray<bool> isOn = [.. iks.Select(_ => true)];
        var still = EditRules.CurvesWithoutSetting(null, isCamera: false);
        var model = new PmmModel
        {
            Number = number,
            Name = ProjectNames.OfModel(data.Name),
            NameEnglish = ModelInProject.NameEnglish(data),
            File = file,
            Data = data,
            BoneNames = bones,
            MorphNames = morphs,
            IkBones = iks,
            ParentableBones = parentable,
            Bones = [.. bones.Select(_ => ImmutableArray.Create(new PmmBoneKey(0, Vector3.Zero, Quaternion.Identity, still, false, false)))],
            Morphs = [.. morphs.Select(_ => ImmutableArray.Create(new PmmMorphKey(0, 0, false)))],
            Display = [new PmmDisplayKey(0, true, isOn, [.. parentable.Select(_ => PmmBoneRef.None)], false)],
            Now = new PmmModelNow([.. bones.Select((_, i) => new PmmBoneNow(Vector3.Zero, Quaternion.Identity, false, false, i == 0))], [.. morphs.Select(_ => 0f)], isOn,
                [.. parentable.Select(_ => new PmmParentNow(0, 0, PmmBoneRef.None))]),
            DrawOrder = OrderOfNext(document.Models.Select(m => m.DrawOrder), 1),
            CalculationOrder = OrderOfNext(document.Models.Select(m => m.CalculationOrder), 1),
            IsVisible = true,
            IsAdditive = false,
            EdgeSize = 1,
            HasSelfShadow = true,
            LastFrame = 0,
            Panel = new PmmModelPanel(0, [.. Enumerable.Range(1, 4).Select(panel => Array.FindIndex(data.Morphs, m => m.Panel == panel))], [.. new bool[ModelInProject.FrameMarks(data)]], 0),
        };
        return document with
        {
            Models = document.Models.Insert(place, model),
            Settings = document.Settings with
            {
                TimelineState = Pressed(document, 0),
                Ranges = document.Settings.Ranges is { } ranges ? ranges.Insert(Math.Min(place, ranges.Length), (number, NoRange)) : null,
            },
            View = document.View with { IsEditingCamera = false, SelectedModel = place },
        };
    }

    /// <summary>
    /// Without a model and its keys. The numbers of the others stay, as in MMD, so nothing that means them has to change; the orders close up. What followed it, in every key and now, follows
    /// nothing any more, with the values that it had: models, the camera and accessories alike (model_delete). Accessories that hung on it
    /// are hidden as long as they did, as in MMD: they would lie at the origin. カメラ編 is shown then.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static PmmDocument RemoveModel(PmmDocument document, int place)
    {
        var gone = document.Models[place];
        var (number, selected) = (gone.Number, document.View.SelectedModel);
        var models = document.Models.RemoveAt(place);
        return InCameraMode(document with
        {
            Models =
            [
                .. models.Select(m => Freed(m) with
                {
                    DrawOrder = m.DrawOrder > gone.DrawOrder ? m.DrawOrder - 1 : m.DrawOrder,
                    CalculationOrder = m.CalculationOrder > gone.CalculationOrder ? m.CalculationOrder - 1 : m.CalculationOrder,
                }),
            ],
            Camera = Each(document.Camera, k => Follows(k.Follow) ? k with { Follow = PmmBoneRef.None } : k),
            CameraNow = Follows(document.CameraNow.Follow) ? document.CameraNow with { Follow = PmmBoneRef.None } : document.CameraNow,
            Accessories = Each(document.Accessories, a => Each(a.Keys, Alone) is var keys && Alone(a.Now) is var now && keys == a.Keys && ReferenceEquals(now, a.Now)
                ? a : a with { Keys = keys, Now = now }),
            Settings = document.Settings with { Ranges = document.Settings.Ranges is { } ranges ? [.. ranges.Where((_, i) => i != place)] : null },
            View = document.View with { SelectedModel = Math.Clamp(selected > place ? selected - 1 : selected, 0, Math.Max(models.Length - 1, 0)) },
        });

        bool Follows(PmmBoneRef bone) => bone.IsBone && bone.Model == number;

        PmmAccessoryKey Alone(PmmAccessoryKey key) => Follows(key.Parent) ? key with { Parent = PmmBoneRef.None, IsVisible = false } : key;

        PmmModel Freed(PmmModel model) => model with
        {
            Display = Each(model.Display, k => k.Parents.Any(Follows) ? k with { Parents = Each(k.Parents, p => Follows(p) ? PmmBoneRef.None : p) } : k),
            Now = model.Now.Parents.Any(p => Follows(p.Parent))
                ? model.Now with { Parents = Each(model.Now.Parents, p => Follows(p.Parent) ? p with { Parent = PmmBoneRef.None } : p) } : model.Now,
        };
    }

    /// <summary>
    /// An accessory, as MMD puts it in: at the origin, opaque, without a parent, drawn after the other accessories, and it is the one that the panel shows (model_add, after). Its number is
    /// found as that of a model.
    /// </summary>
    /// <param name="file">The whole path of a .x or a .vac.</param>
    /// <param name="data">What it looks like; null when that is not known.</param>
    /// <param name="place">
    /// What the .vac says. ASSUMED, as no recording has one: its name, size, place and turn are those of the first key, and it hangs on the bone with that name of the model that was worked on
    /// last, or on nothing when that has none.
    /// </param>
    /// <exception cref="EditException">As for a model.</exception>
    public static PmmDocument AddAccessory(PmmDocument document, string file, ModelData? data = null, VacData? place = null)
    {
        CheckFile(file);
        CheckCount(document.Accessories.Length, Speech.Say("アクセサリ", "accessories"));
        var number = FreeNumber(document.Accessories.Select(a => a.Number));
        var at = document.Accessories.Count(a => a.Number < number);
        var key = new PmmAccessoryKey(0, true, 0, PmmBoneRef.None, Vector3.Zero, Vector3.Zero, 1, false, false);
        if (place is not null)
        {
            key = key with { Position = place.Position, Turn = place.Turn, Size = place.Size, Parent = Named(place.Bone) };
        }

        var accessory = new PmmAccessory
        {
            Number = number,
            Name = AccessoryName(place is { Name.Length: > 0 } ? place.Name : Path.GetFileName(file)),
            File = file,
            Data = data,
            DrawOrder = OrderOfNext(document.Accessories.Select(a => a.DrawOrder), 0),
            Keys = [key],
            Now = key,
            IsAdditive = false,
        };
        return InCameraMode(document with
        {
            Accessories = document.Accessories.Insert(at, accessory),
            AccessoryPanel = document.AccessoryPanel with { Selected = at },
        });

        PmmBoneRef Named(string bone)
        {
            if (bone.Length == 0 || (uint)document.View.SelectedModel >= (uint)document.Models.Length)
            {
                return PmmBoneRef.None;
            }

            var model = document.Models[document.View.SelectedModel];
            var names = ShownNames.Bones(model);
            if (names.IndexOf(bone) is >= 0 and var its)
            {
                return new PmmBoneRef(model.Number, its);
            }

            // What the file has can be cut or without a letter: then only when no other bone can be meant.
            int[] like = [.. Enumerable.Range(0, names.Length).Where(i => NameMap.CanBe(bone, names[i]))];
            return like is [var only] ? new PmmBoneRef(model.Number, only) : PmmBoneRef.None;
        }
    }

    /// <summary>
    /// Without an accessory and its keys. The numbers of the others stay; the panel shows the one that is drawn first (orders, after_4). ASSUMED: that the order closes up, as with the models,
    /// and that those behind the models stay there when one before them goes (after_4 removes one behind them), so that the picture of the others is the same.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Accessories"/>.</param>
    public static PmmDocument RemoveAccessory(PmmDocument document, int place)
    {
        var gone = document.Accessories[place].DrawOrder;
        var left = Each(document.Accessories.RemoveAt(place), a => a.DrawOrder > gone ? a with { DrawOrder = a.DrawOrder - 1 } : a);
        var after = document.Settings.FirstAccessoryAfterModels;
        if (gone < after && document.Accessories.Any(a => a.DrawOrder >= after))
        {
            document = document with { Settings = document.Settings with { FirstAccessoryAfterModels = after - 1 } };
        }

        return document with { Accessories = left, AccessoryPanel = document.AccessoryPanel with { Selected = left.IsEmpty ? 0 : left.IndexOf(left.MinBy(a => a.DrawOrder)!) } };
    }

    /// <summary>モデル描画順: 1 is drawn first. カメラ編 is shown then, as in MMD (orders).</summary>
    /// <param name="places">Each position in <see cref="PmmDocument.Models"/> once: the first is drawn first.</param>
    public static PmmDocument SetDrawOrder(PmmDocument document, IReadOnlyList<int> places) => Ordered(document, places, m => m.DrawOrder, 1, (m, order) => m with { DrawOrder = order });

    /// <summary>モデル計算順. MMD counts from 0 behind its window, and from 1 before (orders, after_2); only which one comes first means something.</summary>
    /// <param name="places">Each position in <see cref="PmmDocument.Models"/> once: the first is calculated first.</param>
    public static PmmDocument SetCalculationOrder(PmmDocument document, IReadOnlyList<int> places) =>
        Ordered(document, places, m => m.CalculationOrder, 0, (m, order) => m with { CalculationOrder = order });

    /// <summary>アクセサリ編集: in which order they are drawn, how they are called, and how many of them before the models (orders, after_3). In the project they stay where they are.</summary>
    /// <param name="order">Each position in <see cref="PmmDocument.Accessories"/> once, the first drawn first, and its name.</param>
    /// <param name="firstAfterModels">See <see cref="PmmSettings.FirstAccessoryAfterModels"/>.</param>
    public static PmmDocument SetAccessories(PmmDocument document, IReadOnlyList<(int Place, string Name)> order, int firstAfterModels)
    {
        CheckOrder([.. order.Select(o => o.Place)], document.Accessories.Length);
        var accessories = document.Accessories.ToBuilder();
        foreach (var (rank, (place, name)) in order.Index())
        {
            var old = accessories[place];
            accessories[place] = old.DrawOrder == rank && old.Name.Text == name ? old : old with { DrawOrder = rank, Name = old.Name.Text == name ? old.Name : AccessoryName(name) };
        }

        var isSame = accessories.SequenceEqual(document.Accessories, ReferenceEqualityComparer.Instance) && document.Settings.FirstAccessoryAfterModels == firstAfterModels;
        return isSame ? document : document with { Accessories = accessories.DrainToImmutable(), Settings = document.Settings with { FirstAccessoryAfterModels = firstAfterModels } };
    }

    /// <summary>An edit of these together with what it means for the effects: each object keeps its own under the number that it has then, one that goes takes them with it, a new one has none.</summary>
    /// <param name="mmdFolder">See <see cref="ProjectSaver"/>.</param>
    /// <param name="notes">Gets what the user should know.</param>
    public static ProjectContent Do(ProjectContent content, Func<PmmDocument, PmmDocument> edit, string? mmdFolder = null, ICollection<string>? notes = null)
    {
        var after = edit(content.Document);
        return ReferenceEquals(after, content.Document) ? content
            : content with { Document = after, Effects = content.Effects is { } effects ? EffectNumbers.After(effects, content.Document, after, mmdFolder, notes ?? []) : null };
    }

    /// <summary>3 when nothing was chosen, see <see cref="PmmSettings.Ranges"/>.</summary>
    private const int NoRange = 3;

    /// <summary>MMD's field for the name of an accessory, without its end.</summary>
    private const int AccessoryNameBytes = 99;

    /// <summary>What Shift_JIS lacks is "?", and what does not fit is cut, so that no name keeps the project from being saved.</summary>
    private static Cp932Text AccessoryName(string name) => ((Cp932Text)name).ForProject(AccessoryNameBytes);

    /// <summary>As when the user chooses it, but as part of the same step.</summary>
    private static PmmDocument InCameraMode(PmmDocument document) => document.View.IsEditingCamera ? document : NowEdits.WithoutOwnCamera(document with
    {
        View = document.View with { IsEditingCamera = true },
        Settings = document.Settings with { TimelineState = Pressed(document, 2) },
    });

    private static ImmutableArray<int> Pressed(PmmDocument document, int button) => document.Settings.TimelineState is { Length: 3 } state ? state.SetItem(2, button) : document.Settings.TimelineState;

    private static PmmDocument Ordered(PmmDocument document, IReadOnlyList<int> places, Func<PmmModel, int> orderOf, int first, Func<PmmModel, int, PmmModel> change)
    {
        CheckOrder(places, document.Models.Length);
        if (places.Zip(places.Skip(1)).All(p => orderOf(document.Models[p.First]) < orderOf(document.Models[p.Second])))
        {
            return document;
        }

        var models = document.Models.ToBuilder();
        foreach (var (rank, place) in places.Index())
        {
            models[place] = change(models[place], first + rank);
        }

        return InCameraMode(document with { Models = models.MoveToImmutable() });
    }

    private static void CheckOrder(IReadOnlyList<int> places, int count)
    {
        if (!places.Order().SequenceEqual(Enumerable.Range(0, count)))
        {
            throw new ArgumentException("Each place has to be there once.", nameof(places));
        }
    }

    /// <param name="named">To be left out as well, as long as there are others.</param>
    private static int FreeNumber(IEnumerable<int> used, IEnumerable<int>? named = null)
    {
        var taken = used.ToHashSet();
        int[] free = [.. Enumerable.Range(0, MostObjects + 1).Where(n => !taken.Contains(n))];
        return free.Except(named ?? []).Append(free[0]).First();
    }

    /// <summary>The numbers of all models on which something hangs, in every key and now, whether there is such a model or not.</summary>
    private static IEnumerable<int> NamedModels(PmmDocument document) =>
        document.Camera.Select(k => k.Follow).Append(document.CameraNow.Follow)
            .Concat(document.Accessories.SelectMany(a => a.Keys.Append(a.Now)).Select(k => k.Parent))
            .Concat(document.Models.SelectMany(m => m.Display.SelectMany(k => k.Parents).Concat(m.Now.Parents.Select(p => p.Parent))))
            .Where(bone => bone.IsBone).Select(bone => bone.Model);

    /// <summary>A file can have others than those that MMD counts: then behind the last, as long as there is room.</summary>
    private static int OrderOfNext(IEnumerable<int> orders, int first)
    {
        int[] all = [.. orders];
        return Math.Min(Math.Max(all.Length + first, all.DefaultIfEmpty(0).Max() + (all.Length == 0 ? first : 1)), byte.MaxValue);
    }

    private static void CheckCount(int count, string what)
    {
        if (count >= MostObjects)
        {
            throw new EditException(Speech.Say($"{what}は、1つの作品に{MostObjects}個までです。読み込みませんでした。", $"A project can have at most {MostObjects} {what}. It was not loaded."));
        }
    }

    /// <summary>
    /// Whether a model or an accessory from there can come into a project; so before it is read. A path that a project cannot have would keep it from being saved, and one on another PC would never be
    /// opened again: <see cref="ForeignPath"/>.
    /// </summary>
    /// <param name="file">The whole path.</param>
    /// <exception cref="EditException">It cannot; why, and what the user can do.</exception>
    public static void CheckFile(string file)
    {
        if (ForeignPath.Is(file))
        {
            throw new EditException(Speech.Say($"「{file}」は、ネットワークの場所（\\\\で始まる場所）にあります。安全のため、作品からはこの場所のファイルを開きません。"
                + "このPCにコピーするか、共有フォルダーにドライブ文字を割り当てて、そこから読み込んでください。読み込みませんでした。",
                $"\"{file}\" is on a network place (one that begins with \\\\). For safety, a project does not open files there. Please copy it to this PC, or give the shared folder a drive letter and load it from there. It was not loaded."));
        }

        if (((Cp932Text)file).ForProject().Text != file)
        {
            throw new EditException(Speech.Say($"「{file}」は、MMDの作品に書けない文字がフォルダーかファイルの名前にあるか、場所の名前が長すぎます。名前を変えるか、別の場所に置いてください。読み込みませんでした。",
                $"The folder or the file \"{file}\" has letters in its name that cannot be written into projects of MMD, or its place is too long. Please rename it or put it somewhere else. It was not loaded."));
        }
    }

    /// <returns>The same array when nothing in it changes.</returns>
    private static ImmutableArray<T> Each<T>(ImmutableArray<T> items, Func<T, T> change)
    {
        ImmutableArray<T>.Builder? after = null;
        for (var i = 0; i < items.Length; i++)
        {
            if (change(items[i]) is var item && !EqualityComparer<T>.Default.Equals(item, items[i]))
            {
                (after ??= items.ToBuilder())[i] = item;
            }
        }

        return after?.MoveToImmutable() ?? items;
    }

    private static PmmDocument With(PmmDocument document, int place, bool isSame, Func<PmmModel, PmmModel> change) =>
        isSame ? document : document with { Models = document.Models.SetItem(place, change(document.Models[place])) };
}
