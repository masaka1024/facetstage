using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>
/// Writes MMD's project files, always "Polygon Movie maker 0002"; PMMの形式.md describes the layout. A project of that version that was
/// read and is written again has the same bytes, also where they lead nowhere (<see cref="PmmCheck"/>), except for these:
/// <list type="bullet">
/// <item>Behind the end of a text in a field of fixed size there are zeros, where MMD leaves old memory.</item>
/// <item>The key before the first key of a track is 0. MMD can leave a number there; it leads nowhere.</item>
/// <item>A chosen accessory, or a model that is worked on, whose number nothing has: then it can be that of another one.</item>
/// <item>The number of display frames where it stands twice and differs, and the mark of the expressions of a model that has none: see <see cref="PmmModelPanel.FrameRows"/> and <see cref="ModelInProject.FrameMarks"/>.</item>
/// <item>What <see cref="PmmReader"/> warns about: keys that no track leads to, numbers that are none, flags other than 0 and 1.</item>
/// </list>
/// </summary>
public static class PmmWriter
{
    /// <exception cref="WriteException">Something does not fit into the format. Then nothing was written to the stream.</exception>
    public static void Write(Stream stream, PmmDocument document) => Write(stream, document, 0);

    /// <param name="padding">What stands behind the end of a text of fixed size, for finding those places.</param>
    internal static void Write(Stream stream, PmmDocument document, byte padding)
    {
        var memory = new MemoryStream();
        using (var w = new BinaryWriter(memory, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            new Output(w, document, padding).Write();
        }

        memory.WriteTo(stream);
    }

    private sealed class Output(BinaryWriter w, PmmDocument document, byte padding)
    {
        private const int PathSize = 256, AccessoryNameSize = 100;

        /// <summary>For messages: whose values are written now.</summary>
        private Func<Both> _where = () => ("作品", "the project");

        public void Write()
        {
            CheckUnknown();
            _where = () => ("画面", "the view");
            Fixed("Polygon Movie maker 0002", 30);
            var view = document.View;
            Ints(view.Width, view.Height, view.TimelineWidth);
            F32(view.ViewAngle);
            Flag(view.IsEditingCamera);
            Sized(view.OpenPanels, 6, ("開いているパネル", "open panels"));
            Flags(view.OpenPanels);
            U8(view.IsEditingCamera ? view.SelectedModel : PmmReader.NumberAt([.. Set(document.Models, ("モデル", "models")).Select(m => m.Number)], view.SelectedModel), ("選択中のモデル", "selected model"));
            Count(Set(document.Models, ("モデル", "models")).Length, ("モデル", "models"));
            foreach (var model in document.Models)
            {
                WriteModel(model);
            }

            WriteCamera();
            WriteLight();
            WriteAccessories();
            WriteSettings();
            WriteGravity();
            WriteSelfShadow();
            WriteEnd();
        }

        private void WriteModel(PmmModel model)
        {
            Both name = ($"モデル「{model.ShownName}」", $"the model \"{model.ShownNameEnglish}\"");
            _where = () => name;
            U8(model.Number, ("番号", "number"));
            var names = ProjectNames.ToWrite(model);
            Text(names.Name);
            Text(model.NameEnglish);
            Fixed(model.File, PathSize);
            U8(Set(model.Panel.OpenFrames, ("表示枠の開閉", "open display frames")).Length, ("表示枠の数", "number of display frames"));
            Texts(Set(names.Bones, ("ボーンの名前", "names of the bones")));
            Texts(Set(names.Morphs, ("モーフの名前", "names of the facial expressions")));
            Counted(Set(model.IkBones, ("IKのボーン", "bones with IK")));
            Counted(Set(model.ParentableBones, ("外部親を持てるボーン", "bones that can have an outside parent")));
            U8(model.DrawOrder, ("描画順", "drawing order"));
            Flag(model.IsVisible);
            w.Write(model.Panel.SelectedBone);
            Ints(Sized(model.Panel.SelectedMorphs, 4, ("選択モーフ", "selected facial expressions")).AsSpan());
            U8(model.Panel.OpenFrames.Length, ("表示枠の数", "number of display frames"));
            Flags(model.Panel.OpenFrames);
            Ints(model.Panel.Scroll, model.LastFrame);

            Sized(model.Bones, model.BoneNames.Length, ("ボーンのキーの列", "keys of the bones"));
            Sized(model.Morphs, model.MorphNames.Length, ("モーフのキーの列", "keys of the facial expressions"));
            Keys(model.Bones, i => ($"{name.Japanese}のボーン「{ShownNames.Bones(model)[i]}」", $"{name.English}, bone {Notice.Named(ShownNames.Bones(model)[i])}"), key =>
            {
                Curves(key.Interpolation, 16);
                Vector(key.Move);
                Turn(key.Turn);
                Flag(key.IsSelected);
                Flag(key.IsPhysicsOff);
            });
            Keys(model.Morphs, i => ($"{name.Japanese}のモーフ「{ShownNames.Morphs(model)[i]}」", $"{name.English}, facial expression {Notice.Named(ShownNames.Morphs(model)[i])}"), key =>
            {
                F32(key.Weight);
                Flag(key.IsSelected);
            });
            Keys([model.Display], _ => ($"{name.Japanese}の表示とIK", $"{name.English}, display and IK"), key =>
            {
                Flag(key.IsVisible);
                Flags(Sized(key.Ik, model.IkBones.Length, ("IKの旗", "switches of the IK")));
                Sized(key.Parents, model.ParentableBones.Length, ("外部親", "outside parents"));
                foreach (var parent in key.Parents)
                {
                    Bone(parent);
                }

                Flag(key.IsSelected);
            });

            _where = () => ($"{name.Japanese}の今の値", $"{name.English}, present values");
            var now = model.Now;
            Sized(now.Bones, model.BoneNames.Length, ("ボーンの値", "values of the bones"));
            Sized(now.Morphs, model.MorphNames.Length, ("モーフの値", "values of the facial expressions"));
            Sized(now.Ik, model.IkBones.Length, ("IKの旗", "switches of the IK"));
            Sized(now.Parents, model.ParentableBones.Length, ("外部親", "outside parents"));
            foreach (var bone in now.Bones)
            {
                Vector(bone.Move);
                Turn(bone.Turn);
                Flag(bone.IsPhysicsOff);
                Flag(bone.IsEdited);
                Flag(bone.IsSelected);
            }

            foreach (var weight in now.Morphs)
            {
                F32(weight);
            }

            Flags(now.Ik);
            foreach (var parent in now.Parents)
            {
                Ints(parent.From, parent.To);
                Bone(parent.Parent);
            }

            Flag(model.IsAdditive);
            F32(model.EdgeSize);
            Flag(model.HasSelfShadow);
            U8(model.CalculationOrder, ("計算順", "calculation order"));
        }

        private void WriteCamera()
        {
            Keys([document.Camera], _ => ("カメラ", "the camera"), key =>
            {
                F32(key.Distance);
                Vector(key.Position);
                Vector(key.Angle);
                Bone(key.Follow);
                Curves(key.Interpolation, 24);
                Flag(key.IsPerspectiveOff);
                w.Write(key.ViewAngle);
                Flag(key.IsSelected);
            });
            var now = document.CameraNow;
            Vector(now.Position);
            Vector(now.Eye);
            Vector(now.Angle);
            Flag(now.IsPerspectiveOff);
        }

        private void WriteLight()
        {
            Keys([document.Light], _ => ("照明", "the light"), key =>
            {
                Vector(key.Color);
                Vector(key.Direction);
                Flag(key.IsSelected);
            });
            Vector(document.LightNow.Color);
            Vector(document.LightNow.Direction);
        }

        private void WriteAccessories()
        {
            _where = () => ("アクセサリ", "the accessories");
            U8(PmmReader.NumberAt([.. Set(document.Accessories, ("アクセサリ", "accessories")).Select(a => a.Number)], document.AccessoryPanel.Selected), ("選択中のアクセサリ", "selected accessory"));
            w.Write(document.AccessoryPanel.Scroll);
            Count(Set(document.Accessories, ("アクセサリ", "accessories")).Length, ("アクセサリ", "accessories"));
            foreach (var accessory in document.Accessories.OrderBy(a => a.DrawOrder))
            {
                Fixed(accessory.Name, AccessoryNameSize);
            }

            foreach (var accessory in document.Accessories)
            {
                Both name = ($"アクセサリ「{accessory.Name}」", $"the accessory {Notice.Named(accessory.Name.Text)}");
                _where = () => name;
                U8(accessory.Number, ("番号", "number"));
                Fixed(accessory.Name, AccessoryNameSize);
                Fixed(accessory.File, PathSize);
                U8(accessory.DrawOrder, ("描画順", "drawing order"));
                Keys([accessory.Keys], _ => name, key =>
                {
                    Shown(key);
                    Vector(key.Position);
                    Vector(key.Turn);
                    F32(key.Size);
                    Flag(key.HasShadow);
                    Flag(key.IsSelected);
                });

                // Other than in the keys: turn, size, place.
                var now = accessory.Now;
                Shown(now);
                Vector(now.Turn);
                F32(now.Size);
                Vector(now.Position);
                Flag(now.HasShadow);
                Flag(accessory.IsAdditive);
            }
        }

        private void Shown(PmmAccessoryKey key)
        {
            const int most = 127;
            if (key.Transparency is < 0 or > most)
            {
                throw Problem($"透明度（{key.Transparency}）が、MMDの作品に書ける範囲（0から{most}）を超えています。", $"The transparency ({key.Transparency}) is outside of what a project of MMD can have (0 to {most}).");
            }

            w.Write((byte)((key.Transparency << 1) | (key.IsVisible ? 1 : 0)));
            Bone(key.Parent);
        }

        private void WriteSettings()
        {
            _where = () => ("設定", "the settings");
            var settings = document.Settings;
            w.Write(settings.CurrentFrame);
            Ints(Sized(settings.TimelineState, 3, ("タイムラインの状態", "state of the timeline")).AsSpan());
            U8(settings.LookMode, ("視点の追従", "mode of the view"));
            Flag(settings.Repeats);
            Flag(settings.StaysWhereStopped);
            Flag(settings.StartsAtShownFrame);
            Ints(settings.PlayFrom, settings.PlayTo);
            Flag(settings.PlaysSound);
            Fixed(settings.SoundFile, PathSize);
            Background(settings.Film);
            w.Write(settings.Film.IsShown ? 1 : 0);
            Background(settings.Picture);
            Flag(settings.Picture.IsShown);
            Flag(settings.ShowsInformation);
            Flag(settings.ShowsAxes);
            Flag(settings.ShowsGroundShadow);
            F32(settings.FrameRate);
            Ints(settings.ScreenCapture, settings.FirstAccessoryAfterModels);
            F32(settings.GroundShadowStrength);
            Flag(settings.IsGroundShadowTransparent);
            U8(settings.PhysicsMode, ("物理演算の種類", "physics mode"));
        }

        private void Background(PmmBackground background)
        {
            Ints(background.X, background.Y);
            F32(background.Size);
            Fixed(background.File, PathSize);
        }

        private void WriteGravity()
        {
            _where = () => ("重力", "the gravity");
            var now = document.GravityNow;
            F32(now.Strength);
            w.Write(now.Noise);
            Vector(now.Direction);
            Flag(now.UsesNoise);
            Keys([document.Gravity], _ => ("重力", "the gravity"), key =>
            {
                Flag(key.UsesNoise);
                w.Write(key.Noise);
                F32(key.Strength);
                Vector(key.Direction);
                Flag(key.IsSelected);
            });
        }

        private void WriteSelfShadow()
        {
            _where = () => ("セルフシャドウ", "the self shadow");
            Flag(document.Settings.ShowsSelfShadow);
            F32(document.Settings.SelfShadowDistance);
            Keys([document.SelfShadow], _ => ("セルフシャドウ", "the self shadow"), key =>
            {
                U8(key.Mode, ("モード", "mode"));
                F32(key.Distance);
                Flag(key.IsSelected);
            });
        }

        private void WriteEnd()
        {
            _where = () => ("設定", "the settings");
            var settings = document.Settings;
            Ints(settings.EdgeColor.Red, settings.EdgeColor.Green, settings.EdgeColor.Blue);
            Flag(settings.HasBlackBackground);
            Bone(document.CameraNow.Follow);

            w.Write(PmmUnknown.InNewFile(document, PmmUnknown.Matrix).AsSpan());
            w.Write(PmmUnknown.InNewFile(document, PmmUnknown.Flags).AsSpan());
            Flag(settings.HasPhysicsFloor);
            w.Write(settings.FramePosition);
            Flag(settings.Ranges is not null);
            if (settings.Ranges is { } ranges)
            {
                foreach (var (model, range) in Sized(ranges, document.Models.Length, ("モデルごとの範囲", "frame ranges of the models")))
                {
                    U8(model, ("モデルの番号", "number of the model"));
                    w.Write(range);
                }
            }

            w.Write(PmmUnknown.InNewFile(document, PmmUnknown.End).AsSpan());
        }

        /// <summary>
        /// The first key of each track without its number, then all others. The numbers go on from the count of tracks without a gap
        /// and keep the order of <see cref="PmmKey.Place"/>, so a file that is read and written keeps those it has.
        /// </summary>
        private void Keys<T>(ImmutableArray<ImmutableArray<T>> tracks, Func<int, Both> name, Action<T> write) where T : PmmKey
        {
            var numbers = new int[tracks.Length][];
            var others = new List<(int Track, int Index)>();
            for (var i = 0; i < tracks.Length; i++)
            {
                var (track, keys) = (i, tracks[i]);
                _where = () => name(track);
                if (Set(keys, ("キー", "keys")).IsEmpty)
                {
                    throw Problem("キーがありません。最初のキーは必ず要ります。", "There is no key. The first one is always needed.");
                }

                numbers[i] = new int[keys.Length];
                numbers[i][0] = i;
                for (var k = 1; k < keys.Length; k++)
                {
                    if (keys[k].Frame <= keys[k - 1].Frame)
                    {
                        throw Problem($"フレーム {keys[k - 1].Frame} のキーの次が、フレーム {keys[k].Frame} のキーです。キーはフレームの順に1つずつでないと書けません。",
                            $"The key at frame {keys[k - 1].Frame} is followed by one at frame {keys[k].Frame}. Keys have to be in the order of their frames, with 1 at each.");
                    }

                    others.Add((i, k));
                }
            }

            others = [.. others.OrderBy(o => tracks[o.Track][o.Index].Place is > 0 and var place ? place : int.MaxValue)];
            foreach (var (i, other) in others.Index())
            {
                numbers[other.Track][other.Index] = tracks.Length + i;
            }

            for (var i = 0; i < tracks.Length; i++)
            {
                Key(i, 0);
            }

            w.Write(others.Count);
            foreach (var (track, index) in others)
            {
                w.Write(numbers[track][index]);
                Key(track, index);
            }

            void Key(int track, int index)
            {
                _where = () => name(track) is var its ? ($"{its.Japanese}のフレーム {tracks[track][index].Frame}", $"{its.English}, frame {tracks[track][index].Frame}") : default;
                var own = numbers[track];
                Ints(tracks[track][index].Frame, index == 0 ? 0 : own[index - 1], index + 1 < own.Length ? own[index + 1] : 0);
                write(tracks[track][index]);
            }
        }

        /// <summary>Bytes that nobody understands must have their place and size.</summary>
        private void CheckUnknown()
        {
            foreach (var unknown in Set(document.Unknown, ("意味の分からないデータ", "unknown data")))
            {
                var size = Set(unknown.Bytes, (unknown.Where, $"\"{unknown.Where}\"")).Length;
                if (document.Version != 1 && (!PmmUnknown.Places.Contains(unknown.Where)
                    || size != unknown.Where switch { PmmUnknown.Matrix => PmmUnknown.MatrixSize, PmmUnknown.Flags => PmmUnknown.FlagsSize, _ => size }))
                {
                    throw Problem($"意味の分からないデータ「{unknown.Where}」（{size}バイト）を書く場所がありません。", $"There is no place for the unknown data \"{unknown.Where}\" ({size} bytes).");
                }
            }
        }

        private WriteException Problem(string japanese, string english) => Refusal(japanese + "保存できません。", english + " It cannot be saved.");

        private WriteException Refusal(string japanese, string english) => new(Notice.Of($"{_where().Japanese}: {japanese}", $"In {_where().English}: {english}"));

        private ImmutableArray<T> Set<T>(ImmutableArray<T> items, Both what) => items.IsDefault ? throw WriteException.Missing(($"{_where().Japanese}: {what.Japanese}", $"{_where().English}: {what.English}")) : items;

        private ImmutableArray<T> Sized<T>(ImmutableArray<T> items, int count, Both what) => Set(items, what).Length == count
            ? items : throw Problem($"{what.Japanese}が {items.Length} 個あります。{count} 個でなければいけません。", $"{what.English}: there are {items.Length}, but there have to be {count}.");

        private void Count(int count, Both what)
        {
            if (count > byte.MaxValue)
            {
                throw new WriteException(Notice.Of($"{what.Japanese}が {count} 個あります。MMDの作品に入るのは {byte.MaxValue} 個までです。", $"There are {count} {what.English}. A project of MMD has room for {byte.MaxValue}."));
            }

            w.Write((byte)count);
        }

        private void U8(int value, Both what)
        {
            if (value is < 0 or > byte.MaxValue)
            {
                throw Refusal($"{what.Japanese}（{value}）が、MMDの作品に書ける範囲（0から{byte.MaxValue}）を超えています。", $"The {what.English} ({value}) is outside of what a project of MMD can have (0 to {byte.MaxValue}).");
            }

            w.Write((byte)value);
        }

        private byte[] Bytes(Cp932Text text) => text.BytesToWrite(($"{_where().Japanese}: ", $"In {_where().English}: "));

        /// <summary>A name of a model, a bone or a morph. None stops the saving, see <see cref="ProjectNames"/> and, for what is left, <see cref="Cp932Text.ForProject"/>.</summary>
        private void Text(Cp932Text text)
        {
            var bytes = Bytes(text.ForProject());
            w.Write((byte)bytes.Length);
            w.Write(bytes);
        }

        private void Texts(ImmutableArray<Cp932Text> texts)
        {
            w.Write(texts.Length);
            foreach (var text in texts)
            {
                Text(text);
            }
        }

        private void Fixed(Cp932Text text, int size)
        {
            var bytes = Bytes(text);
            if (bytes.Contains((byte)0))
            {
                throw Problem($"「{text.Text.Replace("\0", "\\0")}」の途中に、終わりを表す文字（0）があります。", $"\"{text.Text.Replace("\0", "\\0")}\" has the letter within it that ends a text (0).");
            }

            if (bytes.Length == size && text.FillsField)
            {
                w.Write(bytes);
                return;
            }

            if (bytes.Length >= size)
            {
                throw Refusal($"「{text}」は長すぎて、MMDの作品に書けません（{size - 1}バイト、全角{(size - 1) / 2}文字まで）。短くするか、ファイルを浅いフォルダーへ移してください。",
                    $"\"{text}\" is too long for a project of MMD (at most {size - 1} bytes, or {(size - 1) / 2} Japanese letters). Please make it shorter, or move the file into a folder with a shorter path.");
            }

            w.Write(bytes);
            w.Write((byte)0);
            for (var i = bytes.Length + 1; i < size; i++)
            {
                w.Write(padding);
            }
        }

        private void Curves(ImmutableArray<byte> bytes, int size)
        {
            w.Write(Sized(bytes, size, ("補間曲線のバイト", "bytes of the interpolation curve")).AsSpan());
        }

        private void F32(float value)
        {
            w.Write(float.IsFinite(value) ? value : throw Problem("数として正しくない値があります。", "There is a value that is not a correct number."));
        }

        private void Vector(Vector3 v)
        {
            F32(v.X);
            F32(v.Y);
            F32(v.Z);
        }

        private void Turn(Quaternion q)
        {
            F32(q.X);
            F32(q.Y);
            F32(q.Z);
            F32(q.W);
        }

        private void Bone(PmmBoneRef bone) => Ints(bone.Model, bone.Bone);

        private void Flag(bool value) => w.Write(value);

        private void Flags(ImmutableArray<bool> values)
        {
            foreach (var value in values)
            {
                w.Write(value);
            }
        }

        private void Counted(ImmutableArray<int> values)
        {
            w.Write(values.Length);
            Ints(values.AsSpan());
        }

        private void Ints(params ReadOnlySpan<int> values)
        {
            foreach (var value in values)
            {
                w.Write(value);
            }
        }
    }
}
