using System.Numerics;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

internal static class SizeScenes
{
    private static readonly (string Name, int Width, int Height)[] Sizes =
        [("size_480", 854, 480), ("size_1080", 1920, 1080), ("size_4x3", 960, 720), ("size_tall", 720, 1280)];

    public static IEnumerable<TestProject> Create(Folders folders)
    {
        foreach (var (name, width, height) in Sizes)
        {
            var miku = Folders.Load(folders.Miku);
            miku.Bone("左腕", Turn(0, Vector3.UnitZ, 0), Turn(30, new Vector3(0, 1, 1), 60));
            var project = new Project { Width = width, Height = height, Models = { miku } };
            project.Camera.AddRange([Project.FirstCamera, new CameraKey(30, -30, new Vector3(0, 12, 0), new Vector3(Radians(-10), Radians(30), 0))]);
            yield return new TestProject(name, project, $"""
                付属の初音ミク。画面 {width}×{height}。フレーム 0～30。
                見る点: 輪郭線の太さと視野が、画面の高さでどう変わるか。
                """, Images: [0, 30]);
        }
    }
}
