using System.Numerics;
using System.Text.Json;

namespace FacetStage.Tests;

/// <summary>
/// IA with ray-mmd: scene 3 with skin, hair, metal, cloth, a moving sky and a point light, and check_ray_mat with materials that
/// scene 3 does not have, seen from nearby with outlines and reflections.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class Scene3Tests(GpuFixture gpu)
{
    private readonly RaySceneChecks _checks = new(gpu);

    [Fact]
    public void Scene3_WithinLimits() => _checks.CheckPicture("scene3", _checks.MaskOfModels("scene3"), 70_000);

    [Fact]
    public void CheckRayMat_WithinLimits() => _checks.CheckPicture("check_ray_mat", _checks.MaskOfModels("check_ray_mat"), 180_000);

    [Fact]
    public void Scene3_NoWarnings() => _checks.CheckNoWarnings("scene3");

    [Fact]
    public void CheckRayMat_NoWarnings() => _checks.CheckNoWarnings("check_ray_mat");

    [Theory]
    [InlineData("scene3")]
    [InlineData("check_ray_mat")]
    public void Scene3_NoNaNInAnyTarget(string name) => _checks.CheckNumbers(name);

    /// <summary>
    /// The clouds of the sky move with the time since the program was started, which was some minutes in the recording and is 0
    /// here. They are in all targets the sky is in, and in the light that comes from it.
    /// </summary>
    [Fact]
    public void Scene3_TargetsAreThoseOfMmd() => _checks.CheckTargets("scene3", 3, pass => pass switch
    {
        "ray.fx/HDRTonemapping" => 0.012, // 0.97 %
        "standard.fx/Draw" => 0.01, // 0.79 %: the target the sky was drawn to
        "ray.fx/ShadingTransparent" => 0.008, // 0.63 %
        "Time of lighting.fx/GenDiffuseMap" => 0.001, // 0.074 %
        _ => RaySceneChecks.LimitOf(pass, 0.0008), // 0.060 %, in the materials
    });

    /// <summary>
    /// SSSSBlurX: MMD marks the skin with a depth buffer that does not fit to its window. What Direct3D does then is not
    /// defined; in this recording it left a mark in some tiles, in scene 3 none.
    /// </summary>
    [Fact]
    public void CheckRayMat_TargetsAreThoseOfMmd() => _checks.CheckTargets("check_ray_mat", 2, pass => pass switch
    {
        "ray.fx/SSSSBlurX" => 0.009, // 0.82 %
        "ray.fx/HDRTonemapping" => 0.001, // 0.076 %
        _ => RaySceneChecks.LimitOf(pass, 0.0008), // 0.070 %, in the materials
    });

    /// <summary>The bone was moved in the scene; the light stands where it is.</summary>
    [Fact]
    public void Scene3_LightPositionMatchesMmd()
    {
        var state = RaySceneChecks.Load("scene3");
        using var pose = JsonDocument.Parse(File.ReadAllText(Path.Combine(RecordedTargets.FolderOf("scene3"), "pose.json")));
        var recorded = pose.RootElement.GetProperty("models").EnumerateArray()
            .Single(model => model.GetProperty("file").GetString()!.EndsWith("PointLight.pmx", StringComparison.Ordinal))
            .GetProperty("bones").EnumerateArray().Single(bone => bone.GetProperty("name").GetString() == "Position").GetProperty("world");
        var expected = new Vector3(recorded[12].GetSingle(), recorded[13].GetSingle(), recorded[14].GetSingle());

        var light = state.Objects.Single(item => Path.GetFileName(item.File) == "PointLight.pmx");
        var actual = light.BoneWorlds[Array.FindIndex(light.Model.Bones, bone => bone.Name == "Position")].Translation;

        Assert.InRange(Vector3.Distance(expected, actual), 0, 0.001f);
        Assert.InRange(Vector3.Distance(new Vector3(-8, 14, -8), actual), 0, 0.001f);
    }
}
