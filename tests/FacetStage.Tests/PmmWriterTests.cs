using System.Numerics;
using FacetStage.Formats;
using FacetStage.Motions;
using PmmWriter = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The writer of the test projects, against projects that MMD itself saved.</summary>
public sealed class PmmWriterTests
{
    private static string Recording => Path.Combine(TestPaths.Require("check:"), "..", "MMD_記録用");

    private static string Pmm(string name)
    {
        var path = Path.Combine(Recording, "UserFile", name + ".pmm");
        Assert.SkipUnless(File.Exists(path), $"MMDで保存した {name}.pmm がありません。");
        return Path.GetFullPath(path);
    }

    private static ProjectModel Model(string path, int? number = null) => new(ModelInfo.Load(path), path) { Number = number };

    private static Project CheckCamera(float distance, Vector3 position, Vector3 angle, int viewAngle, bool ownLight)
    {
        var project = new Project { Camera = { new CameraKey(0, distance, position, angle) { ViewAngle = viewAngle, Selected = true } } };
        project.Light.Add(ownLight
            ? new LightKey(0, new Vector3(0.7f, 0.6f, 0.5f), new Vector3(0.6f, -0.7f, -0.4f)) { Selected = true }
            : Project.FirstLight with { Selected = true });
        return project;
    }

    /// <summary>Byte for byte, so MMD opens what is written here as it opens its own files.</summary>
    [Theory]
    [InlineData("scene1")]
    [InlineData("check_luka")]
    [InlineData("check_ia")]
    [InlineData("check_stage")]
    [InlineData("scene2_nosky")]
    [InlineData("scene3")]
    public void SameAsMmdSaves(string name)
    {
        var pmm = Pmm(name);
        var folder = Path.GetFullPath(Recording);
        string Bundled(string file) => Path.Combine(folder, @"UserFile\Model", file);
        string Ray(string file) => Path.Combine(folder, "ray-mmd", file);
        var ia = name is "check_ia" or "scene3" ? Path.Combine(TestPaths.Require("ia:"), "IA.pmx") : "";
        var project = name is "check_ia" or "check_stage"
            ? CheckCamera(-60, new Vector3(0, 9, 2), new Vector3(BitConverter.Int32BitsToSingle(unchecked((int)0xBE860A92)), BitConverter.Int32BitsToSingle(0x3F060A92), 0), 35, true)
            : new Project();
        switch (name)
        {
            case "scene1" or "check_stage":
                project.Models.Add(Model(Bundled("初音ミク.pmd")));
                break;
            case "check_luka":
                project.Models.Add(Model(Bundled("巡音ルカ.pmd")));
                break;
            case "check_ia":
                project.Models.Add(Model(ia));
                break;
            case "scene2_nosky":
                project.Models.Add(Model(Bundled("初音ミク.pmd")));
                project.Models.Add(Model(Ray("ray_controller.pmx"), number: 2));
                break;
            default:
                project.Models.AddRange([Model(ia), Model(Ray(@"Skybox\Time of day\Time of day.pmx")), Model(Ray(@"Lighting\PointLight.pmx")), Model(Ray("ray_controller.pmx"))]);
                // Loaded from a VMD whose curves are missing for Z and rotation, which shows the order of the four.
                project.Models[2].Bone("Position", new BoneKey(0, new Vector3(-8, 14, -8), Quaternion.Identity) { Z = default, R = default, Selected = true });
                break;
        }

        if (name == "check_stage")
        {
            project.Accessories.Add(new ProjectAccessory(Path.Combine(folder, @"UserFile\Accessory\stage01.x")));
        }
        else if (name is "scene2_nosky" or "scene3")
        {
            project.Accessories.Add(new ProjectAccessory(Ray("ray.x")));
        }

        var (expected, actual) = (File.ReadAllBytes(pmm), PmmWriter.Write(project));

        Assert.Equal(expected.Length, actual.Length);
        var padded = PmmWriter.Write(project, 0xCC);
        var different = Enumerable.Range(0, actual.Length).Where(i => expected[i] != actual[i] && actual[i] == padded[i]);
        Assert.Empty(different.Select(i => $"{i}: {expected[i]} {actual[i]}"));
    }
}
