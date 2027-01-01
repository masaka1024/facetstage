using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// Motions and poses from files and into files: モーションデータ読込 and 保存, ポーズデータ読込 and 保存. How MMD does it was recorded: vmd_load, vmd_save_part, vmd_names, camera_vmd and vpd. Bones and
/// expressions are found by their names. What cannot be found is told, and what MMD spoils there is not copied: chapters 10 and 11 of 編集の働き.md.
/// </summary>
public static class MotionFiles
{
    /// <summary>What MMD writes as the name of the model for a camera.</summary>
    private const string CameraName = "カメラ・照明";

    private const string PoseFileEnding = ".osm";

    /// <summary>The keys come to the frame of now, replace what is there and are the ones that are selected. What was changed without a key is lost.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <param name="frame">Where frame 0 of the motion goes.</param>
    /// <param name="notes">Gets what the user should know: which bones, expressions and IKs this model does not have.</param>
    /// <exception cref="EditException">Nothing of it can come here. Nothing was changed.</exception>
    public static PmmDocument LoadMotion(PmmDocument document, int model, VmdData motion, int frame, ICollection<string> notes)
    {
        if (document.View.IsEditingCamera || document.View.SelectedModel != model)
        {
            throw new ArgumentException("Only the model that is worked on gets a motion.", nameof(model));
        }

        KeyEdits.CheckFrame(frame, Speech.Say("読み込めません", "load at"));
        if (motion is { Bones.IsEmpty: true, Morphs.IsEmpty: true, Display.IsEmpty: true })
        {
            throw new EditException(motion is { Camera.IsEmpty: true, Light.IsEmpty: true, SelfShadow.IsEmpty: true } ? MotionTexts.NoKeys : MotionTexts.CameraToModel);
        }

        var (source, isMadeForIt) = (document.Models[model], IsMadeFor(document.Models[model], motion));
        var (bones, morphs, ik) = (NamesOfBones(source), NamesOfMorphs(source), new List<string>());
        var places = VmdNameIndex.Of(bones, VmdName.TrackSize);
        var axisOf = AxesOf(source);
        var keys = new Dictionary<TrackRef, PmmKey[]>();
        var lostBones = Place(motion.Bones, places, isMadeForIt, bone =>
        {
            var axis = axisOf(bone);
            return (new TrackRef(TrackKind.Bone, model, bone), key => new PmmBoneKey(At(key), key.Move, OnAxis(key.Turn, axis), Curves(key), key.IsPhysicsOff, true));
        }, keys);
        var lostMorphs = Place(motion.Morphs, VmdNameIndex.Of(morphs, VmdName.TrackSize), isMadeForIt, morph =>
            (new TrackRef(TrackKind.Morph, model, morph), key => new PmmMorphKey(At(key), key.Weight, true)), keys);
        if (!motion.Display.IsEmpty)
        {
            keys[new TrackRef(TrackKind.Display, model, 0)] = DisplayKeys(document, model, motion.Display, At, ik);
        }

        if (keys.Count == 0)
        {
            throw new EditException(MotionTexts.NothingFits([.. lostBones, .. lostMorphs]));
        }

        CheckLast(keys);
        foreach (var (kind, names) in new[] { (MotionTexts.Bone, lostBones), (MotionTexts.Morph, lostMorphs), (MotionTexts.Ik, ik) })
        {
            if (names.Count > 0)
            {
                notes.Add(MotionTexts.Missing(kind, names));
            }
        }

        // Expressions alone move no bone.
        return EditRules.WithReach(document, KeyEdits.EditShown(motion.Bones.IsEmpty && motion.Display.IsEmpty ? document : document.PutAnew(), new KeyPasting(keys)));

        int At(VmdKey key) => FrameOf(key, frame);
    }

    /// <summary>The selected keys of a model, with the first of them at frame 0. Of bones that have the same name in the file only the first is there: see <see cref="LostWhenSaved"/>.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <exception cref="EditException">No key is selected, or so many that the file could not be read again.</exception>
    public static VmdData SaveMotion(PmmDocument document, int model)
    {
        var source = document.Models[model];
        return SaveMotion(document, model, FirstOf([.. source.Bones, .. source.Morphs.Select(keys => keys.CastArray<PmmKey>()), source.Display]));
    }

    /// <summary>The same, but with this frame at 0, in front of which no key is selected.</summary>
    internal static VmdData SaveMotion(PmmDocument document, int model, int first)
    {
        var source = document.Models[model];
        var (boneNames, morphNames) = (NamesOfBones(source), NamesOfMorphs(source));
        var (bones, morphs) = (Written(WithSelected(source.Bones, boneNames), VmdName.TrackSize).Written, Written(WithSelected(source.Morphs, morphNames), VmdName.TrackSize).Written);
        var ik = WrittenIk(source, boneNames);
        var display = CountSelected(source.Display);
        CheckSize(VmdWriter.SizeOf(bones.Sum(b => CountSelected(source.Bones[b.Item])), morphs.Sum(m => CountSelected(source.Morphs[m.Item])), 0, 0, 0, display, display * ik.Count));
        return new VmdData
        {
            ModelName = NameOf(source).Text,
            Bones = [.. bones.Select(b => new VmdTrack<VmdBoneKey>(b.Name, [.. source.Bones[b.Item].Where(k => k.IsSelected).Select(
                k => new VmdBoneKey(k.Frame - first, k.Move, k.Turn, KeyCurves.ToVmdBone([.. Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(k, c))], k.IsPhysicsOff)))]))],
            Morphs = [.. morphs.Select(m => new VmdTrack<VmdMorphKey>(m.Name, [.. source.Morphs[m.Item].Where(k => k.IsSelected).Select(
                k => new VmdMorphKey(k.Frame - first, k.Weight))]))],
            Camera = [],
            Light = [],
            SelfShadow = [],
            Display = [.. source.Display.Where(k => k.IsSelected).Select(k => new VmdDisplayKey(k.Frame - first, k.IsVisible, [.. ik.Select(b => new VmdIk(b.Name, k.Ik[b.Item]))]))],
            Warnings = [],
        };
    }

    /// <summary>
    /// Of all bones, expressions and IKs of a model those that a motion can say. For each bone that cannot be told from another there, this other one: who loads the motion gives the keys to that one,
    /// also when the file does not have it itself. An IK is its position in <see cref="PmmModel.IkBones"/>.
    /// </summary>
    internal static (HashSet<int> Bones, Dictionary<int, int> AlikeBones, HashSet<int> Morphs, HashSet<int> Ik) InMotion(PmmModel model)
    {
        var names = NamesOfBones(model);
        var bones = Written(names.Index(), VmdName.TrackSize);
        return ([.. bones.Written.Select(b => b.Item)], bones.Alike.ToDictionary(b => b.Item, b => b.Other), [.. Written(NamesOfMorphs(model).Index(), VmdName.TrackSize).Written.Select(m => m.Item)], [.. WrittenIk(model, names).Select(ik => ik.Item)]);
    }

    /// <summary>The bones to which loading a motion brings a key with 物理オフ.</summary>
    internal static IEnumerable<int> MarkedBones(PmmModel model, VmdData motion) => Fitting(model, motion).Where(t => t.Track.Keys.Any(key => key.IsPhysicsOff)).Select(t => t.Bone);

    /// <summary>The entries of a motion that the model has a bone for, with this bone.</summary>
    internal static IEnumerable<(VmdTrack<VmdBoneKey> Track, int Bone)> Fitting(PmmModel model, VmdData motion)
    {
        var (index, isMadeForIt) = (VmdNameIndex.Of(NamesOfBones(model), VmdName.TrackSize), IsMadeFor(model, motion));
        return motion.Bones.Select(track => (Track: track, Bone: Find(index, track.Name, isMadeForIt) ?? -1)).Where(t => t.Bone >= 0);
    }

    /// <summary>For each bone, whether loading a motion with this turn would change it: it turns about one axis alone, and the turn is not about that.</summary>
    /// <returns>With null as the turn: whether that can be at all.</returns>
    internal static Func<int, Quaternion?, bool> ChangedWhenLoaded(PmmModel model)
    {
        var axisOf = AxesOf(model);
        return (bone, turn) => axisOf(bone) is { } axis && (turn is not { } its || OnAxis(its, axis) != its);
    }

    /// <summary>The keys of camera, light and self shadow come to the frame of now. The rest is as with a model, but what was selected stays
    /// selected beside them, as recorded in camera_vmd. A loaded camera follows nothing, as the file has no word for that.</summary>
    /// <param name="frame">Where frame 0 of the motion goes.</param>
    /// <exception cref="EditException">There are none. Nothing was changed.</exception>
    public static PmmDocument LoadCamera(PmmDocument document, VmdData motion, int frame)
    {
        KeyEdits.CheckFrame(frame, Speech.Say("読み込めません", "load at"));
        if (motion is { Camera.IsEmpty: true, Light.IsEmpty: true, SelfShadow.IsEmpty: true })
        {
            throw new EditException(motion is { Bones.IsEmpty: true, Morphs.IsEmpty: true, Display.IsEmpty: true } ? MotionTexts.NoKeys : MotionTexts.ModelToCamera);
        }

        if (!document.View.IsEditingCamera)
        {
            throw new EditException(MotionTexts.CameraToModel);
        }

        var keys = new Dictionary<TrackRef, PmmKey[]>();
        Add(TrackKind.Camera, motion.Camera, k => new PmmCameraKey(FrameOf(k, frame), k.Distance, k.Position, k.Angle, PmmBoneRef.None,
            KeyCurves.ToPmm([.. Enum.GetValues<CameraCurve>().Select(c => KeyCurves.Of(k, c))]), k.IsPerspectiveOff, k.ViewAngle, true));
        Add(TrackKind.Light, motion.Light, k => new PmmLightKey(FrameOf(k, frame), k.Color, k.Direction, true));
        Add(TrackKind.SelfShadow, motion.SelfShadow, k => new PmmSelfShadowKey(FrameOf(k, frame), k.Mode, k.Distance, true));
        CheckLast(keys);
        return EditRules.WithReach(document, KeyEdits.EditShown(document, new KeyPasting(keys, keepsSelection: true)), keys.Values.Max(its => its.Max(k => k.Frame)));

        void Add<T>(TrackKind kind, ImmutableArray<T> from, Func<T, PmmKey> convert)
        {
            if (!from.IsEmpty)
            {
                keys.Add(new TrackRef(kind, 0, 0), [.. from.Select(convert)]);
            }
        }
    }

    /// <summary>The selected keys of camera, light and self shadow, with the first of them at frame 0. MMD leaves out gravity and accessories: the file has no place for them.</summary>
    /// <exception cref="EditException">None of them is selected, or so many that the file could not be read again.</exception>
    public static VmdData SaveCamera(PmmDocument document)
    {
        var first = FirstOf([document.Camera, document.Light, document.SelfShadow]);
        CheckSize(VmdWriter.SizeOf(0, 0, CountSelected(document.Camera), CountSelected(document.Light), CountSelected(document.SelfShadow), 0, 0));
        return new VmdData
        {
            ModelName = CameraName,
            Bones = [],
            Morphs = [],
            Camera = [.. document.Camera.Where(k => k.IsSelected).Select(k => new VmdCameraKey(k.Frame - first, k.Distance, k.Position, k.Angle,
                KeyCurves.ToVmdCamera([.. Enum.GetValues<CameraCurve>().Select(c => KeyCurves.Of(k, c))]), k.ViewAngle, k.IsPerspectiveOff))],
            Light = [.. document.Light.Where(k => k.IsSelected).Select(k => new VmdLightKey(k.Frame - first, k.Color, k.Direction))],
            SelfShadow = [.. document.SelfShadow.Where(k => k.IsSelected).Select(k => new VmdSelfShadowKey(k.Frame - first, k.Mode, k.Distance))],
            Display = [],
            Warnings = [],
        };
    }

    /// <summary>The bones of the pose stand so, without a key, and are selected beside those that were. Expressions in it change nothing, as in MMD.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="notes">Gets what the user should know.</param>
    /// <exception cref="EditException">The model has none of the bones. Nothing was changed.</exception>
    public static PmmDocument LoadPose(PmmDocument document, int model, VpdData pose, ICollection<string>? notes = null)
    {
        if (pose.Bones.IsEmpty)
        {
            throw new EditException(pose.Morphs.IsEmpty ? MotionTexts.NoPose : MotionTexts.MorphsOfPose);
        }

        var places = new Dictionary<string, int>();
        foreach (var (bone, name) in NamesOfBones(document.Models[model]).Index())
        {
            places.TryAdd(name.Text, bone);
        }

        var (found, lost, axisOf) = (new List<int>(), new List<string>(), AxesOf(document.Models[model]));
        var now = document.Models[model].Now.Bones.ToBuilder();
        foreach (var its in pose.Bones)
        {
            if (its.Name.Length == 0 || !places.TryGetValue(its.Name, out var bone))
            {
                lost.Add(TimelineRows.Shown(its.Name));
                continue;
            }

            // Marked also where nothing changes. As long as it was in the file but for what six digits lose; one without any length is none.
            var turn = its.Turn.Length() < PoseEdits.ShortestTurn ? Quaternion.Identity : its.Turn;
            now[bone] = EditRules.Marked(now[bone], true) with { Move = its.Move, Turn = OnAxis(turn, axisOf(bone)) };
            found.Add(bone);
        }

        if (found.Count == 0)
        {
            throw new EditException(MotionTexts.NothingFits(lost));
        }

        if (lost.Count > 0)
        {
            notes?.Add(MotionTexts.Missing(MotionTexts.Bone, lost));
        }

        if (!pose.Morphs.IsEmpty)
        {
            notes?.Add(MotionTexts.MorphsOfPose);
        }

        var source = document.Models[model];
        document = document with { Models = document.Models.SetItem(model, source with { Now = source.Now with { Bones = now.MoveToImmutable() } }) };
        return KeySelection.Bones(document.PutAnew(), model, found, SelectMode.Add);
    }

    /// <summary>How the selected bones stand. No expressions, as in MMD.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <exception cref="EditException">No bone is selected.</exception>
    public static VpdData SavePose(PmmDocument document, int model)
    {
        var (source, names) = (document.Models[model], NamesOfBones(document.Models[model]));
        if (!source.Now.Bones.Any(b => b.IsSelected))
        {
            throw new EditException(MotionTexts.NoBoneSelected);
        }

        return new VpdData(NameOf(source).Text + PoseFileEnding, [.. OnceEach(SelectedBones(source, names)).Written.Select(b => new VpdBone(b.Name.Text, source.Now.Bones[b.Item].Move, source.Now.Bones[b.Item].Turn))], []);
    }

    /// <summary>What <see cref="SaveMotion"/> or <see cref="SavePose"/> cannot write as it is, for the user, before he saves; empty when all is well.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    public static IReadOnlyList<string> LostWhenSaved(PmmDocument document, int model, bool isPose) => LostWhenSaved(document, model, isPose, _ => false);

    /// <param name="isOnlyCompared">Whether a bone is among the selected ones only as another one has its name; it is not to be written itself.</param>
    internal static IReadOnlyList<string> LostWhenSaved(PmmDocument document, int model, bool isPose, Predicate<int> isOnlyCompared)
    {
        var source = document.Models[model];
        var (bones, morphs) = (NamesOfBones(source), NamesOfMorphs(source));
        var (realBones, realMorphs) = (ItemNames.OfBones(source), ItemNames.OfMorphs(source));
        var said = new List<string>();
        var (letters, alike, nameless) = (new List<string>(), new List<(string, string)>(), 0);
        if (isPose)
        {
            Look(SelectedBones(source, bones), realBones, OnceEach);
        }
        else
        {
            Look(WithSelected(source.Bones, bones), realBones, items => Written(items, VmdName.TrackSize), isOnlyCompared);
            Look(WithSelected(source.Morphs, morphs), realMorphs, items => Written(items, VmdName.TrackSize));
            if (source.Display.Any(k => k.IsSelected))
            {
                Look(source.IkBones.Select(bone => (bone, bones[bone])), realBones, items => Written(items, VmdName.IkSize));
            }
        }

        if (letters.Count > 0)
        {
            said.Add(MotionTexts.LettersLost([.. letters.Distinct()]));
        }

        if (alike.Count > 0)
        {
            said.Add(MotionTexts.AlikeInFile([.. alike.Distinct()]));
        }

        if (nameless > 0)
        {
            said.Add(MotionTexts.NoName(nameless));
        }

        return said;

        void Look<T>(IEnumerable<(int Item, Cp932Text Name)> items, ItemNames real, Func<IEnumerable<(int, Cp932Text)>, (List<(int Item, T Name)> Written, List<(int Item, int Other)> Alike)> write, Predicate<int>? isLeftOut = null)
        {
            (int Item, Cp932Text Name)[] all = [.. items];
            nameless += all.Count(i => i.Name.Text.Length == 0);
            letters.AddRange(all.Where(i => isLeftOut?.Invoke(i.Item) != true && i.Name.Text.Length > 0 && Loses(real[i.Item], i.Name.Text)).Select(i => real[i.Item]));
            alike.AddRange(write(all.Select(i => (i.Item, i.Name))).Alike.Select(i => (real[i.Item], real[i.Other])));
        }

        // What is only longer than a project can have it is no other letter.
        static bool Loses(string real, string written) => real != written && !real.StartsWith(written, StringComparison.Ordinal);
    }

    /// <summary>Whether the file names this model as the one that it was made for. MMD asks when it is another one.</summary>
    public static bool IsMadeFor(PmmModel model, VmdData motion) => motion.ModelName == VmdName.ToWrite(NameOf(model), VmdName.IkSize).Text
        // Until stage 5 this program wrote "caf?" for a model called "café".
        || motion.ModelName == VmdName.ToWrite(((Cp932Text)model.FullName).ForProject(), VmdName.IkSize).Text;

    /// <summary>Puts a motion into a file. What stood there stays when that fails: see <see cref="SafeFile"/>. No .bak, as the user was asked whether to replace it.</summary>
    /// <exception cref="EditException">It could not be written; why, for the user.</exception>
    public static void Save(string file, VmdData motion) => Save(file, stream => VmdWriter.Write(stream, motion));

    /// <inheritdoc cref="Save(string, VmdData)"/>
    public static void Save(string file, VpdData pose) => Save(file, stream => VpdWriter.Write(stream, pose));

    /// <inheritdoc cref="Save(string, VmdData)"/>
    internal static void Save(string file, Action<Stream> write, bool keepsBackup = false)
    {
        var isThere = File.Exists(file);
        try
        {
            var bytes = new MemoryStream();
            write(bytes);
            SafeFile.Replace(file, bytes.WriteTo, stream => Check(stream, bytes.ToArray()), keepsBackup);
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error) || error is WriteException or ArgumentException or NotSupportedException)
        {
            throw new EditException(SaveTexts.NotSaved(file, error, isThere));
        }

        static void Check(Stream stream, byte[] expected)
        {
            var bytes = new byte[expected.Length];
            if (stream.Length != expected.Length || stream.ReadAtLeast(bytes, bytes.Length, false) != bytes.Length || !bytes.AsSpan().SequenceEqual(expected))
            {
                throw Speech.Ours(new IOException(SaveTexts.FileDiffers));
            }
        }
    }

    /// <summary>Beyond every frame when it does not fit into a number.</summary>
    private static int FrameOf(VmdKey key, int frame) => (int)Math.Min((long)key.Frame + frame, int.MaxValue);

    private static void CheckLast(Dictionary<TrackRef, PmmKey[]> keys) => CheckLast(keys.Values.Max(its => its.Max(k => k.Frame)));

    private static void CheckLast(int last)
    {
        if (last > KeyEdits.LastFrame)
        {
            throw new EditException(MotionTexts.TooFar(last));
        }
    }

    private static long CountSelected<T>(ImmutableArray<T> keys) where T : PmmKey => keys.LongCount(k => k.IsSelected);

    /// <summary>Before any of it is made: a file that this program refuses as too large would be missed only when it is needed.</summary>
    private static void CheckSize(long bytes)
    {
        if (bytes > VmdReader.MaxSize)
        {
            throw new EditException(MotionTexts.TooLargeToSave(bytes, VmdReader.MaxSize));
        }
    }

    private static ImmutableArray<byte> Curves(VmdBoneKey key) => KeyCurves.ToPmm([.. Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(key, c))]);

    /// <summary>
    /// A bone that turns about one axis alone gets the turn onto it. Recorded with 左腕捩 and 左手捩, from VMD and VPD: how far it turns stays, also W to the last bit, and it turns to that side
    /// of the axis on which the turn of the file lies. One exactly across it turns forwards (vmd_across).
    /// </summary>
    private static Quaternion OnAxis(Quaternion turn, Vector3? axis)
    {
        const float close = 1e-6f;
        var way = new Vector3(turn.X, turn.Y, turn.Z);
        if (axis is not { } its)
        {
            return turn;
        }

        var along = (Vector3.Dot(way, its) < 0 ? -its : its) * way.Length();

        // What lies on it already stays to the last bit.
        return (along - way).Length() < close ? turn : new Quaternion(along, turn.W);
    }

    /// <summary>For each bone what <see cref="BoneDrags.OnlyAxis(PmmModel, int)"/> says, without looking up all names for each.</summary>
    private static Func<int, Vector3?> AxesOf(PmmModel model) =>
        ProjectBones.PlacesInFile(model)?.Bones is { } places ? bone => places[bone] >= 0 ? BoneDrags.OnlyAxis(model.Data!.Bones[places[bone]]) : null : _ => null;

    /// <summary>For each entry of the motion the track of the model with its name.</summary>
    /// <param name="isMadeForIt">Whether a name can be one that was cut, see <see cref="VmdNameIndex.IsGuess"/>. In a motion for another model it would move a wrong bone.</param>
    /// <param name="keys">Get what fits. When several entries mean one, the later wins on a frame.</param>
    /// <returns>The names of the others.</returns>
    private static List<string> Place<T>(ImmutableArray<VmdTrack<T>> tracks, VmdNameIndex index, bool isMadeForIt, Func<int, (TrackRef Track, Func<T, PmmKey> Convert)> to, Dictionary<TrackRef, PmmKey[]> keys)
        where T : VmdKey
    {
        var lost = new List<string>();
        foreach (var track in tracks)
        {
            if (Find(index, track.Name, isMadeForIt) is not { } item)
            {
                lost.Add(TimelineRows.Shown(track.Name.Text));
                continue;
            }

            var (its, convert) = to(item);
            keys[its] = [.. keys.GetValueOrDefault(its, []), .. track.Keys.Select(convert)];
        }

        return lost;
    }

    private static int? Find(VmdNameIndex index, VmdName name, bool isMadeForIt) => name.Key.Length > 0 && index.Find(name) is >= 0 and var item && (isMadeForIt || !index.IsGuess(name)) ? item : null;

    /// <summary>
    /// What the model hangs on stays as it is there, as the file has no word for it. An IK that a key does not name is on, whatever it was before or in the key in front
    /// (vmd_ik, where 左髪ＩＫ and 左足ＩＫ were off). ASSUMED: so also in a key that names none, as no recording has one.
    /// </summary>
    private static PmmKey[] DisplayKeys(PmmDocument document, int model, ImmutableArray<VmdDisplayKey> from, Func<VmdKey, int> at, List<string> lost)
    {
        // Before any is made: a file has room for many millions, and nothing else of the window goes on meanwhile.
        CheckLast(from.Max(at));
        var (source, motion) = (document.Models[model], new NowValues(document));
        var names = NamesOfBones(source);
        var index = VmdNameIndex.Of(source.IkBones.Select(bone => names[bone]), VmdName.IkSize);
        var (keys, known) = (new List<PmmKey>(), new HashSet<string>());
        foreach (var key in from)
        {
            var ik = source.IkBones.Select(_ => true).ToArray();
            foreach (var its in key.Ik)
            {
                // MMD itself cuts these before a letter that does not fit.
                if (Find(index, its.Bone, isMadeForIt: true) is { } item)
                {
                    ik[item] = its.IsOn;
                }
                else if (TimelineRows.Shown(its.Bone.Text) is var name && known.Add(name))
                {
                    lost.Add(name);
                }
            }

            keys.Add(new PmmDisplayKey(at(key), key.IsVisible, [.. ik], [.. motion.Display(model, at(key)).Parents.Select(p => p.Parent)], true));
        }

        return [.. keys];
    }

    /// <exception cref="EditException">No key is selected.</exception>
    private static int FirstOf(IEnumerable<IEnumerable<PmmKey>> tracks) =>
        tracks.SelectMany(keys => keys).Where(k => k.IsSelected).Select(k => (int?)k.Frame).Min() ?? throw new EditException(MotionTexts.NoKeySelected);

    /// <summary>MMD leaves a name of the project empty that Shift_JIS lacks, and can have cut it: so that of the model file goes first, as far as Shift_JIS has it.</summary>
    private static Cp932Text[] NamesOfBones(PmmModel model) => Names(model.BoneNames, ProjectBones.PlacesInFile(model)?.Bones, place => model.Data!.Bones[place].NameInFile);

    private static Cp932Text[] NamesOfMorphs(PmmModel model) => Names(model.MorphNames, ProjectBones.PlacesInFile(model)?.Morphs, place => model.Data!.Morphs[place].NameInFile);

    private static Cp932Text[] Names(ImmutableArray<Cp932Text> own, int[]? places, Func<int, Cp932Text> inFile) =>
        [.. own.Select((name, i) => (places is not null && places[i] >= 0 ? inFile(places[i]) : name.WithoutHalf()).ForMotion())];

    private static Cp932Text NameOf(PmmModel model) => (model.FullName == model.Name.Text ? model.Name : (Cp932Text)model.FullName).ForMotion();

    private static IEnumerable<(int Item, Cp932Text Name)> WithSelected<T>(ImmutableArray<ImmutableArray<T>> tracks, Cp932Text[] names) where T : PmmKey =>
        tracks.Index().Where(t => KeyEdits.HasSelected(t.Item)).Select(t => (t.Index, names[t.Index]));

    private static IEnumerable<(int Item, Cp932Text Name)> SelectedBones(PmmModel model, Cp932Text[] names) => model.Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => (b.Index, names[b.Index]));

    /// <summary>Items are not the bones but their places among the flags of a key.</summary>
    private static List<(int Item, VmdName Name)> WrittenIk(PmmModel source, Cp932Text[] boneNames) => Written(source.IkBones.Select((bone, place) => (place, boneNames[bone])), VmdName.IkSize).Written;

    /// <summary>MMD cuts the names of bones and expressions within a character, and those of IKs, for which it has 20 bytes itself, before one (recording vmd_names).</summary>
    private static (List<(int Item, VmdName Name)> Written, List<(int Item, int Other)> Alike) Written(IEnumerable<(int Item, Cp932Text Name)> items, int size) =>
        Once(items.Select(i => (i.Item, size == VmdName.IkSize ? VmdName.ToWrite(i.Name, size) : VmdName.ToWriteFull(i.Name, size))), name => name.Key);

    private static (List<(int Item, Cp932Text Name)> Written, List<(int Item, int Other)> Alike) OnceEach(IEnumerable<(int Item, Cp932Text Name)> items) => Once(items, name => name.Text);

    /// <summary>Two that are alike in a file would be one there, with the keys of both mixed. So the first alone is written, which is also the one that gets them when it is loaded.</summary>
    /// <param name="keyOf">What says in the file which one it is. Without a name it is none.</param>
    private static (List<(int Item, T Name)> Written, List<(int Item, int Other)> Alike) Once<T>(IEnumerable<(int Item, T Name)> items, Func<T, string> keyOf)
    {
        var (written, alike, known) = (new List<(int, T)>(), new List<(int, int)>(), new Dictionary<string, int>());
        foreach (var (item, name) in items)
        {
            if (keyOf(name) is not { Length: > 0 } key)
            {
                continue;
            }

            if (known.TryAdd(key, item))
            {
                written.Add((item, name));
            }
            else
            {
                alike.Add((item, known[key]));
            }
        }

        return (written, alike);
    }
}
