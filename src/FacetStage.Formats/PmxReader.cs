using System.Numerics;
using System.Text;

namespace FacetStage.Formats;

/// <summary>Reads PMX 2.0 / 2.1.</summary>
public static class PmxReader
{
    public static ModelData Read(Stream stream) => new Parser(stream, null).Read();

    /// <param name="places">Gets where in the file things are.</param>
    internal static ModelData Read(Stream stream, PmxPlaces places) => new Parser(stream, places).Read();

    private sealed class Parser
    {
        private readonly ByteReader _r;
        private readonly ModelData _model = new() { Format = ModelFormat.Pmx, HasEnglish = true };
        private Encoding _encoding = Encoding.Unicode;
        private float _version;
        private int _addUvCount, _vertexSize, _textureSize, _materialSize, _boneSize, _morphSize, _rigidSize;

        private readonly PmxPlaces? _places;

        public Parser(Stream stream, PmxPlaces? places) => (_r, _places) = (new ByteReader(stream, "PMX"), places);

        public ModelData Read()
        {
            ReadHeader();
            ReadVertices();
            ReadIndices();
            ReadTextures();
            ReadMaterials();
            ReadBones();
            ReadMorphs();
            ReadDisplayFrames();
            ReadRigidBodies();
            ReadJoints();
            ReadEnd();
            PmxReferences.Repair(_model);
            return _model;
        }

        private void ReadHeader()
        {
            if (!_r.Bytes(4).SequenceEqual("PMX "u8))
            {
                throw _r.Error("PMXファイルではありません");
            }

            _version = _r.F32();
            if (_version is not (2.0f or 2.1f))
            {
                throw _r.Error($"対応していないバージョン {_version} です");
            }

            var globals = _r.Bytes(_r.U8());
            if (globals.Length < 8)
            {
                throw _r.Error("設定値が足りません");
            }

            _encoding = globals[0] switch
            {
                0 => Encoding.Unicode,
                1 => Encoding.UTF8,
                _ => throw _r.Error("文字コードの指定が不正です"),
            };
            _addUvCount = globals[1];
            if (_addUvCount > 4)
            {
                throw _r.Error("追加UVの数が不正です");
            }

            foreach (var size in globals[2..8])
            {
                if (size is not (1 or 2 or 4))
                {
                    throw _r.Error("番号の大きさが不正です");
                }
            }

            (_vertexSize, _textureSize, _materialSize) = (globals[2], globals[3], globals[4]);
            (_boneSize, _morphSize, _rigidSize) = (globals[5], globals[6], globals[7]);

            _model.PmxTextureSize = _textureSize;
            if (_places is not null)
            {
                (_places.Encoding, _places.TextureSize) = (_encoding, _textureSize);
            }

            _r.Section("モデル情報");
            _model.Name = Text();
            _model.NameEnglish = Placed(_places?.Names);
            _model.Comment = Text();
            _model.CommentEnglish = Placed(_places?.Names);
        }

        private string Text()
        {
            var length = _r.I32();
            return _encoding.GetString(_r.Bytes(length));
        }

        /// <summary>A text whose place is wanted.</summary>
        private string Placed(List<PmxPlace>? places)
        {
            var start = _r.Position;
            var text = Text();
            places?.Add(new PmxPlace(start, _r.Position - start));
            return text;
        }

        /// <summary>Signed index; -1 means none.</summary>
        private int Index(int size) => size switch
        {
            1 => (sbyte)_r.U8(),
            2 => (short)_r.U16(),
            _ => _r.I32(),
        };

        /// <summary>Vertex indices are unsigned when 1 or 2 bytes wide.</summary>
        private int VertexIndex() => _vertexSize switch
        {
            1 => _r.U8(),
            2 => _r.U16(),
            _ => _r.I32(),
        };

        private void ReadVertices()
        {
            _r.Section("頂点");

            // Position, normal, UV, additional UVs, weight type, one bone, edge scale.
            var count = _r.Count(32 + 16 * _addUvCount + 1 + _boneSize + 4);
            _model.Vertices = _r.Array(count, ReadVertex);
        }

        private Vertex ReadVertex()
        {
            var v = new Vertex { Position = _r.Vec3(), Normal = _r.Vec3(), Uv = _r.Vec2(), Bone1 = -1, Bone2 = -1, Bone3 = -1 };
            if (_addUvCount > 0) v.AddUv1 = _r.Vec4();
            if (_addUvCount > 1) v.AddUv2 = _r.Vec4();
            if (_addUvCount > 2) v.AddUv3 = _r.Vec4();
            if (_addUvCount > 3) v.AddUv4 = _r.Vec4();

            v.WeightType = (WeightType)_r.U8();
            switch (v.WeightType)
            {
                case WeightType.Bdef1:
                    v.Bone0 = Index(_boneSize);
                    v.Weight0 = 1;
                    break;
                case WeightType.Bdef2 or WeightType.Sdef:
                    v.Bone0 = Index(_boneSize);
                    v.Bone1 = Index(_boneSize);
                    v.Weight0 = _r.F32();
                    v.Weight1 = 1 - v.Weight0;
                    if (v.WeightType == WeightType.Sdef)
                    {
                        v.SdefC = _r.Vec3();
                        v.SdefR0 = _r.Vec3();
                        v.SdefR1 = _r.Vec3();
                    }

                    break;
                case WeightType.Bdef4 or WeightType.Qdef:
                    v.Bone0 = Index(_boneSize);
                    v.Bone1 = Index(_boneSize);
                    v.Bone2 = Index(_boneSize);
                    v.Bone3 = Index(_boneSize);
                    v.Weight0 = _r.F32();
                    v.Weight1 = _r.F32();
                    v.Weight2 = _r.F32();
                    v.Weight3 = _r.F32();
                    break;
                default:
                    throw _r.Error($"ウェイトの種類 {(byte)v.WeightType} は不明です");
            }

            v.EdgeScale = _r.F32();
            return v;
        }

        private void ReadIndices()
        {
            _r.Section("面の頂点番号");
            var count = _r.Count(_vertexSize);
            if (count % 3 != 0)
            {
                throw _r.Error($"番号の数 {count} が3の倍数ではありません");
            }

            _model.Indices = _r.Array(count, () =>
            {
                var index = VertexIndex();
                return (uint)index < (uint)_model.Vertices.Length ? index : throw _r.Error($"頂点番号 {index} が範囲外です");
            });
        }

        private void ReadTextures()
        {
            _r.Section("テクスチャ名");
            var start = _r.Position;
            _model.Textures = _r.Array(_r.Count(4), Text);
            _places?.Textures = new PmxPlace(start, _r.Position - start);
        }

        private void ReadMaterials()
        {
            _r.Section("材質");
            var start = 0;

            // Two names, 65 bytes of colours and flags, two indices, sphere and toon bytes, memo, face count.
            _model.Materials = _r.Array(_r.Count(4 + 4 + 65 + 2 * _textureSize + 3 + 4 + 4), () =>
            {
                var m = new Material
                {
                    Name = Text(),
                    NameEnglish = Text(),
                    Diffuse = _r.Vec4(),
                    Specular = _r.Vec3(),
                    SpecularPower = _r.F32(),
                    Ambient = _r.Vec3(),
                    Flags = (MaterialFlags)_r.U8(),
                    EdgeColor = _r.Vec4(),
                    EdgeSize = _r.F32(),
                    TextureIndex = Index(_textureSize),
                    SphereIndex = Index(_textureSize),
                };
                var sphere = _r.U8();
                m.SphereMode = sphere <= 3 ? (SphereMode)sphere : throw _r.Error($"スフィアの種類 {sphere} は不明です");
                var toon = _r.Position;
                var shared = _r.U8();
                m.SharedToon = shared != 0;
                m.ToonIndex = m.SharedToon ? _r.U8() : Index(_textureSize);
                _places?.Toons.Add(new PmxPlace(toon, _r.Position - toon));
                m.Memo = Text();
                m.IndexStart = start;
                m.IndexCount = _r.I32();
                if (m.IndexCount < 0 || m.IndexCount % 3 != 0 || m.IndexCount > _model.Indices.Length - start)
                {
                    throw _r.Error($"面の数 {m.IndexCount} が不正です");
                }

                start += m.IndexCount;
                return m;
            });

            if (start < _model.Indices.Length)
            {
                _model.Warnings.Add($"どの材質にも使われない面があります（番号 {_model.Indices.Length - start} 個）。");
            }
        }

        private void ReadBones()
        {
            _r.Section("ボーン");

            // Two names, position, parent, layer, flags and a tail index.
            _model.Bones = _r.Array(_r.Count(4 + 4 + 12 + _boneSize + 4 + 2 + _boneSize), ReadBone);
            _model.IkOrder = [.. Enumerable.Range(0, _model.Bones.Length).Where(i => _model.Bones[i].Ik is not null)];
        }

        private Bone ReadBone()
        {
            var b = new Bone
            {
                Name = Text(),
                NameEnglish = Placed(_places?.Bones),
                Position = _r.Vec3(),
                Parent = Index(_boneSize),
                Layer = _r.I32(),
                Flags = (BoneFlags)_r.U16(),
            };

            if (b.Flags.HasFlag(BoneFlags.TailIsBone)) b.TailBone = Index(_boneSize);
            else b.TailOffset = _r.Vec3();

            if ((b.Flags & (BoneFlags.AppendRotation | BoneFlags.AppendTranslation)) != 0)
            {
                b.AppendParent = Index(_boneSize);
                b.AppendRate = _r.F32();
            }

            if (b.Flags.HasFlag(BoneFlags.FixedAxis)) b.FixedAxis = _r.Vec3();
            if (b.Flags.HasFlag(BoneFlags.LocalAxis))
            {
                b.LocalAxisX = _r.Vec3();
                b.LocalAxisZ = _r.Vec3();
            }

            if (b.Flags.HasFlag(BoneFlags.ExternalParent)) b.ExternalParentKey = _r.I32();
            if (b.Flags.HasFlag(BoneFlags.Ik)) b.Ik = ReadIk();
            return b;
        }

        private IkData ReadIk()
        {
            var ik = new IkData { Target = Index(_boneSize), LoopCount = _r.I32(), LimitAngle = _r.F32() };
            var links = new IkLink[_r.Count(_boneSize + 1)];
            for (var i = 0; i < links.Length; i++)
            {
                var bone = Index(_boneSize);
                var limited = _r.U8() != 0;
                links[i] = limited ? new IkLink(bone, true, _r.Vec3(), _r.Vec3()) : new IkLink(bone, false, default, default);
            }

            ik.Links = links;
            return ik;
        }

        private void ReadMorphs()
        {
            _r.Section("モーフ");
            _model.Morphs = _r.Array(_r.Count(4 + 4 + 1 + 1 + 4), ReadMorph);
        }

        private Morph ReadMorph()
        {
            var morph = new Morph { Name = Text(), NameEnglish = Placed(_places?.Morphs), Panel = _r.U8() };
            var type = _r.U8();
            if (type > (byte)MorphType.Impulse)
            {
                throw _r.Error($"モーフの種類 {type} は不明です");
            }

            morph.Type = (MorphType)type;
            var offsets = _r.I32();

            // Offsets are read without touching _r.Item, so errors name the morph.
            T[] Offsets<T>(int size, Func<T> read)
            {
                var items = new T[_r.Check(offsets, size)];
                for (var i = 0; i < items.Length; i++)
                {
                    items[i] = read();
                }

                return items;
            }

            switch (morph.Type)
            {
                case MorphType.Group or MorphType.Flip:
                    morph.Groups = Offsets(_morphSize + 4, () => new GroupOffset(Index(_morphSize), _r.F32()));
                    break;
                case MorphType.Vertex:
                    morph.Vertices = Offsets(_vertexSize + 12, () => new VertexOffset(VertexIndex(), _r.Vec3()));
                    break;
                case MorphType.Bone:
                    morph.Bones = Offsets(_boneSize + 28, () =>
                    {
                        var bone = Index(_boneSize);
                        var translation = _r.Vec3();
                        var q = _r.Vec4();
                        return new BoneOffset(bone, translation, new Quaternion(q.X, q.Y, q.Z, q.W));
                    });
                    break;
                case >= MorphType.Uv and <= MorphType.Uv4:
                    morph.Uvs = Offsets(_vertexSize + 16, () => new UvOffset(VertexIndex(), _r.Vec4()));
                    break;
                case MorphType.Material:
                    morph.Materials = Offsets(_materialSize + 1 + 28 * 4, () => new MaterialOffset(
                        Index(_materialSize), _r.U8(), _r.Vec4(), _r.Vec3(), _r.F32(), _r.Vec3(),
                        _r.Vec4(), _r.F32(), _r.Vec4(), _r.Vec4(), _r.Vec4()));
                    break;
                default:
                    morph.Impulses = Offsets(_rigidSize + 25, () => new ImpulseOffset(Index(_rigidSize), _r.U8() != 0, _r.Vec3(), _r.Vec3()));
                    break;
            }

            return morph;
        }

        private void ReadDisplayFrames()
        {
            _r.Section("表示枠");
            _model.DisplayFrames = _r.Array(_r.Count(4 + 4 + 1 + 4), () =>
            {
                var name = Text();
                var nameEnglish = Placed(_places?.Frames);
                var special = _r.U8() != 0;
                var elements = new DisplayElement[_r.Count(1 + Math.Min(_boneSize, _morphSize))];
                for (var i = 0; i < elements.Length; i++)
                {
                    var isMorph = _r.U8() != 0;
                    elements[i] = new DisplayElement(isMorph, Index(isMorph ? _morphSize : _boneSize));
                }

                return new DisplayFrame(name, nameEnglish, special, elements);
            });
        }

        private void ReadRigidBodies()
        {
            _r.Section("剛体");
            _model.RigidBodies = _r.Array(_r.Count(4 + 4 + _boneSize + 1 + 2 + 1 + 14 * 4 + 1), () =>
                new RigidBody(
                    Text(), Text(), Index(_boneSize), _r.U8(), _r.U16(), _r.U8(), _r.Vec3(), _r.Vec3(), _r.Vec3(),
                    _r.F32(), _r.F32(), _r.F32(), _r.F32(), _r.F32(), _r.U8()));
        }

        private void ReadJoints()
        {
            _r.Section("ジョイント");
            _model.Joints = _r.Array(_r.Count(4 + 4 + 1 + 2 * _rigidSize + 24 * 4), () =>
                new Joint(
                    Text(), Text(), _r.U8(), Index(_rigidSize), Index(_rigidSize), _r.Vec3(), _r.Vec3(),
                    _r.Vec3(), _r.Vec3(), _r.Vec3(), _r.Vec3(), _r.Vec3(), _r.Vec3()));
        }

        private void ReadEnd()
        {
            if (_version > 2.0f)
            {
                _r.Section("軟体");

                // Soft bodies are the last section, so skipping them needs no parsing.
                var count = _r.I32();
                if (count < 0)
                {
                    throw _r.Error($"件数 {count} が不正です");
                }

                if (count > 0)
                {
                    _model.Warnings.Add($"PMX 2.1の軟体 {count} 件は読み飛ばしました。");
                    return;
                }
            }

            if (_r.Remaining > 0)
            {
                _model.Warnings.Add($"ファイルの末尾に読まないデータが {_r.Remaining} バイトあります。");
            }
        }
    }
}

/// <summary>Some bytes of a file.</summary>
internal readonly record struct PmxPlace(int Start, int Length);

/// <summary>Where in a PMX the things are that can be changed. The names are the English ones, each with its length before it.</summary>
internal sealed class PmxPlaces
{
    public Encoding Encoding { get; set; } = Encoding.Unicode;

    /// <summary>How many bytes the numbers of textures have.</summary>
    public int TextureSize { get; set; }

    /// <summary>That of the model, then its comment.</summary>
    public List<PmxPlace> Names { get; } = [];

    /// <summary>All of them, with how many there are.</summary>
    public PmxPlace Textures { get; set; }

    /// <summary>Of each material: the byte that says whether its toon is a shared one, and the number.</summary>
    public List<PmxPlace> Toons { get; } = [];

    public List<PmxPlace> Bones { get; } = [];

    public List<PmxPlace> Morphs { get; } = [];

    public List<PmxPlace> Frames { get; } = [];
}
