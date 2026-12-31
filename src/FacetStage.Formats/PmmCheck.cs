using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>
/// Finds what leads nowhere, or to two things, in a project. For the program to check what it made itself. A file can have such a thing from
/// the start: it is read, and <see cref="PmmWriter"/> writes it as it stands, so that nobody is locked out of his own project.
/// </summary>
public static class PmmCheck
{
    /// <param name="document">One in which every array is set and has its size: <see cref="PmmWriter"/> refuses others.</param>
    /// <returns>A text for each, with the place where it stands.</returns>
    public static ImmutableArray<string> Problems(PmmDocument document) => [.. Find(document, null).Select(p => p.Text)];

    /// <summary>
    /// The problems of a project that an edit made and that were not there before. One that moves to another frame, or is copied with its key, is
    /// not new, nor is a reference that led nowhere already, when a model with that number but without that bone has come. Only what changed is looked at, so that an edit of a large project costs next to nothing.
    /// </summary>
    public static ImmutableArray<string> Added(PmmDocument before, PmmDocument after)
    {
        var found = Find(after, before);
        if (found.Count == 0)
        {
            return [];
        }

        var old = Find(before, null).Select(p => p.Cause).ToHashSet();
        return [.. found.Where(p => !old.Contains(p.Cause)).Select(p => p.Text)];
    }

    /// <summary>Of a reference it counts where it leads to, not why that is not there.</summary>
    private const string Pointing = "行き先";

    /// <summary>What is wrong, apart from the key at which it stands.</summary>
    private readonly record struct Cause(string What, int First, int Second = 0, int Third = 0);

    /// <param name="before">When given, what is the same in it is left out: its problems are not new.</param>
    private static List<(string Text, Cause Cause)> Find(PmmDocument document, PmmDocument? before)
    {
        var found = new List<(string Text, Cause Cause)>();
        var numbers = new Dictionary<int, PmmModel>();
        if (before is not null && !HasTheSameTargets(before, document))
        {
            before = null;
        }

        InList(("作品", "the project"), document.View.SelectedModel, document.Models.Length, ("選択中のモデル", "selected model"), ("モデル", "models"));
        InList(("作品", "the project"), document.AccessoryPanel.Selected, document.Accessories.Length, ("選択中のアクセサリ", "selected accessory"), ("アクセサリ", "accessories"));
        foreach (var (place, model) in document.Models.Index())
        {
            if (!numbers.TryAdd(model.Number, model))
            {
                var same = document.Models.Take(place).Count(m => m.Number == model.Number);
                found.Add((Notice.Of($"作品: モデル「{numbers[model.Number].ShownName}」と「{model.ShownName}」の番号が、どちらも {model.Number} です。",
                    $"In the project: the models \"{numbers[model.Number].ShownNameEnglish}\" and \"{model.ShownNameEnglish}\" both have the number {model.Number}."), new("同じ番号", model.Number, same)));
            }
        }

        foreach (var (range, model) in (document.Settings.Ranges ?? []).Zip(document.Models))
        {
            if (range.Model != model.Number)
            {
                found.Add((Notice.Of($"作品: モデルごとの範囲で、モデル「{model.ShownName}」（番号 {model.Number}）の所に番号 {range.Model} があります。",
                    $"In the project: the frame ranges of the models have the number {range.Model} at the place of the model \"{model.ShownNameEnglish}\" (number {model.Number})."), new("範囲", model.Number, range.Model)));
            }
        }

        foreach (var (place, model) in document.Models.Index())
        {
            var old = before?.Models[place];
            if (!ReferenceEquals(model, old))
            {
                CheckModel(model, old);
            }
        }

        Track(("カメラ", "the camera"), document.Camera, before?.Camera, (where, key) => Reference(where, key.Follow, ("追従", "what it follows")));
        Reference(("カメラの今の値", "the camera, present values"), document.CameraNow.Follow, ("追従", "what it follows"));
        Track(("照明", "the light"), document.Light, before?.Light);
        Track(("重力", "the gravity"), document.Gravity, before?.Gravity);
        Track(("セルフシャドウ", "the self shadow"), document.SelfShadow, before?.SelfShadow);
        foreach (var (place, accessory) in document.Accessories.Index())
        {
            Both name = ($"アクセサリ「{accessory.Name}」", $"the accessory {Notice.Named(accessory.Name.Text)}");
            Track(name, accessory.Keys, place < before?.Accessories.Length ? before.Accessories[place].Keys : null, (where, key) => Reference(where, key.Parent, ("親", "its parent")));
            Reference(Now(name), accessory.Now.Parent, ("親", "its parent"));
        }

        return found;

        static Both Now(Both of) => ($"{of.Japanese}の今の値", $"{of.English}, present values");

        void CheckModel(PmmModel model, PmmModel? old)
        {
            Both name = ($"モデル「{model.ShownName}」", $"the model \"{model.ShownNameEnglish}\"");
            if (model.Panel.SelectedBone != PmmModelPanel.NoBone)
            {
                InList(name, model.Panel.SelectedBone, model.BoneNames.Length, ("選択ボーン", "selected bone"), ("ボーン", "bones"), model.Number);
            }

            foreach (var bone in model.IkBones)
            {
                BoneOf(name, model, bone, 0, ("IKのボーン", "a bone with IK"));
            }

            foreach (var bone in model.ParentableBones)
            {
                BoneOf(name, model, bone, -1, ("外部親を持てるボーン", "a bone that can have an outside parent"));
            }

            foreach (var (bone, keys) in ShownNames.Bones(model).Zip(model.Bones))
            {
                Track(($"{name.Japanese}のボーン「{bone}」", $"{name.English}, bone {Notice.Named(bone)}"), keys, null);
            }

            foreach (var (morph, keys) in ShownNames.Morphs(model).Zip(model.Morphs))
            {
                Track(($"{name.Japanese}のモーフ「{morph}」", $"{name.English}, facial expression {Notice.Named(morph)}"), keys, null);
            }

            Track(($"{name.Japanese}の表示とIK", $"{name.English}, display and IK"), model.Display, old?.Display, (where, key) =>
            {
                foreach (var parent in key.Parents)
                {
                    Reference(where, parent, ("外部親", "the outside parent"));
                }
            });
            foreach (var parent in model.Now.Parents)
            {
                Reference(Now(name), parent.Parent, ("外部親", "the outside parent"));
            }
        }

        void Track<T>(Both where, ImmutableArray<T> keys, ImmutableArray<T>? old, Action<Both, T>? check = null) where T : PmmKey
        {
            if (keys == old)
            {
                return;
            }

            if (keys is [{ Frame: < 0 and var frame }, ..])
            {
                found.Add((Notice.Of($"{where.Japanese}: 最初のキーのフレーム番号（{frame}）が0より前です。", $"In {where.English}: the frame of the first key ({frame}) is before 0."), new("最初のキー", frame)));
            }

            if (check is not null)
            {
                foreach (var key in keys)
                {
                    check(($"{where.Japanese}のフレーム {key.Frame}", $"{where.English}, frame {key.Frame}"), key);
                }
            }
        }

        void Reference(Both where, PmmBoneRef bone, Both what)
        {
            if (!bone.IsBone)
            {
                return;
            }

            if (numbers.TryGetValue(bone.Model, out var model))
            {
                BoneOf(where, model, bone.Bone, -1, ($"{what.Japanese}のボーン", $"the bone of {what.English}"), isReference: true);
            }
            else
            {
                found.Add((Notice.Of($"{where.Japanese}: {what.Japanese}のモデルが {bone.Model} 番になっています。その番号のモデルは作品にありません。",
                    $"In {where.English}: the model of {what.English} has the number {bone.Model}. The project has no model with that number."), new(Pointing, bone.Model, bone.Bone)));
            }
        }

        // -1 is the whole model, where that can be meant.
        void BoneOf(Both where, PmmModel model, int bone, int least, Both what, bool isReference = false)
        {
            if (bone < least || bone >= model.BoneNames.Length)
            {
                found.Add((Notice.Of($"{where.Japanese}: {what.Japanese}が {bone} 番になっています。モデル「{model.ShownName}」のボーンは {model.BoneNames.Length} 個です（番号は0から）。",
                    $"In {where.English}: {what.English} has the number {bone}. The model \"{model.ShownNameEnglish}\" has {model.BoneNames.Length} bones (numbers begin with 0)."), new(isReference ? Pointing : what.Japanese, model.Number, bone)));
            }
        }

        // 0 also when there is nothing to choose.
        void InList(Both where, int place, int count, Both what, Both items, int owner = 0)
        {
            if (place != 0 && (place < 0 || place >= count))
            {
                found.Add((Notice.Of($"{where.Japanese}: {what.Japanese}が {place} 番になっています。{items.Japanese}は {count} 個です（番号は0から）。",
                    $"In {where.English}: the {what.English} has the number {place}. The number of {items.English} is {count} (numbers begin with 0)."), new(what.Japanese, owner, place)));
            }
        }
    }

    /// <summary>Whether a number that leads somewhere in one of them leads to the same in the other.</summary>
    private static bool HasTheSameTargets(PmmDocument a, PmmDocument b) => a.Models == b.Models
        || (a.Models.Length == b.Models.Length
            && a.Models.Zip(b.Models).All(m => ReferenceEquals(m.First, m.Second) || (m.First.Number == m.Second.Number && m.First.BoneNames.Length == m.Second.BoneNames.Length)));
}
