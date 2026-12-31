using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// What a renderer gets of projects that nobody has edited: to the bit what it was at the end of stage 2 (commit 73e13de), whatever is built for editing. The numbers here are
/// hashes of all matrices and weights, the camera, the light and the shadow, not of pixels: these can differ with each graphics card and driver, and the other tests compare them with MMD.
/// <para>
/// When a test fails, something in playing has changed. If that was meant and the comparisons with MMD still pass, or if another version of .NET rounds in another way, the hashes
/// that the message names take the place of these.
/// </para>
/// </summary>
public sealed class UnchangedPoseTests
{
    [Theory]
    [InlineData("sample1", "4D22C0D368 DED7422049 A7A8282BA2 D716819168")]
    [InlineData("sample2", "1D746B60A1 8AF2B6DA4F FE9461AFCA 3061B23C6F")]
    [InlineData("sample3", "A90B8A7DE3 9E98F2914B A4E925248E 6D1BC60B69")]
    [InlineData("move_rig", "7EAE0391E3 E0A4D280A2 C858DCDCEA 1E11852CE8")]
    [InlineData("move_parent_swapped", "DF8C8FF047 C093F4ED9B 3C9C40B995 CEE6B744B9")]
    [InlineData("physics_2", "2490384F93 49963613EA 7C76961679 DE1BDEAC56")]
    [InlineData("physics_3", "61C7C4F305 1CB344197D 412B232598 E7F6B90687")]
    public void Poses_AreThoseOfStage2(string name, string expected)
    {
        var player = new ProjectPlayer(ProjectFiles.Load(name), clock: () => 0) { Size = (320, 180) };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        List<string> hashes = [];

        // A film with pictures between the frames, a stop between two, jumps while it stands, and a film from the middle.
        Part(Enumerable.Range(0, 40).Select(i => i * 0.5), playing: true);
        Part([20.3, 20.3], playing: false);
        Part([300, 300, 301, 5], playing: false);
        Part(Enumerable.Range(400, 40).Select(i => (double)i), playing: true);
        Assert.Equal(expected, string.Join(' ', hashes));

        void Part(IEnumerable<double> frames, bool playing)
        {
            foreach (var frame in frames)
            {
                var state = player.Evaluate(frame, playing);
                foreach (var item in state.Objects)
                {
                    Add(item.Pose.Skin);
                    Add(item.Pose.Weights);
                    Add([item.World]);
                    Add([item.Visible]);
                }

                Add([state.Camera.View, state.Camera.Projection]);
                Add([state.Light.Direction, state.Light.Color]);
                Add([state.Light.Length, state.ShadowDistance, (float)state.ShadowMode, state.Time, state.Elapsed]);
            }

            hashes.Add(Convert.ToHexString(hash.GetHashAndReset().AsSpan(0, 5)));
        }

        void Add<T>(ReadOnlySpan<T> values) where T : unmanaged => hash.AppendData(MemoryMarshal.AsBytes(values));
    }
}
