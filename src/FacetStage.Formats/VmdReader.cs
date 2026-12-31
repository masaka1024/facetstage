using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>Reads VMD motions, also the short ones of old programs: the file may end after each kind of keys.</summary>
public static class VmdReader
{
    /// <summary>In bytes. Over a million keys of bones: a dance of ten minutes with a key on every second frame of 130 bones. More would let the user wait.</summary>
    public const int MaxSize = 128 * 1024 * 1024;

    /// <exception cref="FormatException">This is not a VMD, or it is damaged.</exception>
    public static VmdData Read(Stream stream) => new Parser(stream).Read();

    /// <summary>The keys of one kind in the order of the file.</summary>
    private interface IPart
    {
        string Name { get; }

        /// <summary>The first thing in it that no motion has, or why the reading ended in it.</summary>
        FormatException? Defect { get; }

        int Count { get; }
        int NotNumbers { get; }
        void Drop();
    }

    private sealed class Part<T>(string name) : IPart
    {
        public string Name => name;
        public List<T> Keys { get; } = [];
        public FormatException? Defect { get; set; }
        public int NotNumbers { get; set; }
        public int Count => Keys.Count;

        public void Drop()
        {
            Keys.Clear();
            NotNumbers = 0;
        }
    }

    private sealed class Parser(Stream stream)
    {
        // Generous: MMD itself stays far below. They only count in a file that does not end where it should.
        private const int MaxFrame = 10_000_000;
        private const float MaxLength = 1e7f;
        private const float MaxAngle = 1e4f;

        /// <summary>Colours and directions: MMD does not go beyond 1.</summary>
        private const float MaxUnit = 1.01f;

        /// <summary>The smallest normal float. Whole numbers below 8 million, read as a float, are smaller.</summary>
        private const float MinValue = 1.17549435e-38f;

        private readonly ByteReader _r = new(stream, "VMD", MaxSize);
        private readonly WarningList _warnings = new();
        private readonly List<IPart> _parts = [];
        private bool _hasStopped;
        private FormatException? _odd;
        private int _lastFrame;
        private int _notNumbers;
        private int _negative;

        public VmdData Read()
        {
            var version = Cp932.FixedString(_r.Bytes(30));
            var isOld = version == "Vocaloid Motion Data file";
            if (!isOld && version != "Vocaloid Motion Data 0002")
            {
                throw _r.Error("VMDファイルではありません");
            }

            var name = VmdName.Of(_r.Bytes(isOld ? 10 : 20), 20).Text;
            var bones = Section("ボーン", 111, () => (Name(VmdName.TrackSize), new VmdBoneKey(Frame(), Vec3(MaxLength), Turn(), Curves(64, 16))));
            var morphs = Section("モーフ", 23, () => (Name(VmdName.TrackSize), new VmdMorphKey(Frame(), F32(MaxLength))));
            var firstLate = _parts.Count;
            var afterMorphs = _r.Position;
            var camera = new Part<VmdCameraKey>("カメラ");
            if (isOld && _r.Remaining >= 4 && _r.I32() != 0)
            {
                // No such file is known, so its layout is not either.
                _warnings.Add(() => "古い形式のVMDのカメラと照明は読めません。ボーンとモーフだけを使います。");
                Skip();
            }
            else if (!isOld)
            {
                camera = Section("カメラ", 61, () => new VmdCameraKey(NextFrame(), F32(MaxLength), Vec3(MaxLength), Vec3(MaxAngle), Curves(24, 24), ViewAngle(), Flag()));
            }

            var light = Section("照明", 28, () => new VmdLightKey(NextFrame(), LightColor(), LightDirection()));
            var shadow = Section("セルフシャドウ", 9, () => new VmdSelfShadowKey(NextFrame(), ShadowMode(), ShadowDistance()));
            var display = Section("表示とIK", 9, ReadDisplay);
            if (_hasStopped || _r.Remaining > 0)
            {
                if (!isOld && bones.Defect is null && morphs.Defect is null && DisplayBeforeCamera(afterMorphs) is { } displaced)
                {
                    _parts[firstLate..].ForEach(p => p.Drop());
                    display = displaced;
                    _warnings.Add(() => "表示とIKのキーが、カメラのキーの場所にあります。読みましたが、MMDではこの通りにならないことがあります。");
                }
                else
                {
                    Judge(firstLate);
                }
            }

            var data = new VmdData
            {
                ModelName = name,
                Bones = Tracks(bones),
                Morphs = Tracks(morphs),
                Camera = InOrder(camera.Keys),
                Light = InOrder(light.Keys),
                SelfShadow = InOrder(shadow.Keys),
                Display = InOrder(display.Keys),
                Warnings = [],
            };
            if (_negative > 0)
            {
                _warnings.Add(() => $"フレーム番号が正しくないキーが {_negative} 個あります。使いません。");
            }

            var notNumbers = _parts.Sum(p => p.NotNumbers);
            if (notNumbers > 0)
            {
                _warnings.Add(() => $"数として正しくない値が {notNumbers} 個あります。0にします。");
            }

            return data with { Warnings = _warnings.ToImmutable() };
        }

        /// <summary>
        /// For a file that does not end where it should. Either there is something behind the keys, or a count is wrong and
        /// what follows it was read from the wrong place. So the first kind with an odd key goes, and all behind it.
        /// </summary>
        private void Judge(int firstLate)
        {
            var first = _parts.FindIndex(p => p.Defect is not null);
            if (first < 0)
            {
                _warnings.Add(() => $"ファイルの末尾の {_r.Remaining} バイトを読めません。キーが足りないことがあります。");
                return;
            }

            var defect = _parts[first].Defect!;
            var dropped = _parts[first..];
            dropped.ForEach(p => p.Drop());
            if (first < firstLate || _parts.All(p => p.Count == 0))
            {
                throw defect;
            }

            _warnings.Add(() => $"{defect.Message}{string.Join("、", dropped.Select(p => p.Name))}のキーは使いません。");
        }

        /// <summary>
        /// One program writes display and IK right after the morphs, and only then the counts of camera, light and self shadow, all
        /// 0. Null when there is any doubt that this is such a file: every value must be a usual one, an IK bone must be named, and
        /// the three counts must be the end of the file.
        /// </summary>
        private Part<VmdDisplayKey>? DisplayBeforeCamera(int start)
        {
            const int emptyCounts = 3 * sizeof(int);

            var end = _r.Position;
            _r.Position = start;
            var part = new Part<VmdDisplayKey>("表示とIK");
            Fill(part, 9, ReadDisplay);
            var fits = part.Defect is null && part.Keys.Any(k => k.Ik.Length > 0)
                && _r.Remaining == emptyCounts && _r.Bytes(emptyCounts).IndexOfAnyExcept((byte)0) < 0;
            if (fits)
            {
                return part;
            }

            _r.Position = end;
            return null;
        }

        private void Skip() => _r.Bytes(_r.Remaining);

        private VmdDisplayKey ReadDisplay()
        {
            // Not in order of frames in some good files.
            var frame = Frame();
            var isVisible = Flag();
            var count = _r.Count(VmdName.IkSize + 1);
            var ik = ImmutableArray.CreateBuilder<VmdIk>(count);
            for (var i = 0; i < count; i++)
            {
                ik.Add(new VmdIk(Name(VmdName.IkSize), Flag()));
            }

            return new VmdDisplayKey(frame, isVisible, ik.MoveToImmutable());
        }

        /// <summary>Keys of bones or morphs, which all stand together, each with its name.</summary>
        private ImmutableArray<VmdTrack<T>> Tracks<T>(Part<(VmdName, T)> part) where T : VmdKey
        {
            var tracks = new Dictionary<string, (VmdName Name, List<T> Keys)>();
            var order = new List<string>();
            foreach (var (name, key) in part.Keys)
            {
                if (!tracks.TryGetValue(name.Key, out var track))
                {
                    tracks[name.Key] = track = (name, []);
                    order.Add(name.Key);
                }

                track.Keys.Add(key);
            }

            return [.. order.Select(k => new VmdTrack<T>(tracks[k].Name, InOrder(tracks[k].Keys)))];
        }

        /// <summary>By frame. Of several keys on one frame MMD keeps the last it loads.</summary>
        private ImmutableArray<T> InOrder<T>(IReadOnlyCollection<T> keys) where T : VmdKey
        {
            var sorted = ImmutableArray.CreateBuilder<T>(keys.Count);
            foreach (var key in keys.OrderBy(k => k.Frame))
            {
                if (key.Frame < 0)
                {
                    _negative++;
                }
                else if (sorted.Count > 0 && sorted[^1].Frame == key.Frame)
                {
                    sorted[^1] = key;
                }
                else
                {
                    sorted.Add(key);
                }
            }

            return sorted.ToImmutable();
        }

        /// <summary>
        /// All keys of one kind. A defect ends the reading, because nobody knows where the next kind begins. Odd values are only
        /// noted: a file that ends where it should may have them.
        /// </summary>
        private Part<T> Section<T>(string name, int size, Func<T> read)
        {
            var part = new Part<T>(name);

            // Less than a count behind some keys is no damaged kind but rubbish at the end.
            var isRubbish = _r.Remaining < 4 && _parts.Any(p => p.Count > 0);
            _parts.Add(part);
            if (_hasStopped || _r.Remaining == 0 || isRubbish)
            {
                return part;
            }

            Fill(part, size, read);
            return part;
        }

        private void Fill<T>(Part<T> part, int size, Func<T> read)
        {
            _r.Section(part.Name);
            _odd = null;
            _lastFrame = 0;
            _notNumbers = 0;
            try
            {
                var count = _r.Count(size);
                part.Keys.EnsureCapacity(count);
                for (var i = 0; i < count; i++)
                {
                    _r.Item = i;
                    part.Keys.Add(read());
                }
            }
            catch (FormatException error)
            {
                _hasStopped = true;
                _odd ??= error;
            }

            part.Defect = _odd;
            part.NotNumbers = _notNumbers;
        }

        private void Expect(bool isUsual, string otherwise)
        {
            if (!isUsual)
            {
                _odd ??= _r.Error(otherwise);
            }
        }

        private int Frame()
        {
            var frame = _r.I32();
            Expect(frame is >= 0 and <= MaxFrame, "フレーム番号が正しくありません");
            return frame;
        }

        /// <summary>For camera, light and self shadow. MMD writes them by frame.</summary>
        private int NextFrame()
        {
            var frame = Frame();
            Expect(frame >= _lastFrame, "フレーム番号が前のキーより小さくなっています");
            return _lastFrame = frame;
        }

        private VmdName Name(int size)
        {
            var name = VmdName.Of(_r.Bytes(size), size);
            Expect(name.Key.Length > 0 && !name.Key.Any(c => c < ' '), "名前が正しくありません");
            return name;
        }

        private bool Flag()
        {
            var value = _r.U8();
            Expect(value <= 1, "0か1のはずの値が違います");
            return value != 0;
        }

        private int ShadowMode()
        {
            var mode = _r.U8();
            Expect(mode <= 2, "モードが正しくありません");
            return mode;
        }

        /// <summary>0.1 minus 0 to 9999 hundred thousandths in MMD.</summary>
        private float ShadowDistance()
        {
            var distance = F32(MaxUnit);
            Expect(distance is > 0.9e-5f and < 0.101f, "距離が正しくありません");
            return distance;
        }

        /// <summary>A black light is possible, but far more often it is the zeros of something else.</summary>
        private Vector3 LightColor()
        {
            var color = Vec3(MaxUnit);
            Expect(color is { X: >= 0, Y: >= 0, Z: >= 0 } && color != Vector3.Zero, "色が正しくありません");
            return color;
        }

        private Vector3 LightDirection()
        {
            var direction = Vec3(MaxUnit);
            Expect(direction != Vector3.Zero, "向きがありません");
            return direction;
        }

        private int ViewAngle()
        {
            var angle = _r.I32();
            Expect(angle is >= 1 and <= 180, "視野角が正しくありません");
            return angle;
        }

        /// <param name="used">Behind them are shifted copies, whose ends hold rubbish also in good files.</param>
        private ImmutableArray<byte> Curves(int count, int used)
        {
            var bytes = _r.Bytes(count).ToImmutableArray();
            Expect(bytes.AsSpan(0, used).IndexOfAnyExceptInRange((byte)0, (byte)127) < 0, "補間曲線が正しくありません");
            return bytes;
        }

        private float F32(float limit)
        {
            var value = _r.F32();
            var size = Math.Abs(value);
            Expect(size == 0 || (size >= MinValue && size <= limit), "値が正しくありません");
            return Finite(value);
        }

        private float Finite(float value)
        {
            if (float.IsFinite(value))
            {
                return value;
            }

            _notNumbers++;
            return 0;
        }

        private Vector3 Vec3(float limit) => new(F32(limit), F32(limit), F32(limit));

        /// <summary>Its parts can be as small as they like, good files have that, but not the whole.</summary>
        private Quaternion Turn()
        {
            var turn = new Quaternion(_r.F32(), _r.F32(), _r.F32(), _r.F32());
            Expect(turn.Length() is > 0.5f and < 2, "回転が正しくありません");
            return new Quaternion(Finite(turn.X), Finite(turn.Y), Finite(turn.Z), Finite(turn.W));
        }
    }
}
