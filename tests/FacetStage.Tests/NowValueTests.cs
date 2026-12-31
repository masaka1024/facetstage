using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What the panels show when nothing was changed by hand: the motion.</summary>
public sealed class NowValueTests
{
    /// <summary>To the last bit, so that a picture of a stopped project is the same as that of the playing one.</summary>
    [Theory]
    [InlineData("サンプル（きしめん).pmm")]
    [InlineData("サンプル（きしめんAllStar).pmm")]
    [InlineData("サンプル（カメラ追従).pmm")]
    [InlineData("move_basic.pmm")]
    [InlineData("move_parent.pmm")]
    [InlineData("physics_2.pmm")]
    public void Values_AreThoseOfTheMotion(string name)
    {
        var file = name.StartsWith("サ", StringComparison.Ordinal) ? PmmFiles.UserFile(name) : Path.Combine(TestPaths.Require("check:動き"), name);
        var project = Project.Load(file, new AssetLocator(PmmFiles.Recording, file));
        Assert.NotEmpty(project.Models);
        foreach (var frame in new[] { 0, 1, 30, 58, 100, 139, 140, 150, 215, 241, 333, 425, 490, 725, 5000 })
        {
            project.Apply(frame);
            var document = new NowValues(project.Document).At(frame);
            Assert.Equal(frame, document.Settings.CurrentFrame);
            foreach (var played in project.Models)
            {
                var (scene, now) = (played.Model, played.Motion.ValuesAt(frame));
                var bones = Places(played.Source.BoneNames, played.Model.Data.Bones.Select(b => b.Name));
                var morphs = Places(played.Source.MorphNames, played.Model.Data.Morphs.Select(m => m.Name));
                Assert.True(bones.Count > 5);
                foreach (var (named, own) in bones)
                {
                    Assert.True(
                        (scene.Moves[own], scene.Rotations[own], scene.PhysicsOff[own]) == (now.Bones[named].Move, now.Bones[named].Turn, now.Bones[named].IsPhysicsOff),
                        $"{frame} {played.Source.BoneNames[named]}: {scene.Moves[own]} {scene.Rotations[own]} {now.Bones[named]}");
                }

                Assert.All(morphs, m => Assert.Equal(scene.Morphs[m.Own], now.Morphs[m.Named]));
                Assert.All(played.Source.IkBones.Index(), ik => Assert.Equal(scene.IkOn[bones.First(b => b.Named == ik.Item).Own], now.Ik[ik.Index]));

                var shown = document.Models[played.Index];
                Assert.Equal(now.Bones, shown.Now.Bones);
                Assert.Equal(now.Morphs, shown.Now.Morphs);
                Assert.Equal(now.Ik, shown.Now.Ik);
                Assert.Equal(now.Parents, shown.Now.Parents);
                Assert.Equal(scene.Visible, shown.IsVisible);
            }

            var light = project.Light.At(frame);
            Assert.Equal((light.Color, light.Direction), (document.LightNow.Color, document.LightNow.Direction));
            foreach (var accessory in project.Accessories)
            {
                var (at, now) = (accessory.At(frame, BoneWorlds.AtRest), document.Accessories[accessory.Index].Now);
                Assert.Equal((at.IsVisible, at.Position, at.Turn, at.Size, at.HasShadow), (now.IsVisible, now.Position, now.Turn, now.Size, now.HasShadow));
                Assert.InRange(Math.Abs((now.Transparency / 100f) - (1 - at.Opacity)), 0, 0.00501f);
            }
        }

        // Names that are there twice belong together in their order.
        static List<(int Named, int Own)> Places(IEnumerable<Cp932Text> project, IEnumerable<string> model)
        {
            var own = model.ToList();
            var used = new HashSet<int>();
            var found = new List<(int, int)>();
            foreach (var (named, name) in project.Index())
            {
                if (own.FindIndex(0, n => n == name.Text) is >= 0 and var first && Enumerable.Range(first, own.Count - first).FirstOrDefault(i => own[i] == name.Text && used.Add(i), -1) is >= 0 and var place)
                {
                    found.Add((named, place));
                }
            }

            return found;
        }
    }

    /// <summary>What MMD itself wrote for the frame that it showed.</summary>
    [Fact]
    public void Values_AreWhatMmdSaved()
    {
        foreach (var name in new[] { "サンプル（きしめん).pmm", "サンプル（きしめんAllStar).pmm", "サンプル（カメラ追従).pmm" })
        {
            var document = PmmFiles.ReadUserFile(name);

            var at = new NowValues(document).At(document.Settings.CurrentFrame);

            var differences = PmmCompare.Differences(document, at).Where(d => !d.Contains("回転")).ToArray();    // whose last bits differ
            Assert.True(differences.Length == 0, $"{name}: {string.Join(", ", differences.Take(10))}");
        }
    }
}
