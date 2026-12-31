using System.Numerics;

namespace FacetStage.Formats;

/// <summary>Reads PMD and converts its bones, materials and morphs to the PMX-like <see cref="ModelData"/>.</summary>
public static class PmdReader
{
    internal const int NameSize = 20, CommentSize = 256, FrameNameSize = 50, ToonNameSize = 100, BoneSize = NameSize + 19, BodySize = 83, JointSize = 124;
    private const int NoIndex = 0xFFFF;

    public static ModelData Read(Stream stream) => new Parser(stream, null).Read();

    /// <param name="places">Gets where in the file things are.</param>
    internal static ModelData Read(Stream stream, PmdPlaces places) => new Parser(stream, places).Read();

    private sealed class Parser
    {
        private readonly ByteReader _r;
        private readonly ModelData _model = new() { Format = ModelFormat.Pmd };
        private readonly TextureSpec _textures = new();
        private readonly List<DisplayFrame> _frames = [];

        private readonly PmdPlaces? _places;

        public Parser(Stream stream, PmdPlaces? places) => (_r, _places) = (new ByteReader(stream, "PMD"), places);

        public ModelData Read()
        {
            ReadHeader();
            ReadVertices();
            ReadIndices();
            var toons = ReadMaterials();
            ReadBones();
            ReadIks();
            ReadSkins();
            ReadDisplayFrames();
            ReadExtensions();
            ApplyToons(toons);
            _model.Textures = _textures.Names;
            _model.DisplayFrames = [.. _frames];
            PmxReferences.Repair(_model);
            return _model;
        }

        private string Name(int size = NameSize) => NameInFile(size);

        private Cp932Text NameInFile(int size = NameSize) => Cp932Text.OfField(_r.Bytes(size));

        private static int OrNone(int index) => index == NoIndex ? -1 : index;

        private void ReadHeader()
        {
            if (!_r.Bytes(3).SequenceEqual("Pmd"u8))
            {
                throw _r.Error("PMDファイルではありません");
            }

            var version = _r.F32();
            if (version != 1.0f)
            {
                throw _r.Error($"対応していないバージョン {version} です");
            }

            _places?.Name = _r.Position;
            _model.Name = Name();
            _model.Comment = Name(CommentSize);
        }

        private void ReadVertices()
        {
            _r.Section("頂点");
            _model.Vertices = _r.Array(_r.Count(38), () =>
            {
                var v = new Vertex
                {
                    Position = _r.Vec3(),
                    Normal = _r.Vec3(),
                    Uv = _r.Vec2(),
                    WeightType = WeightType.Bdef2,
                    Bone0 = OrNone(_r.U16()),
                    Bone1 = OrNone(_r.U16()),
                    Bone2 = -1,
                    Bone3 = -1,
                };
                v.Weight0 = Math.Min((int)_r.U8(), 100) / 100f;
                v.Weight1 = 1 - v.Weight0;
                v.EdgeScale = _r.U8() == 0 ? 1 : 0; // the file's flag is "outline off"
                return v;
            });
        }

        private void ReadIndices()
        {
            _r.Section("面の頂点番号");
            var count = _r.Count(2);
            if (count % 3 != 0)
            {
                throw _r.Error($"番号の数 {count} が3の倍数ではありません");
            }

            _model.Indices = _r.Array(count, () =>
            {
                int index = _r.U16();
                return index < _model.Vertices.Length ? index : throw _r.Error($"頂点番号 {index} が範囲外です");
            });
        }

        /// <summary>Returns each material's index into the toon list, which only comes at the end of the file.</summary>
        private int[] ReadMaterials()
        {
            _r.Section("材質");
            var count = _r.Count(70);
            var toons = new int[count];
            var start = 0;
            _model.Materials = new Material[count];
            for (var i = 0; i < count; i++)
            {
                _r.Item = i;

                // PMD has no material names.
                var m = new Material
                {
                    Name = $"材質{i + 1}",
                    Diffuse = _r.Vec4(),
                    SpecularPower = _r.F32(),
                    Specular = _r.Vec3(),
                    Ambient = _r.Vec3(),
                };
                m.PmdToon = _r.U8();
                toons[i] = m.PmdToon;
                m.PmdEdgeByte = _r.U8();

                // As in MMD's pictures of look_materials: all receive self shadows and lie on the ground, with or without the edge byte; only 0.98 throws no self shadow.
                // Both sides for alpha < 1 follows the usual PMD to PMX conversion.
                m.Flags = MaterialFlags.GroundShadow | MaterialFlags.SelfShadow
                    | (m.Diffuse.W != Material.ThrowsNoSelfShadow ? MaterialFlags.SelfShadowMap : 0)
                    | (m.PmdEdgeByte != 0 ? MaterialFlags.Edge : 0)
                    | (m.Diffuse.W < 1 ? MaterialFlags.DoubleSided : 0);

                m.IndexStart = start;
                m.IndexCount = _r.I32();
                if (m.IndexCount < 0 || m.IndexCount % 3 != 0 || m.IndexCount > _model.Indices.Length - start)
                {
                    throw _r.Error($"面の数 {m.IndexCount} が不正です");
                }

                start += m.IndexCount;
                _textures.Apply(m, Name());
                _model.Materials[i] = m;
            }

            if (start < _model.Indices.Length)
            {
                _model.Warnings.Add($"どの材質にも使われない面があります（番号 {_model.Indices.Length - start} 個）。");
            }

            return toons;
        }

        private void ReadBones()
        {
            _r.Section("ボーン");
            var count = _r.Check(_r.U16(), BoneSize);
            _places?.Bones = _r.Position;
            var raw = _r.Array(count, () => (
                Name: NameInFile(),
                Parent: OrNone(_r.U16()),
                Tail: (int)_r.U16(),
                Type: _r.U8(),
                IkParent: (int)_r.U16(),
                Position: _r.Vec3()));

            _model.Bones = new Bone[count];
            for (var i = 0; i < count; i++)
            {
                var source = raw[i];
                var bone = new Bone
                {
                    NameInFile = source.Name,
                    Parent = source.Parent,
                    Position = source.Position,
                    Flags = BoneFlags.Rotatable | BoneFlags.Visible | BoneFlags.Operable,
                    PmdKind = source.Type,
                };

                // Types: 0 rotate, 1 rotate and move, 2 IK, 3 unknown, 4 under IK, 5 under rotation,
                // 6 IK target, 7 hidden, 8 twist, 9 rotation link.
                switch (source.Type)
                {
                    case 1 or 2:
                        bone.Flags |= BoneFlags.Movable;
                        break;
                    case 5: // follows the whole rotation of the bone in the IK parent field
                        bone.Flags |= BoneFlags.AppendRotation;
                        bone.AppendParent = source.IkParent;
                        bone.AppendRate = 1;
                        break;
                    case 6 or 7:
                        bone.Flags &= ~(BoneFlags.Visible | BoneFlags.Operable);
                        break;
                    case 8 when source.Tail > 0 && source.Tail < count:
                        var axis = raw[source.Tail].Position - source.Position;
                        if (axis != Vector3.Zero)
                        {
                            bone.Flags |= BoneFlags.FixedAxis;
                            bone.FixedAxis = Vector3.Normalize(axis);
                        }

                        break;
                    case 9: // the tail field names the source, the IK parent field is the rate in percent
                        bone.Flags |= BoneFlags.AppendRotation;
                        bone.Flags &= ~(BoneFlags.Visible | BoneFlags.Operable);
                        bone.AppendParent = source.Tail;
                        bone.AppendRate = (short)source.IkParent / 100f;
                        break;
                }

                // A tail of 0 means "none"; type 9 uses the field for something else.
                if (source.Type != 9 && source.Tail != 0 && source.Tail != NoIndex)
                {
                    bone.Flags |= BoneFlags.TailIsBone;
                    bone.TailBone = source.Tail;
                }

                _model.Bones[i] = bone;
            }
        }

        private void ReadIks()
        {
            _r.Section("IK");
            var count = _r.Check(_r.U16(), 11);
            var order = new List<int>();
            var bad = 0;
            for (var i = 0; i < count; i++)
            {
                _r.Item = i;
                int bone = _r.U16();
                int target = _r.U16();
                int linkCount = _r.U8();
                var ik = new IkData { Target = target, LoopCount = _r.U16() };

                // PMD stores a quarter of the angle that PMX calls the limit per step.
                ik.LimitAngle = _r.F32() * 4;
                var links = new IkLink[_r.Check(linkCount, 2)];
                for (var j = 0; j < links.Length; j++)
                {
                    // MMD also restricts the knees (bones named "ひざ") of a PMD; that is left to the pose stage.
                    links[j] = new IkLink(_r.U16(), false, default, default);
                }

                ik.Links = links;
                if (bone >= _model.Bones.Length)
                {
                    // Like the other references that lead nowhere, see PmxReferences.
                    bad++;
                    continue;
                }

                if (_model.Bones[bone].Ik is null)
                {
                    order.Add(bone);
                }
                else
                {
                    _model.Warnings.Add($"ボーン「{_model.Bones[bone].Name}」にIKが複数あります。後のものを使います。");
                }

                _model.Bones[bone].Ik = ik;
                _model.Bones[bone].Flags |= BoneFlags.Ik;
            }

            if (bad > 0)
            {
                _model.Warnings.Add($"範囲外のボーンにあるIKが {bad} 個あり、無視しました。");
            }

            _model.IkOrder = [.. order];
        }

        private void ReadSkins()
        {
            _r.Section("表情");
            var count = _r.Check(_r.U16(), NameSize + 5);
            var morphs = new Morph[count];
            var baseVertices = Array.Empty<int>();
            var hasBase = false;
            for (var i = 0; i < count; i++)
            {
                _r.Item = i;
                _places?.Morphs.Add(_r.Position);
                var name = NameInFile();
                var size = _r.Count(16);
                var panel = _r.U8();
                var offsets = new VertexOffset[size];
                for (var j = 0; j < size; j++)
                {
                    offsets[j] = new VertexOffset(_r.I32(), _r.Vec3());
                }

                if (panel == 0)
                {
                    // "base" lists model vertices with their rest positions; the others index into it.
                    baseVertices = [.. offsets.Select(o => o.Vertex)];
                    hasBase = true;
                    offsets = [];
                }
                else
                {
                    if (!hasBase)
                    {
                        throw _r.Error("base の表情が先にありません");
                    }

                    for (var j = 0; j < size; j++)
                    {
                        var index = offsets[j].Vertex;
                        offsets[j] = (uint)index < (uint)baseVertices.Length
                            ? offsets[j] with { Vertex = baseVertices[index] }
                            : throw _r.Error($"base の中の番号 {index} が範囲外です");
                    }
                }

                morphs[i] = new Morph { NameInFile = name, Panel = panel, Type = MorphType.Vertex, Vertices = offsets };
            }

            _model.Morphs = morphs;
        }

        private void ReadDisplayFrames()
        {
            _r.Section("表情の表示枠");
            var expressions = _r.Array(_r.Check(_r.U8(), 2), () => new DisplayElement(true, _r.U16()));

            _r.Section("ボーンの表示枠名");
            var frames = _r.Check(_r.U8(), FrameNameSize);
            _places?.Frames = _r.Position;
            var names = _r.Array(frames, () => Name(FrameNameSize).TrimEnd('\n'));

            _r.Section("ボーンの表示枠");
            var members = names.Select(_ => new List<DisplayElement>()).ToArray();
            var count = _r.Count(3);
            var bad = 0;
            for (var i = 0; i < count; i++)
            {
                _r.Item = i;
                int bone = _r.U16();
                int frame = _r.U8(); // 1-based
                if (frame >= 1 && frame <= names.Length)
                {
                    members[frame - 1].Add(new DisplayElement(false, bone));
                }
                else
                {
                    bad++;
                }
            }

            if (bad > 0)
            {
                _model.Warnings.Add($"範囲外の表示枠を指す項目が {bad} 個あり、無視しました。");
            }

            // PMX has two fixed frames: the root bone and the expressions.
            DisplayElement[] root = _model.Bones.Length > 0 ? [new DisplayElement(false, 0)] : [];
            _frames.Add(new DisplayFrame("Root", "Root", true, root));
            _frames.Add(new DisplayFrame("表情", "Exp", true, expressions));
            _frames.AddRange(names.Select((name, i) => new DisplayFrame(name, "", false, [.. members[i]])));
        }

        /// <summary>Sections added by later versions of MMD. The file may end before any of them.</summary>
        private void ReadExtensions()
        {
            _model.ToonFiles = [.. Enumerable.Range(1, 10).Select(i => ModelToons.NameOf(i - 1))];
            if (_r.Remaining == 0)
            {
                return;
            }

            _places?.English = _r.Position;
            ReadEnglish();
            if (_r.Remaining == 0)
            {
                return;
            }

            _r.Section("トゥーン名");
            _places?.Toons = _r.Position;
            _model.ToonFiles = _r.Array(10, () => Name(ToonNameSize));
            if (_r.Remaining == 0)
            {
                return;
            }

            ReadPhysics();
            if (_r.Remaining > 0)
            {
                _model.Warnings.Add($"ファイルの末尾に読まないデータが {_r.Remaining} バイトあります。");
            }
        }

        private void ReadEnglish()
        {
            _r.Section("英語名");
            if (_r.U8() == 0)
            {
                return;
            }

            _model.HasEnglish = true;
            _model.NameEnglish = Name();
            _model.CommentEnglish = Name(CommentSize);
            foreach (var bone in _model.Bones)
            {
                bone.NameEnglish = Name();
            }

            // "base" has no English name.
            foreach (var morph in _model.Morphs.Where(m => m.Panel != 0))
            {
                morph.NameEnglish = Name();
            }

            for (var i = 2; i < _frames.Count; i++)
            {
                _frames[i] = _frames[i] with { NameEnglish = Name(FrameNameSize).TrimEnd('\n') };
            }
        }

        private void ReadPhysics()
        {
            _r.Section("剛体");
            _model.RigidBodies = _r.Array(_r.Count(BodySize), () =>
            {
                var name = Name();
                var bone = OrNone(_r.U16());
                var group = _r.U8();
                var mask = _r.U16();
                var shape = _r.U8();
                var size = _r.Vec3();

                // PMD positions are relative to the bone (the first bone when there is none).
                var anchor = bone >= 0 && bone < _model.Bones.Length ? bone : 0;
                var position = _r.Vec3() + (_model.Bones.Length > 0 ? _model.Bones[anchor].Position : default);
                return new RigidBody(
                    name, "", bone, group, mask, shape, size, position, _r.Vec3(),
                    _r.F32(), _r.F32(), _r.F32(), _r.F32(), _r.F32(), _r.U8());
            });

            _r.Section("ジョイント");
            _model.Joints = _r.Array(_r.Count(JointSize), () => new Joint(
                Name(), "", 0, _r.I32(), _r.I32(), _r.Vec3(), _r.Vec3(),
                _r.Vec3(), _r.Vec3(), _r.Vec3(), _r.Vec3(), _r.Vec3(), _r.Vec3()));
        }

        /// <summary>
        /// The names toon01.bmp to toon10.bmp stand for MMD's shared toons (<see cref="ModelLoader"/> prefers a
        /// file of that name next to the model); any other name is a texture of the model. 0xFF is no toon.
        /// </summary>
        private void ApplyToons(int[] toons)
        {
            for (var i = 0; i < toons.Length; i++)
            {
                if (toons[i] >= _model.ToonFiles.Length)
                {
                    continue;
                }

                var name = _model.ToonFiles[toons[i]];
                var shared = ModelToons.SharedOf(name);
                var material = _model.Materials[i];
                material.SharedToon = shared >= 0;
                material.ToonIndex = shared >= 0 ? shared : name.Length > 0 ? _textures.Add(name) : -1;
            }
        }
    }
}

/// <summary>Where in a PMD the things are that can be changed. -1 for a part that the file does not have: then it ends before it.</summary>
internal sealed class PmdPlaces
{
    /// <summary>The name of the model; the comment is behind it.</summary>
    public int Name { get; set; }

    public int Bones { get; set; }

    public List<int> Morphs { get; } = [];

    public int Frames { get; set; }

    /// <summary>The byte that says whether there are English names.</summary>
    public int English { get; set; } = -1;

    public int Toons { get; set; } = -1;
}
