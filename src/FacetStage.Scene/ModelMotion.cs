using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>The motion of one model of a project. Bones and morphs are found by their names, as the model file may have changed.</summary>
public sealed class ModelMotion
{
    private readonly record struct BoneKey(int Frame, Vector3 Move, Quaternion Turn, KeyCurve X, KeyCurve Y, KeyCurve Z, KeyCurve Rotation, bool IsPhysicsOff)
    {
        public bool IsRest => Move == Vector3.Zero && Turn.IsIdentity && !IsPhysicsOff;
    }

    private readonly record struct DisplayKey(int Frame, bool IsVisible, bool[] Ik, OutsideParent[] Parents);

    private readonly ModelData _data;
    private readonly PmmModel _source;
    private readonly Func<PmmBoneRef, OutsideParent> _findParent;

    /// <summary>For each bone and morph of the project its position in the model; -1 when that has it no more.</summary>
    private readonly ImmutableArray<int> _bonePlaces, _morphPlaces;

    /// <summary>For the same, whether it can be another one: see <see cref="NameMap.Match"/>.</summary>
    private readonly ImmutableArray<bool> _isBoneGuess, _isMorphGuess;

    /// <summary>For each bone and morph of the project; without a track when it does not move.</summary>
    private readonly Track<BoneKey>[] _boneTracks;
    private readonly Track<PmmMorphKey>[] _morphTracks;

    /// <summary>With the frames at which the outer parent of the bone changes.</summary>
    private readonly (int Bone, KeyTrack<BoneKey> Track, int[] Switches)[] _bones;
    private readonly (int Morph, KeyTrack<PmmMorphKey> Track)[] _morphs;
    private readonly DisplayKey[] _displayKeys;
    private readonly KeyTrack<DisplayKey> _display;

    /// <summary>What the model hangs on now, for each of <see cref="_parentable"/>.</summary>
    private readonly OutsideParent[] _nowParents;

    /// <summary>The bones that the values of a <see cref="DisplayKey"/> are for; -1 when the model has them no more.</summary>
    private readonly int[] _ikBones, _parentable;

    /// <param name="data">The model that is played.</param>
    /// <param name="findParent">What an outside parent of the project means, or none when it is missing.</param>
    public ModelMotion(PmmModel source, ModelData data, Func<PmmBoneRef, OutsideParent> findParent, List<string> warnings)
        : this(source, data, findParent, before: null, hasOtherParents: true)
    {
        var said = new List<string>();
        Warn(("ボーン", "bone"), [.. MissingOf(_boneTracks, _bonePlaces).Select(i => ShownNames.Bones(source)[i])]);
        Warn(("モーフ", "facial expression"), [.. MissingOf(_morphTracks, _morphPlaces).Select(i => ShownNames.Morphs(source)[i])]);
        Bone[] bones = [.. Enumerable.Range(0, _bonePlaces.Length).Where(i => _isBoneGuess[i] && IsUsed(i)).Select(i => data.Bones[_bonePlaces[i]])];
        Morph[] morphs = [.. Enumerable.Range(0, _morphPlaces.Length).Where(i => _isMorphGuess[i] && (_morphTracks[i].Keys is not null || (i < source.Now.Morphs.Length && source.Now.Morphs[i] != 0))).Select(i => data.Morphs[_morphPlaces[i]])];
        if (bones.Length + morphs.Length > 0)
        {
            var (ofBones, ofMorphs) = (Few(("ボーン", "bone"), [.. bones.Select(NameOf)]), Few(("モーフ", "facial expression"), [.. morphs.Select(m => NameOf(m.Name, m.NameEnglish))]));
            said.Add(Guessed(source, ("作品で使っている" + Joined("と", ofBones.Japanese, ofMorphs.Japanese), Joined(" and ", ofBones.English, ofMorphs.English) + " that the project uses"), bones.Length + morphs.Length > 1));
        }

        warnings.AddRange(Warnings = [.. said]);

        static IEnumerable<int> MissingOf<T>(Track<T>[] tracks, ImmutableArray<int> places) => Enumerable.Range(0, tracks.Length).Where(i => tracks[i].Keys is not null && places[i] < 0);

        void Warn(Both what, string[] names)
        {
            if (names.Length > 0)
            {
                var (japanese, _) = Few(what, [.. names.Select(name => new Both(name, name))]);
                var (these, english) = Counted(what, [.. names.Select(name => new Both(name, name))]);
                said.Add(Notice.Of($"モデル「{source.ShownName}」のファイルに、動きのある{japanese}がありません。その動きは使いません。",
                    $"The file of the model \"{source.ShownNameEnglish}\" does not have {these}, which the project moves: {english}. {(names.Length > 1 ? "Their" : "Its")} motion is not used."));
            }
        }

        // It moves, or is switched as an IK or has an outer parent, by a key or just now: what has no key yet is seen as well when the project is opened.
        bool IsUsed(int bone) => _boneTracks[bone].Keys is not null || (bone < source.Now.Bones.Length && source.Now.Bones[bone] is var now && (now.Move != Vector3.Zero || !now.Turn.IsIdentity || now.IsPhysicsOff))
            || (source.IkBones.IndexOf(bone) is >= 0 and var ik && source.Display.Select(k => k.Ik).Append(source.Now.Ik).Any(on => ik < on.Length && !on[ik]))
            || (source.ParentableBones.IndexOf(bone) is >= 0 and var hung && source.Display.Select(k => k.Parents).Append([.. source.Now.Parents.Select(p => p.Parent)]).Any(its => hung < its.Length && its[hung] != PmmBoneRef.None));
    }

    /// <summary>As the lists of the English window have it: see SpokenNames.</summary>
    internal static Both NameOf(Bone bone) => NameOf(bone.Name, bone.NameEnglish);

    private static Both NameOf(string name, string english) => (name, string.IsNullOrWhiteSpace(english) ? name : english);

    /// <summary>What they are and their names, such as: ボーン「頭」、「首」, the bones "head", "neck". Empty without any.</summary>
    internal static Both Few(Both what, Both[] names) => names.Length == 0 ? ("", "") : (
        what.Japanese + string.Join("、", names.Take(MostNamed).Select(n => n.Japanese.Length == 0 ? "（名前なし）" : $"「{n.Japanese}」")) + (names.Length > MostNamed ? $"など {names.Length} 個" : ""),
        $"the {what.English}{(names.Length > 1 ? "s" : "")} {Counted(what, names).Names}");

    /// <summary>The same for an English sentence that names them at its end.</summary>
    private static (string These, string Names) Counted(Both what, Both[] names) => (
        names.Length > 1 ? $"these {what.English}s" : $"this {what.English}",
        string.Join(", ", names.Take(MostNamed).Select(n => Notice.Named(n.English))) + (names.Length > MostNamed ? $" and {names.Length - MostNamed} more" : ""));

    private const int MostNamed = 5;

    private static string Joined(string and, params string[] parts) => string.Join(and, parts.Where(part => part.Length > 0));

    /// <summary>For the user: see <see cref="NameMap.Match"/>.</summary>
    /// <param name="what">With the names in the file of the model.</param>
    internal static string Guessed(PmmModel source, Both what, bool areMany) => Notice.Of(
        $"モデル「{source.ShownName}」のファイルが、作品を作ったときと違います。{what.Japanese}は、作品の中の名前だけでは見分けられないので、数や場所で合わせました。"
            + "別の物に付いていないか、確かめてください。元のモデルのファイルに戻せば、正しく合います。",
        $"The file of the model \"{source.ShownNameEnglish}\" is not the one with which the project was made. The names in the project are not enough to tell {(areMany ? "these" : "this")} apart: {what.English}. "
            + $"{(areMany ? "They were matched by their" : "It was matched by its")} number or place. Please check that nothing is on the wrong one. With the earlier file of the model everything is right again.");

    /// <param name="before">Of the same model; what did not change since is taken from it.</param>
    /// <param name="hasOtherParents">Whether <paramref name="findParent"/> is not that of <paramref name="before"/>.</param>
    private ModelMotion(PmmModel source, ModelData data, Func<PmmBoneRef, OutsideParent> findParent, ModelMotion? before, bool hasOtherParents)
    {
        (_data, _source, _findParent, Warnings) = (data, source, findParent, before?.Warnings ?? []);
        (_bonePlaces, _isBoneGuess) = before is not null ? (before._bonePlaces, before._isBoneGuess) : NameMap.OfBones(source.BoneNames, data);
        (_morphPlaces, _isMorphGuess) = before is not null ? (before._morphPlaces, before._isMorphGuess) : NameMap.OfMorphs(source.MorphNames, data);
        // A bone without a motion keeps what SceneModel.Reset gives it.
        _boneTracks = TracksOf(source.Bones, before?._source.Bones, before?._boneTracks, keys => TrackOf(keys, Convert, k => k.Frame, k => k.IsRest));
        _morphTracks = TracksOf(source.Morphs, before?._source.Morphs, before?._morphTracks, keys => TrackOf(keys, k => k, k => k.Frame, k => k.Weight == 0));

        int Position(int named) => (uint)named < (uint)_bonePlaces.Length ? _bonePlaces[named] : -1;
        _ikBones = before?._ikBones ?? [.. source.IkBones.Select(Position)];
        // -1 stands for the whole model; the place after the last bone does so here.
        _parentable = before?._parentable ?? [.. source.ParentableBones.Select(b => b == -1 ? data.Bones.Length : Position(b))];
        var isDisplaySame = !hasOtherParents && before is not null && before._source.Display == source.Display;
        _displayKeys = isDisplaySame ? before!._displayKeys
            : [.. source.Display.Select(k => new DisplayKey(k.Frame, k.IsVisible, [.. k.Ik], [.. k.Parents.Select(findParent)])).OrderBy(k => k.Frame)];
        _display = isDisplaySame ? before!._display : new KeyTrack<DisplayKey>(_displayKeys, k => k.Frame, new DisplayKey(0, true, [], []));
        _nowParents = !hasOtherParents && before is not null && before._source.Now.Parents == source.Now.Parents ? before._nowParents : [.. source.Now.Parents.Select(p => findParent(p.Parent))];
        _bones = isDisplaySame && before!._boneTracks == _boneTracks ? before._bones
            : [.. Moving(_boneTracks, _bonePlaces).Select(i => (_bonePlaces[i], _boneTracks[i].Keys!, SwitchesOf(_bonePlaces[i])))];
        _morphs = before is not null && before._morphTracks == _morphTracks ? before._morphs : [.. Moving(_morphTracks, _morphPlaces).Select(i => (_morphPlaces[i], _morphTracks[i].Keys!))];
        LastFrame = _boneTracks.Select(t => t.LastFrame).Concat(_morphTracks.Select(t => t.LastFrame)).Append(_display.LastFrame).Max();

        static IEnumerable<int> Moving<T>(Track<T>[] tracks, ImmutableArray<int> places) => Enumerable.Range(0, tracks.Length).Where(i => tracks[i].Keys is not null && places[i] >= 0);

        int[] SwitchesOf(int bone)
        {
            var place = Array.IndexOf(_parentable, bone);
            OutsideParent At(DisplayKey key) => place < key.Parents.Length ? key.Parents[place] : OutsideParent.None;
            return place < 0 ? [] : [.. _displayKeys.Zip(_displayKeys.Skip(1)).Where(p => At(p.First) != At(p.Second)).Select(p => p.Second.Frame)];
        }
    }

    /// <summary>What of the motion the file of the model has no more, for the user.</summary>
    internal ImmutableArray<string> Warnings { get; }

    /// <param name="Keys">Null when nothing moves by them.</param>
    /// <param name="LastFrame">Also then.</param>
    private readonly record struct Track<T>(KeyTrack<T>? Keys, int LastFrame);

    /// <summary>For each bone or morph its track, those that are the same as before without any work.</summary>
    private static Track<T>[] TracksOf<TKey, T>(
        ImmutableArray<ImmutableArray<TKey>> keys, ImmutableArray<ImmutableArray<TKey>>? before, Track<T>[]? tracks, Func<ImmutableArray<TKey>, Track<T>> make)
    {
        if (before is not { } old || tracks is null)
        {
            return [.. keys.Select(make)];
        }

        Track<T>[]? after = null;
        for (var i = 0; i < keys.Length && keys != old; i++)
        {
            if (keys[i] != old[i])
            {
                (after ??= [.. tracks])[i] = make(keys[i]);
            }
        }

        return after ?? tracks;
    }

    private static Track<T> TrackOf<TKey, T>(ImmutableArray<TKey> keys, Func<TKey, T> convert, Func<T, int> frameOf, Predicate<T> isRest)
    {
        T[] all = [.. keys.Select(convert)];
        return new Track<T>(Array.TrueForAll(all, isRest) ? null : new KeyTrack<T>(all, frameOf, default!), all.Select(frameOf).DefaultIfEmpty().Max());
    }

    /// <summary>
    /// The motion of the same model after an edit. Only the tracks that are other objects are made anew, all else is shared; so it costs as much as the edit is large. Both can go
    /// on being used, by the same thread.
    /// </summary>
    /// <param name="source">With the same bones and morphs, and beside the same models: only then the parents are still those.</param>
    /// <exception cref="ArgumentException">It is another model.</exception>
    public ModelMotion With(PmmModel source) => ReferenceEquals(source, _source) ? this
        : AreOfOneModel(source, _source) ? new ModelMotion(source, _data, _findParent, this, hasOtherParents: false) : throw new ArgumentException("The keys belong to another model.", nameof(source));

    /// <summary>The same beside other models, on which it hangs from now on.</summary>
    internal ModelMotion With(PmmModel source, Func<PmmBoneRef, OutsideParent> findParent) => new(source, _data, findParent, this, hasOtherParents: true);

    /// <summary>Whether two states of a project have the same model there, with the same bones and morphs, whatever its keys are.</summary>
    internal static bool AreOfOneModel(PmmModel a, PmmModel b) => a.Data == b.Data && a.Number == b.Number && a.BoneNames == b.BoneNames && a.MorphNames == b.MorphNames
        && a.IkBones == b.IkBones && a.ParentableBones == b.ParentableBones;

    /// <summary>For each entry of <see cref="PmmModel.BoneNames"/> its position in the bones of the model file; -1 when that has it no more.</summary>
    internal ImmutableArray<int> BonePlaces => _bonePlaces;

    /// <summary>The frame of the last key.</summary>
    public int LastFrame { get; }

    /// <summary>
    /// What the panels of the model show at a frame when nothing was changed by hand: just what <see cref="Apply"/> gives the bones and morphs, but with the
    /// numbers of the project and also for those that the model file has no more. Which bones are selected stays.
    /// </summary>
    public PmmModelNow ValuesAt(int frame) => ValuesAt(_source, frame, bone => !_findParent(bone).IsNone);

    /// <param name="isThere">Whether a bone that others hang on is there.</param>
    internal static PmmModelNow ValuesAt(PmmModel model, int frame, Func<PmmBoneRef, bool> isThere)
    {
        var display = DisplayAt(model, frame, out var parents);
        return new PmmModelNow(
            [.. model.Bones.Select((_, i) => BoneAt(model, i, frame, isThere))], [.. model.Morphs.Select((_, i) => MorphAt(model, i, frame))], display.Ik, parents);
    }

    /// <summary>One bone of <see cref="ValuesAt(int)"/>.</summary>
    internal static PmmBoneNow BoneAt(PmmModel model, int bone, int frame, Func<PmmBoneRef, bool> isThere)
    {
        var time = FrameOfBones(frame, model.Display.Before(frame, out _, out _));
        var key = model.Bones[bone].Before(time, out var next, out var t);
        // The curves of the first one do not matter.
        var (from, to) = (new BoneKey(key.Frame, key.Move, Unit(key.Turn), default, default, default, default, key.IsPhysicsOff), Convert(next));
        var old = model.Now.Bones[bone];
        var place = model.ParentableBones.IndexOf(bone);
        int[] switches = place < 0 || model.Display.Length == 1 ? []
            : [.. model.Display.Zip(model.Display.Skip(1)).Where(p => ParentOf(p.First) != ParentOf(p.Second)).Select(p => p.Second.Frame)];
        var (move, turn) = Between(from.Move, from.Turn, to, Rate(from, to, time, t, switches));
        var now = new PmmBoneNow(move, turn, false, MmdAssumptions.IsPhysicsOff(from.IsPhysicsOff, to.IsPhysicsOff), old.IsSelected);
        return now == old ? old : now;

        // As when it is played: from none to the ground is no other parent.
        PmmBoneRef ParentOf(PmmDisplayKey key) => place < key.Parents.Length && isThere(key.Parents[place]) ? key.Parents[place] : PmmBoneRef.None;
    }

    /// <inheritdoc cref="BoneAt"/>
    internal static float MorphAt(PmmModel model, int morph, int frame)
    {
        var from = model.Morphs[morph].Before(FrameOfBones(frame, model.Display.Before(frame, out _, out _)), out var to, out var t);
        return Weight(from, to, t);
    }

    /// <param name="parents">
    /// With the frame of the key that says so and that of the next key, also for the ground; zeros when the bone hangs on nothing. Confirmed by the recordings
    /// parent_keep and parent_none. ASSUMED: 0 when there is no next key.
    /// </param>
    /// <returns>The key that counts at the frame.</returns>
    internal static PmmDisplayKey DisplayAt(PmmModel model, int frame, out ImmutableArray<PmmParentNow> parents)
    {
        var key = model.Display.Before(frame, out var next, out _);
        var end = next.Frame > key.Frame ? next.Frame : 0;
        parents = [.. key.Parents.Select(p => p.IsNone ? new PmmParentNow(0, 0, p) : new PmmParentNow(key.Frame, end, p))];
        return key;
    }

    /// <summary>
    /// Gives the model the values of a time. Nothing of what it had before remains; only <see cref="SceneModel.PhysicsPoses"/> count, if there are any.
    /// </summary>
    /// <param name="model">With the same data as this motion was made for.</param>
    public void Apply(float frame, SceneModel model)
    {
        Begin(model);
        ref readonly var display = ref _display.Before(frame, out _, out _);
        frame = FrameOfBones(frame, display.IsVisible, display.Frame);
        var moves = model.Moves;
        var rotations = model.Rotations;
        var physicsOff = model.PhysicsOff;
        foreach (var (bone, track, switches) in _bones)
        {
            ref readonly var from = ref track.Before(frame, out var to, out var t);
            t = Rate(from, to, frame, t, switches);
            physicsOff[bone] = MmdAssumptions.IsPhysicsOff(from.IsPhysicsOff, to.IsPhysicsOff);
            var (move, turn) = (from.Move, from.Turn);
            if (physicsOff[bone] && !from.IsPhysicsOff)
            {
                model.StartsFromPhysics[bone] = true;
                if (model.PhysicsPoses?[bone] is { } place)
                {
                    (move, turn) = place;
                }
            }

            (moves[bone], rotations[bone]) = Between(move, turn, to, t);
        }

        var weights = model.Morphs;
        foreach (var (morph, track) in _morphs)
        {
            var from = track.Before(frame, out var to, out var t);
            weights[morph] = Weight(from, to, t);
        }

        SetDisplay(model, display.IsVisible, display.Ik, display.Parents);
    }

    /// <summary>
    /// Gives the model what the panels show now (<see cref="PmmModel.Now"/>), be it registered or not. When nothing was changed by hand it is just what <see cref="Apply"/> gives for that
    /// frame. ASSUMED: a bone that keys are just taking out of physics stands where the panel says, not on the way from where physics had it, as the project keeps no such place.
    /// So hair jumps when a film stops there and the values of now are shown: by up to 1.37 at 420 in physics_2, and by nothing at the other frames that were tried.
    /// </summary>
    /// <param name="model">As for <see cref="Apply"/>.</param>
    public void ApplyNow(SceneModel model)
    {
        Begin(model);
        var now = _source.Now;
        var moves = model.Moves;
        var rotations = model.Rotations;
        var physicsOff = model.PhysicsOff;
        var weights = model.Morphs;
        for (var i = 0; i < Math.Min(_bonePlaces.Length, now.Bones.Length); i++)
        {
            if (_bonePlaces[i] is >= 0 and var bone)
            {
                (moves[bone], rotations[bone], physicsOff[bone]) = (now.Bones[i].Move, now.Bones[i].Turn, now.Bones[i].IsPhysicsOff);
            }
        }

        for (var i = 0; i < Math.Min(_morphPlaces.Length, now.Morphs.Length); i++)
        {
            if (_morphPlaces[i] is >= 0 and var morph)
            {
                weights[morph] = now.Morphs[i];
            }
        }

        SetDisplay(model, _source.IsVisible, now.Ik.AsSpan(), _nowParents);
    }

    private void Begin(SceneModel model)
    {
        if (model.Data != _data)
        {
            throw new ArgumentException("The motion was made for another model.", nameof(model));
        }

        model.Reset();
    }

    private void SetDisplay(SceneModel model, bool isVisible, ReadOnlySpan<bool> ik, OutsideParent[] parents)
    {
        model.Visible = isVisible;
        for (var i = 0; i < Math.Min(_ikBones.Length, ik.Length); i++)
        {
            if (_ikBones[i] >= 0)
            {
                model.IkOn[_ikBones[i]] = ik[i];
            }
        }

        for (var i = 0; i < Math.Min(_parentable.Length, parents.Length); i++)
        {
            if (_parentable[i] == _data.Bones.Length)
            {
                model.RootParent = parents[i];
            }
            else if (_parentable[i] >= 0)
            {
                model.OutsideParents[_parentable[i]] = parents[i];
            }
        }
    }

    /// <summary>The time that bones and morphs are calculated for.</summary>
    /// <param name="since">The frame of the key that says whether the model is seen.</param>
    private static float FrameOfBones(float frame, bool isVisible, int since) =>
        MmdAssumptions.FrameOfBones(isVisible ? frame : MmdAssumptions.FrameWhileHidden(frame, since));

    private static float FrameOfBones(float frame, PmmDisplayKey display) => FrameOfBones(frame, display.IsVisible, display.Frame);

    /// <summary>How much of the time between two keys counts, from 0 to 1.</summary>
    private static float Rate(in BoneKey from, in BoneKey to, float frame, float t, int[] switches)
    {
        var jump = MmdAssumptions.JumpBetween(from.Frame, to.Frame, switches);
        return jump >= 0 ? (frame < jump ? 0 : 1) : MmdAssumptions.IsMotionCut(from.Frame, to.Frame) ? 0 : t;
    }

    private static (Vector3 Move, Quaternion Turn) Between(Vector3 move, Quaternion turn, in BoneKey to, float t) => t == 0 ? (move, turn) : (
        new Vector3(Mix(move.X, to.Move.X, to.X, t), Mix(move.Y, to.Move.Y, to.Y, t), Mix(move.Z, to.Move.Z, to.Z, t)),
        // Also between equal keys, whose last bits MMD changes on the way.
        Interpolation.Turn(turn, to.Turn, Interpolation.Along(to.Rotation, t, MmdAssumptions.BoneCurveUnit)));

    private static float Weight(PmmMorphKey from, PmmMorphKey to, float t) => Interpolation.Mix(from.Weight, to.Weight, MmdAssumptions.IsMotionCut(from.Frame, to.Frame) ? 0 : t);

    /// <summary>The curve is only looked at when it matters, as most bones move along few axes.</summary>
    private static float Mix(float a, float b, KeyCurve curve, float t) => a == b ? a : Interpolation.Mix(a, b, Interpolation.Along(curve, t, MmdAssumptions.BoneCurveUnit));

    private static BoneKey Convert(PmmBoneKey key) => new(
        key.Frame, key.Move, Unit(key.Turn), KeyCurves.Of(key, BoneCurve.X), KeyCurves.Of(key, BoneCurve.Y), KeyCurves.Of(key, BoneCurve.Z),
        KeyCurves.Of(key, BoneCurve.Rotation), key.IsPhysicsOff);

    /// <summary>Four zeros, which a damaged file can hold, are no turn. MMD does not make up for the rounding in a file, nor does this.</summary>
    private static Quaternion Unit(Quaternion turn)
    {
        var length = turn.Length();
        return MmdMath.IsTurn(turn) ? turn : length > 1e-6f && float.IsFinite(length) ? Quaternion.Normalize(turn) : Quaternion.Identity;
    }
}
