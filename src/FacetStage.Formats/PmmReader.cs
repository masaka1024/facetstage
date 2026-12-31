using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>Reads MMD's project files, "Polygon Movie maker 0001" and "0002". PMMの形式.md describes the layout.</summary>
public static partial class PmmReader
{
    /// <summary>In bytes: a larger file is refused.</summary>
    public const int MaxSize = 512 * 1024 * 1024;

    /// <param name="findModel">
    /// Loads the model that the file names, or returns null; asked once for each name. A project of version 0002 is read without
    /// it, and only that model has no <see cref="PmmModel.Data"/>. One of version 0001 does not say how many bones a model has,
    /// so nothing after a missing model can be found.
    /// </param>
    /// <exception cref="FormatException">This is not a PMM, it is damaged, or it is an old one and a model is missing.</exception>
    public static PmmDocument Read(Stream stream, Func<string, ModelData?> findModel) => new Parser(stream, findModel).Read();

    /// <summary>
    /// Where the model or accessory with a number stands. The file says by its number which one the panel shows, so that this is no position when one before it was removed: after_4 of the
    /// recording orders has 2 where two accessories are left. ASSUMED: the same for the models. In カメラ編 their number can be that of one that is gone (model_delete), and says nothing.
    /// </summary>
    /// <returns>The number itself when there is none, and in a damaged file that has a number twice: there it leads to no single one.</returns>
    internal static int PlaceOf(int[] numbers, int number) => Array.IndexOf(numbers, number) is >= 0 and var place && AreDistinct(numbers) ? place : number;

    /// <summary>The way back.</summary>
    internal static int NumberAt(int[] numbers, int place) => (uint)place < (uint)numbers.Length && AreDistinct(numbers) ? numbers[place] : place;

    private static bool AreDistinct(int[] numbers) => numbers.Distinct().Count() == numbers.Length;

    private sealed partial class Parser(Stream stream, Func<string, ModelData?> findModel)
    {
        private const int PathSize = 256, AccessoryNameSize = 100, OldNameSize = 20;

        private readonly ByteReader _r = new(stream, "PMM", MaxSize);
        private readonly WarningList _warnings = new();
        private readonly List<PmmUnknown> _unknown = [];
        private readonly List<string> _notes = [];
        private readonly Dictionary<string, (ModelData? Data, string? Problem)> _models = [];
        private bool _isOld;
        private bool _hasEnded;
        private int _notNumbers;
        private int _notFlags;

        public PmmDocument Read()
        {
            ReadVersion();
            var view = ReadView();
            var models = _r.U8();
            if (_isOld)
            {
                Skip(OldNameSize * models);    // the names in the order of drawing; they come again
            }

            var document = new PmmDocument
            {
                Version = _isOld ? 1 : 2,
                View = view,
                Models = [.. _r.Array(models, ReadModel)],
                Camera = [],
                CameraNow = null!,
                Light = [],
                LightNow = null!,
                Accessories = [],
                AccessoryPanel = null!,
                Gravity = [new PmmGravityKey(0, false, 10, 9.8f, -Vector3.UnitY, false)],
                GravityNow = new PmmGravityNow(9.8f, 10, -Vector3.UnitY, false),
                SelfShadow = [new PmmSelfShadowKey(0, 1, new PmmSettings().SelfShadowDistance, false)],
                Settings = new PmmSettings(),
                Unknown = [],
                Notes = [],
                Warnings = [],
            };
            CheckNumbers(document.Models);

            _r.Section("カメラのキー");
            var camera = Keys(1, _isOld ? 66 : 74, ReadCameraKey);
            _r.Section("カメラの今の値");
            var cameraNow = new PmmCameraNow(Vec3(), Vec3(), Vec3(), Flag(), PmmBoneRef.None);
            var light = One("照明", 37, ReadLightKey);
            _r.Section("照明の今の値");
            document = document with { Light = light, LightNow = new PmmLightNow(Vec3(), Vec3()) };
            _r.Section("アクセサリ");
            document = document with { AccessoryPanel = new PmmAccessoryPanel(_r.U8(), _r.I32()), Accessories = ReadAccessories(), Settings = ReadSettings() };

            document = _isOld ? ReadOldEnd(document, cameraNow, camera) : ReadNewEnd(document, cameraNow, camera);
            if (_r.Remaining > 0)
            {
                AddUnknown(PmmUnknown.End, _r.Remaining);
                _warnings.Add(() => $"ファイルの末尾に、分からないデータが {_unknown[^1].Bytes.Length} バイトあります。");
            }

            if (_notNumbers > 0)
            {
                _warnings.AddLoss(() => $"数として正しくない値が {_notNumbers} 個あります。0にします。");
            }

            if (_notFlags > 0)
            {
                _warnings.AddLoss(() => $"0か1のはずの値で、違うものが {_notFlags} 個あります。1にします。");
            }

            document = document with
            {
                AccessoryPanel = document.AccessoryPanel with { Selected = PlaceOf([.. document.Accessories.Select(a => a.Number)], document.AccessoryPanel.Selected) },
                View = document.View.IsEditingCamera ? document.View : document.View with { SelectedModel = PlaceOf([.. document.Models.Select(m => m.Number)], document.View.SelectedModel) },
            };
            return document with { Unknown = [.. _unknown], Notes = [.. _notes], Warnings = _warnings.ToImmutable(), Losses = _warnings.Losses };
        }

        private void ReadVersion()
        {
            var text = Cp932.FixedString(_r.Bytes(30));
            const string start = "Polygon Movie maker ";
            if (!text.StartsWith(start, StringComparison.Ordinal))
            {
                throw _r.Error("PMMファイルではありません");
            }

            _isOld = text[start.Length..] switch
            {
                "0001" => true,
                "0002" => false,
                var other => throw _r.Error($"対応していないバージョン {other} です"),
            };
        }

        private PmmView ReadView() => new(_r.I32(), _r.I32(), _r.I32(), F32(), Flag(), _isOld ? [.. _r.Array(5, Flag), true] : [.. _r.Array(6, Flag)], _r.U8());

        /// <summary>A number that a model refers to must belong to one model only.</summary>
        private void CheckNumbers(ImmutableArray<PmmModel> models)
        {
            foreach (var group in models.GroupBy(m => m.Number).Where(g => g.Count() > 1))
            {
                _warnings.Add(() => Notice.Of($"番号 {group.Key} のモデルが {group.Count()} 個あります。外部親とカメラの追従には、最初の「{group.First().ShownName}」を使います。",
                    $"{group.Count()} models have the number {group.Key}. For outside parents and what the camera follows, the first one, \"{group.First().ShownNameEnglish}\", is used."));
            }
        }

        private PmmModel ReadModel()
        {
            _r.Section("モデル");
            var number = _r.U8();
            var ownName = _isOld ? Fixed(OldNameSize) : Text();
            var nameEnglish = _isOld ? default : Text();
            var file = Fixed(PathSize);
            var data = Find(PmmModel.ShownNameOf(ownName, file, null), file);
            var name = PmmModel.ShownNameOf(ownName, file, data);
            _r.Section($"モデル「{name}」");

            int? rows = _isOld ? null : _r.U8();
            Cp932Text[] boneNames, morphNames;
            int[] ikBones, parentable;
            if (_isOld)
            {
                var names = ProjectNames.Of(data!);
                (boneNames, morphNames) = ([.. names.Bones], [.. names.Morphs]);
                (ikBones, parentable, nameEnglish) = (data!.IkOrder, ModelInProject.ParentableBones(data), ModelInProject.NameEnglish(data));
            }
            else
            {
                // Each of them has more than its name in the file: a first key and the values of now.
                boneNames = Counted(1 + 58 + 31, Text);
                morphNames = Counted(1 + 17 + 4, Text);
                ikBones = Counted(4 + 1 + 1, _r.I32);
                parentable = Counted(4 + 8 + 16, _r.I32);
            }

            var drawOrder = _r.U8();
            var isVisible = Flag();
            var panel = new PmmModelPanel(_r.I32(), [.. _r.Array(4, _r.I32)], OpenFrames(name, rows, morphNames.Length, data), _r.I32());
            var lastFrame = _r.I32();

            _r.Section($"モデル「{name}」のボーンのキー");
            var bones = Keys(boneNames.Length, _isOld ? 57 : 58, ReadBoneKey).Follow(i => $"モデル「{name}」のボーン「{NameOf(boneNames, i)}」", _warnings);
            _r.Section($"モデル「{name}」のモーフのキー");
            var morphs = Keys(morphNames.Length, 17, head => new PmmLinkedKey<PmmMorphKey>(head.Next, new PmmMorphKey(head.Frame, F32(), Flag())))
                .Follow(i => $"モデル「{name}」のモーフ「{NameOf(morphNames, i)}」", _warnings);
            _r.Section($"モデル「{name}」の表示とIKのキー");
            var parents = _isOld ? 0 : parentable.Length;
            ImmutableArray<PmmBoneRef> noParents = _isOld ? [.. parentable.Select(_ => PmmBoneRef.None)] : [];
            var display = Keys(1, 14L + ikBones.Length + (8L * parents), head => new PmmLinkedKey<PmmDisplayKey>(
                head.Next, new PmmDisplayKey(head.Frame, Flag(), Flags(ikBones.Length), _isOld ? noParents : Many(parents, 8, BoneRef), Flag())))
                .Follow(_ => $"モデル「{name}」の表示とIK", _warnings)[0];

            _r.Section($"モデル「{name}」の今の値");
            var now = new PmmModelNow(ReadBonesNow(name, boneNames.Length), Many(morphNames.Length, 4, F32), Flags(ikBones.Length),
                _isOld ? [.. parentable.Select(_ => new PmmParentNow(0, 0, PmmBoneRef.None))] : Many(parents, 16, () => new PmmParentNow(_r.I32(), _r.I32(), BoneRef())));

            // An old file has the edge and the self shadow in its end; the order of calculation is nowhere.
            return new PmmModel
            {
                Number = number,
                Name = ownName,
                NameEnglish = nameEnglish,
                File = file,
                Data = data,
                BoneNames = [.. boneNames],
                MorphNames = [.. morphNames],
                IkBones = [.. ikBones],
                ParentableBones = [.. parentable],
                Bones = bones,
                Morphs = morphs,
                Display = display,
                Now = now,
                IsAdditive = !_isOld && Flag(),
                EdgeSize = _isOld ? 1 : F32(),
                HasSelfShadow = _isOld || Flag(),
                CalculationOrder = _isOld ? drawOrder : _r.U8(),
                DrawOrder = drawOrder,
                IsVisible = isVisible,
                LastFrame = lastFrame,
                Panel = panel,
            };
        }

        /// <summary>
        /// The marks of the timeline, mended as far as FacetStage once wrote them wrong: until December 2026 it counted the frame of the expressions of a model that has none, as MMD does not. A model that
        /// has expressions, but none in that frame, keeps the mark: the names in the project do not say whether the file of the model was another one then, and the timeline counts with it.
        /// In a project that had been one of version 0001 that number then differed from that of the marks, and MMD ends when it opens it.
        /// </summary>
        /// <param name="rows">What the file says before the names; null when it does not.</param>
        private ImmutableArray<bool> OpenFrames(string name, int? rows, int morphs, ModelData? data)
        {
            ImmutableArray<bool> marks = [.. _r.Array(_r.U8(), Flag)];
            // MMD opens these, and does the same.
            var mended = !_isOld && morphs == 0 && data is not null && ModelInProject.FrameWithoutMark(data) is >= 0 and var none && marks.Length == ModelInProject.FrameMarks(data) + 1
                ? marks.RemoveAt(none + 1) : marks;
            if (rows is { } other && other != marks.Length)
            {
                _warnings.Add(() => $"モデル「{name}」の表示枠の数が、ファイルの中の2か所で違います（{other} と {marks.Length}）。MMDは、このファイルを開くと異常終了することがあります。保存し直すと、{mended.Length} にそろいます。");
            }
            else if (mended.Length != marks.Length)
            {
                _notes.Add($"モデル「{name}」の表示枠の数に、表情のない「表情」の枠が入っています。MMDと同じように外しました。保存し直すと、{marks.Length} が {mended.Length} になります。");
            }

            return mended;
        }

        private static string NameOf(Cp932Text[] names, int index) => index < names.Length && names[index].Text.Length > 0 ? names[index].ToShow() : "（名前なし）";

        private ModelData? Find(string name, string file)
        {
            if (!_models.TryGetValue(file, out var found))
            {
                try
                {
                    found = (findModel(file), null);
                }
                catch (Exception error) when (error is FormatException or IOException or UnauthorizedAccessException)
                {
                    found = (null, FileProblem.Reason(error));
                }

                _models.Add(file, found);
            }

            if (found.Data is null)
            {
                var what = found.Problem is null ? $"モデル「{name}」のファイル「{file}」が見つかりません。" : $"モデル「{name}」のファイル「{file}」を読めません。{found.Problem}";
                if (_isOld)
                {
                    throw new FormatException($"PMM: {what}古い形式（0001）のPMMは、モデルのファイルがないと、その先を読めません。");
                }

                _warnings.Add(() => what + "このモデルだけを除きます。");
            }

            return found.Data;
        }

        private PmmLinkedKey<PmmBoneKey> ReadBoneKey((int Frame, int Next) head)
        {
            var curves = _r.Bytes(16).ToImmutableArray();
            var (move, turn, isSelected) = (Vec3(), Turn(), Flag());
            return new(head.Next, new PmmBoneKey(head.Frame, move, turn, curves, !_isOld && Flag(), isSelected));
        }

        private ImmutableArray<PmmBoneNow> ReadBonesNow(string model, int count)
        {
            var eighth = ImmutableArray.CreateBuilder<byte>();
            var start = _r.Position;
            var bones = Many(count, _isOld ? 34 : 31, () =>
            {
                var (move, turn) = (Vec3(), Turn());
                if (_isOld)
                {
                    eighth.AddRange(_r.Bytes(4));
                }

                var isPhysicsOff = !_isOld && Flag();
                return new PmmBoneNow(move, turn, Flag(), isPhysicsOff, Flag());
            });
            if (_isOld)
            {
                _unknown.Add(new PmmUnknown($"モデル「{model}」の今の値: ボーンごとの8つ目の数", start, eighth.ToImmutable()));
            }

            return bones;
        }

        private PmmLinkedKey<PmmCameraKey> ReadCameraKey((int Frame, int Next) head) => new(head.Next, new PmmCameraKey(
            head.Frame, F32(), Vec3(), Vec3(), _isOld ? PmmBoneRef.None : BoneRef(), _r.Bytes(24).ToImmutableArray(), Flag(), _r.I32(), Flag()));

        private PmmLightKey ReadLightKey(int frame) => new(frame, Vec3(), Vec3(), Flag());

        private ImmutableArray<PmmAccessory> ReadAccessories()
        {
            var count = _r.U8();
            Skip(AccessoryNameSize * count);    // in the order of drawing; they come again
            var accessories = ImmutableArray.CreateBuilder<PmmAccessory>(count);
            for (var i = 0; i < count; i++)
            {
                _r.Section("アクセサリ");
                _r.Item = i;
                var (number, name, file, order) = (_r.U8(), Fixed(AccessoryNameSize), Fixed(PathSize), _r.U8());
                accessories.Add(new PmmAccessory
                {
                    Number = number,
                    Name = name,
                    File = file,
                    DrawOrder = order,
                    Keys = One($"アクセサリ「{name}」", 51, frame => ReadAccessoryValues(frame, isNow: false)),
                    Now = ReadAccessoryValues(0, isNow: true),
                    IsAdditive = !_isOld && Flag(),
                });
            }

            return accessories.MoveToImmutable();
        }

        /// <summary>Keys have place, turn, size; the values of now have turn, size, place.</summary>
        private PmmAccessoryKey ReadAccessoryValues(int frame, bool isNow)
        {
            var shown = _r.U8();
            var (parent, first) = (BoneRef(), Vec3());
            float size;
            Vector3 second;
            if (isNow)
            {
                (size, second) = (F32(), Vec3());
            }
            else
            {
                (second, size) = (Vec3(), F32());
            }

            var (position, turn) = isNow ? (second, first) : (first, second);
            return new PmmAccessoryKey(frame, (shown & 1) != 0, shown >> 1, parent, position, turn, size, Flag(), !isNow && Flag());
        }

        private PmmSettings ReadSettings()
        {
            _r.Section("設定");
            var settings = new PmmSettings
            {
                CurrentFrame = _r.I32(),
                TimelineState = [_r.I32(), _r.I32(), _r.I32()],
                LookMode = _r.U8(),
                Repeats = Flag(),
                StaysWhereStopped = Flag(),
                StartsAtShownFrame = Flag(),
                PlayFrom = _r.I32(),
                PlayTo = _r.I32(),
                PlaysSound = Flag(),
                SoundFile = Fixed(PathSize),
                Film = ReadBackground(isFilm: true),
                Picture = ReadBackground(isFilm: false),
                ShowsInformation = Flag(),
                ShowsAxes = Flag(),
                ShowsGroundShadow = Flag(),
                FrameRate = F32(),
                ScreenCapture = _r.I32(),
                FirstAccessoryAfterModels = _r.I32(),
                GroundShadowStrength = F32(),
            };
            return _isOld ? settings : settings with { IsGroundShadowTransparent = Flag(), PhysicsMode = _r.U8() };
        }

        private PmmBackground ReadBackground(bool isFilm)
        {
            var (x, y, size, file) = (_r.I32(), _r.I32(), F32(), Fixed(PathSize));
            return new PmmBackground(file, x, y, size, Flag(isFilm ? _r.I32() : _r.U8()));
        }

        /// <summary>The first key of each track, then a count and all others with their numbers.</summary>
        /// <param name="size">Bytes of one key without its number.</param>
        private PmmKeyTable<T> Keys<T>(int tracks, long size, Func<(int Frame, int Next), PmmLinkedKey<T>> read) where T : PmmKey
        {
            PmmLinkedKey<T> Key()
            {
                var frame = _r.I32();
                Skip(4);    // the key before, which follows from the others
                return read((frame, _r.I32()));
            }

            CheckRoom(tracks, size);
            var firsts = _r.Array(tracks, Key);
            var count = _r.I32();
            CheckRoom(count, size + 4);
            var numbers = new int[count];
            var others = new PmmLinkedKey<T>[count];
            for (var i = 0; i < count; i++)
            {
                _r.Item = i;
                numbers[i] = _r.I32();
                others[i] = Key();
            }

            _r.Item = -1;
            return new PmmKeyTable<T>(firsts, numbers, others);
        }

        /// <summary>The keys of something that has a single track.</summary>
        private ImmutableArray<T> One<T>(string name, int size, Func<int, T> read) where T : PmmKey
        {
            _r.Section($"{name}のキー");
            return Keys(1, size, head => new PmmLinkedKey<T>(head.Next, read(head.Frame))).Follow(_ => name, _warnings)[0];
        }

        private void CheckRoom(int count, long size)
        {
            if (count < 0 || count * size > _r.Remaining)
            {
                throw _r.Error($"件数 {count} がファイルの残りに収まりません");
            }
        }

        private T[] Counted<T>(int size, Func<T> read) => _r.Array(_r.Count(size), read);

        private ImmutableArray<T> Many<T>(int count, int size, Func<T> read)
        {
            CheckRoom(count, size);
            var items = ImmutableArray.CreateBuilder<T>(count);
            for (var i = 0; i < count; i++)
            {
                items.Add(read());
            }

            return items.MoveToImmutable();
        }

        private ImmutableArray<bool> Flags(int count) => Many(count, 1, Flag);

        /// <summary>
        /// 0 or 1. An old file has no other sign that a model has another number of bones than when the project was saved, and
        /// everything after it is read from the wrong place; there anything else is an error.
        /// </summary>
        private bool Flag() => _r.U8() switch
        {
            > 1 when _isOld => throw _r.Error("データがずれています。壊れているか、モデルのファイルが保存したときと違います"),
            var value => Flag(value),
        };

        private bool Flag(int value)
        {
            _notFlags += value is 0 or 1 ? 0 : 1;
            return value != 0;
        }

        private float F32()
        {
            var value = _r.F32();
            if (float.IsFinite(value))
            {
                return value;
            }

            _notNumbers++;
            return 0;
        }

        private Vector3 Vec3() => new(F32(), F32(), F32());

        private Quaternion Turn() => new(F32(), F32(), F32(), F32());

        private PmmBoneRef BoneRef() => new(_r.I32(), _r.I32());

        private Cp932Text Text() => Cp932Text.Of(_r.Bytes(_r.U8()));

        private Cp932Text Fixed(int size) => Cp932Text.OfField(_r.Bytes(size));

        private void Skip(int count) => _r.Bytes(count);

        private void AddUnknown(string where, int count) => _unknown.Add(new PmmUnknown(where, _r.Position, _r.Bytes(count).ToImmutableArray()));
    }
}
