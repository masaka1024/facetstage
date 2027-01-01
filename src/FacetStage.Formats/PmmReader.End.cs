using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>The last part of a PMM, in which the versions differ most. What MMD added over the years stands at the very end.</summary>
public static partial class PmmReader
{
    private sealed partial class Parser
    {
        /// <summary>What every model has in the projects that MMD 9.32 saved.</summary>
        private const int UsualRange = 3;

        private static ImmutableArray<(int Model, int Range)> UsualRanges(PmmDocument document) => [.. document.Models.Select(m => (m.Number, UsualRange))];

        private PmmDocument ReadNewEnd(PmmDocument document, PmmCameraNow cameraNow, PmmKeyTable<PmmCameraKey> camera)
        {
            _r.Section("重力");
            document = document with { GravityNow = ReadGravityNow(), Gravity = One("重力", 34, ReadGravityKey) };
            _r.Section("セルフシャドウ");
            document = document with
            {
                Settings = document.Settings with { ShowsSelfShadow = Flag(), SelfShadowDistance = F32() },
                SelfShadow = One("セルフシャドウ", 18, ReadSelfShadowKey),
                Camera = camera.Follow(_ => "カメラ", _warnings)[0],
            };

            _r.Section("最後の設定");
            var settings = document.Settings with { EdgeColor = (_r.I32(), _r.I32(), _r.I32()), HasBlackBackground = Flag() };
            cameraNow = cameraNow with { Follow = BoneRef() };
            AddUnknown(PmmUnknown.Matrix, PmmUnknown.MatrixSize);
            AddUnknown(PmmUnknown.Flags, PmmUnknown.FlagsSize);
            settings = settings with { HasPhysicsFloor = Flag(), FramePosition = _r.I32() };
            settings = settings with
            {
                Ranges = !Has(1) ? UsualRanges(document)
                    : Flag() ? Many(document.Models.Length, 5, () => ((int)_r.U8(), _r.I32())) : null,
            };
            return document with { Settings = settings, CameraNow = cameraNow };
        }

        /// <summary>
        /// Version 0001. Each version of MMD wrote a little more, so the file may end after any of the steps. For what is missing
        /// the document already holds the start values.
        /// </summary>
        private PmmDocument ReadOldEnd(PmmDocument document, PmmCameraNow cameraNow, PmmKeyTable<PmmCameraKey> camera)
        {
            _r.Section("最後の設定");
            document = document with { Settings = document.Settings with { Ranges = UsualRanges(document) } };
            var models = document.Models.Length;
            var accessories = document.Accessories;
            Unexplained("モデルごとの旗", models);
            if (Has(accessories.Length))
            {
                var additive = Flags(accessories.Length);
                document = document with { Accessories = [.. accessories.Select((a, i) => a with { IsAdditive = additive[i] })] };
            }

            Unexplained("数と旗2つ", 6);
            if (Has(4 * models))
            {
                var edges = Many(models, 4, F32);
                document = document with { Models = [.. document.Models.Select((m, i) => m with { EdgeSize = edges[i] })] };
            }

            Unexplained("物理の種類の前の旗", 1);
            if (Has(1))
            {
                document = document with { Settings = document.Settings with { PhysicsMode = _r.U8() } };
            }

            if (Has(21))
            {
                document = document with { GravityNow = ReadGravityNow() };
                var now = document.GravityNow;
                document = document with { Gravity = [new PmmGravityKey(0, now.UsesNoise, now.Noise, now.Strength, now.Direction, false)] };
            }

            Unexplained("セルフシャドウの前の旗", 1);
            if (Has(5))
            {
                document = document with { Settings = document.Settings with { ShowsSelfShadow = Flag(), SelfShadowDistance = F32() } };
                // Until the keys below say otherwise.
                document = document with { SelfShadow = [document.SelfShadow[0] with { Distance = document.Settings.SelfShadowDistance }] };
            }

            if (Has(models))
            {
                var shadows = Flags(models);
                document = document with { Models = [.. document.Models.Select((m, i) => m with { HasSelfShadow = shadows[i] })] };
            }

            Unexplained("セルフシャドウのキーの前の旗", 1);
            if (Has(18 + 4))
            {
                document = document with { SelfShadow = One("セルフシャドウ", 18, ReadSelfShadowKey) };
                _r.Section("最後の設定");
            }

            Unexplained("カメラの追従の前（輪郭線の色らしい数を含む）", 16);
            var firstFollow = PmmBoneRef.None;
            (int Number, PmmBoneRef Bone)[] follow = [];
            if (Has(8 + 4))
            {
                firstFollow = BoneRef();
                follow = Counted(12, () => (_r.I32(), BoneRef()));
            }

            var places = new NumberIndex([.. follow.Select(f => f.Number)]);
            PmmBoneRef FollowOf(int number) => number == 0 ? firstFollow : places.Find(number) is >= 0 and var at ? follow[at].Bone : PmmBoneRef.None;

            if (Has(8))
            {
                cameraNow = cameraNow with { Follow = BoneRef() };
            }

            Unexplained("旗、行列、旗4つ", 1 + 64 + 4);
            return document with
            {
                Camera = camera.Follow(_ => "カメラ", _warnings, (number, key) => key with { Follow = FollowOf(number) })[0],
                CameraNow = cameraNow,
            };
        }

        /// <summary>Whether the old file still contains this. If it ends within it, the rest is kept but not used.</summary>
        private bool Has(int size)
        {
            if (!_hasEnded && _r.Remaining < size)
            {
                _hasEnded = true;
                _notes.Add("古い版のMMDで保存したPMMなので、設定の一部が入っていません。MMDの初期値にします。");
                if (_r.Remaining > 0)
                {
                    AddUnknown("途中で終わった設定", _r.Remaining);
                }
            }

            return !_hasEnded;
        }

        private void Unexplained(string where, int size)
        {
            if (Has(size) && size > 0)
            {
                AddUnknown($"最後の設定: {where}", size);
            }
        }

        private PmmGravityNow ReadGravityNow() => new(F32(), _r.I32(), Vec3(), Flag());

        private PmmGravityKey ReadGravityKey(int frame)
        {
            var (usesNoise, noise, strength) = (Flag(), _r.I32(), F32());
            return new PmmGravityKey(frame, usesNoise, noise, strength, Vec3(), Flag());
        }

        private PmmSelfShadowKey ReadSelfShadowKey(int frame) => new(frame, _r.U8(), F32(), Flag());
    }
}
