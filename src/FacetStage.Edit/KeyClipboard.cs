using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

public enum PasteKind
{
    /// <summary>ペースト: each key goes to the track that it came from, or to the one with the same name in another model.</summary>
    Same,

    /// <summary>反転ペースト: bones alone, left and right exchanged.</summary>
    Mirrored,

    /// <summary>別フレームへペースト: the keys of all bones go to the one bone that is selected.</summary>
    OtherTrack,
}

/// <summary>
/// The keys that コピー took, as they were then, whatever becomes of the project. It stays in this program. How MMD pastes was recorded: paste, paste_model, paste_mirror, paste_other_frame and
/// scene_paste. Keys keep their curves, 物理オフ and all else; the first of them comes to the frame of now, and they replace what is there.
/// </summary>
public sealed class KeyClipboard
{
    /// <summary>What the keys mean by the numbers of models and bones.</summary>
    private readonly PmmDocument _source;

    private readonly ImmutableArray<(TrackRef Track, ImmutableArray<PmmKey> Keys)> _tracks;

    private KeyClipboard(PmmDocument source, ImmutableArray<(TrackRef, ImmutableArray<PmmKey>)> tracks) => (_source, _tracks) = (source, tracks);

    /// <summary>No key was selected.</summary>
    public bool IsEmpty => _tracks.IsEmpty;

    /// <summary>How many keys there are.</summary>
    public int Count => _tracks.Sum(t => t.Keys.Length);

    /// <summary>Takes the selected keys that the timeline shows.</summary>
    public static KeyClipboard Copy(PmmDocument document)
    {
        var taking = new Taking();
        Tracks.Edit(document, EditRules.TracksShown(document), taking, out _);
        return new(document, [.. taking.Found]);
    }

    /// <inheritdoc cref="Paste(PmmDocument, int, PasteKind, out ImmutableArray{string}, out ImmutableArray{string})"/>
    public PmmDocument Paste(PmmDocument document, int frame, PasteKind kind) => Paste(document, frame, kind, out _, out _);

    /// <inheritdoc cref="Paste(PmmDocument, int, PasteKind, out ImmutableArray{string}, out ImmutableArray{string})"/>
    public PmmDocument Paste(PmmDocument document, int frame, PasteKind kind, out ImmutableArray<string> missing) => Paste(document, frame, kind, out missing, out _);

    /// <summary>Sets the keys into the model that is worked on, or in camera mode into the camera and so on. Just they are selected then, and what was changed without a key is lost.</summary>
    /// <param name="frame">Where the first of all copied keys goes. ASSUMED: also when just that one is not pasted.</param>
    /// <param name="missing">The names of those for which there is no place here, or for which nobody can say which it is: see <see cref="ItemNames"/>.</param>
    /// <param name="loose">The names of the rows with a pasted key that followed a bone which is not here. It follows nothing now, though its numbers were counted from that bone.</param>
    /// <exception cref="EditException">Nothing can be pasted here, or a key would come behind the last frame. Nothing was changed.</exception>
    public PmmDocument Paste(PmmDocument document, int frame, PasteKind kind, out ImmutableArray<string> missing, out ImmutableArray<string> loose)
    {
        KeyEdits.CheckFrame(frame, Speech.Say("キーを貼り付けられません", "paste keys at"));
        if (IsEmpty)
        {
            throw new EditException(Speech.Say("コピーしたキーがありません。先に、キーを選んでコピーしてください。", "No keys were copied. Please select keys and copy them first."));
        }

        if (document.View is { IsEditingCamera: false, SelectedModel: var model } && (uint)model >= (uint)document.Models.Length)
        {
            throw new EditException(Speech.Say("ここには、貼り付ける先のモデルがありません。何も貼り付けませんでした。", "There is no model here to paste into. Nothing was pasted."));
        }

        if (_source.View.IsEditingCamera != document.View.IsEditingCamera)
        {
            throw new EditException(_source.View.IsEditingCamera
                ? Speech.Say("カメラ編でコピーしたキーは、モデルには貼り付けられません。カメラ編にしてから貼り付けてください。", "Keys copied in the camera mode cannot be pasted into a model. Please go to the camera mode first.")
                : Speech.Say("モデルからコピーしたキーは、カメラ編では貼り付けられません。モデル編にしてから貼り付けてください。", "Keys copied from a model cannot be pasted in the camera mode. Please go to the model mode first."));
        }

        var by = frame - _tracks.Min(t => t.Keys[0].Frame);
        var places = PlacesFor(document, kind, out missing);
        if (places.Count == 0)
        {
            throw new EditException(kind == PasteKind.Same
                ? Speech.Say($"ここには、コピーしたキーと同じ名前の物がないか、名前からは1つに決められません（{string.Join("、", missing.Take(5))}{(missing.Length > 5 ? "など" : "")}）。何も貼り付けませんでした。", $"Nothing here has the same names as the copied keys, or the names can mean several ({string.Join(", ", missing.Take(5).Select(name => $"\"{name}\""))}{(missing.Length > 5 ? " and others" : "")}). Nothing was pasted.")
                : Speech.Say("コピーしたキーの中に、ここへ貼り付けられるボーンのキーがありません。何も貼り付けませんでした。", "None of the copied keys belongs to a bone that can be pasted here. Nothing was pasted."));
        }

        if (places.SelectMany(p => p.From).Max(t => t.Keys[^1].Frame) is var last && (long)last + by > KeyEdits.LastFrame)
        {
            throw new EditException(Speech.Say($"コピーしたキー（フレーム {last:N0}）が、フレーム {KeyEdits.LastFrame:N0} より後になります。何も貼り付けませんでした。", $"The copied key of frame {last:N0} would come after frame {KeyEdits.LastFrame:N0}. Nothing was pasted."));
        }

        var fitting = new Fitting(_source, document, kind);
        var pasted = places.ToDictionary(p => p.To, p => p.From.SelectMany(t => t.Keys.Select(key => fitting.Fitted(key, t.Track) with { Frame = key.Frame + by, IsSelected = true })).ToArray());
        loose = [.. fitting.Loose.Select(track => track.Kind switch
        {
            TrackKind.Camera => TimelineTexts.Camera,
            TrackKind.Display => TimelineTexts.Display,
            _ => TimelineRows.Shown(_source.Accessories[track.Owner].Name.Text),
        })];
        return EditRules.WithReachOfStage(document, KeyEdits.EditShown(document, new KeyPasting(pasted)), pasted.Values.Max(keys => keys.Max(k => k.Frame)));
    }

    /// <summary>Which copied tracks go where.</summary>
    private List<(TrackRef To, List<(TrackRef Track, ImmutableArray<PmmKey> Keys)> From)> PlacesFor(PmmDocument document, PasteKind kind, out ImmutableArray<string> missing)
    {
        missing = [];
        var bones = _tracks.Where(t => t.Track.Kind == TrackKind.Bone).ToList();
        if (kind != PasteKind.Same && (document.View.IsEditingCamera || bones.Count == 0))
        {
            return [];
        }

        if (kind == PasteKind.OtherTrack)
        {
            var place = document.View.SelectedModel;
            var selected = document.Models[place].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => b.Index).Take(2).ToArray();

            // ASSUMED: with several of them MMD was not seen. To choose one for the user would overwrite keys that he does not think of. And where keys of several bones meet on a frame, the
            // bone that comes last wins.
            return selected is [var bone] ? [(new TrackRef(TrackKind.Bone, place, bone), bones)]
                : throw new EditException(Speech.Say("貼り付ける先のボーンを、1つだけ選んでください。何も貼り付けませんでした。", "Please select just one bone to paste into. Nothing was pasted."));
        }

        var places = new List<(TrackRef, List<(TrackRef, ImmutableArray<PmmKey>)>)>();
        var names = new List<string>();
        var find = Finder(document, kind == PasteKind.Mirrored);
        foreach (var track in kind == PasteKind.Mirrored ? bones : [.. _tracks])
        {
            var (to, name) = find(track.Track);
            if (to is { } its)
            {
                places.Add((its, [track]));
            }
            else
            {
                names.Add(TimelineRows.Shown(name));
            }
        }

        missing = [.. names];
        return places;
    }

    /// <summary>Finds the track for a copied one, and the name that it has to have. Never the same one for two.</summary>
    private Func<TrackRef, (TrackRef? To, string Name)> Finder(PmmDocument document, bool isMirrored)
    {
        if (document.View.IsEditingCamera)
        {
            var (old, own) = (ItemNames.OfAccessories(_source), ItemNames.OfAccessories(document));
            var isSame = _source.Accessories.Select(a => a.File).SequenceEqual(document.Accessories.Select(a => a.File));
            var isOfSame = document.IsOfSameProject(_source);

            // In the same project the number says which one it is, whatever has come, gone or been renamed since. Only for one that has gone the name counts, and never for the place of another one.
            int?[] places = [.. _source.Accessories.Select((_, i) => isOfSame ? SceneEdits.PlaceIn(document, _source, i) : null)];
            int? ByName(int accessory) => own.Find(old, accessory, false, isSame) is { } at && !places.Contains(at) ? at : null;

            // Of the others there is one each.
            return track => track.Kind != TrackKind.Accessory ? (track, "") : ((places[track.Owner] ?? ByName(track.Owner)) is { } at ? track with { Owner = at } : null, old[track.Owner]);
        }

        var place = document.View.SelectedModel;
        var (from, model) = (_source.Models[_source.View.SelectedModel], document.Models[place]);
        var isOneFile = ItemNames.AreOfOneFile(from, model);
        var (bones, ourBones, morphs, ourMorphs) = (ItemNames.OfBones(from), ItemNames.OfBones(model), ItemNames.OfMorphs(from), ItemNames.OfMorphs(model));
        return track =>
        {
            if (track.Kind == TrackKind.Display)
            {
                return (track with { Owner = place }, "");
            }

            var (names, ours) = track.Kind == TrackKind.Bone ? (bones, ourBones) : (morphs, ourMorphs);
            var name = names[track.Item];
            return (ours.Find(names, track.Item, isMirrored, isOneFile) is { } item ? track with { Owner = place, Item = item } : null, isMirrored ? PoseCopy.OtherSide(name) : name);
        };
    }

    /// <summary>Changes nothing.</summary>
    private sealed class Taking : ITrackEdit
    {
        public List<(TrackRef, ImmutableArray<PmmKey>)> Found { get; } = [];

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            if (KeyEdits.HasSelected(keys))
            {
                Found.Add((track, [.. keys.Where(k => k.IsSelected)]));
            }

            return keys;
        }
    }
}
