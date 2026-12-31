#nullable enable
namespace FacetStage.Physics;

/// <summary>What the user has switched for the picture and for playing that no project has a place for: it goes for all projects. Never changed: other options are another object.</summary>
/// <param name="Antialiases">MMD has it on when it starts.</param>
/// <param name="IsTranslucent">半透明化: one sees through the models.</param>
/// <param name="HidesModels">モデル非表示: nothing is seen of the models but their shadows. Goes before <paramref name="IsTranslucent"/>.</param>
/// <param name="HasFineShadows">美影.</param>
/// <param name="OnOffWhilePlaying">再生時は常にオン/オフモードにする.</param>
/// <param name="UsesEffects">エフェクト使用, of MMEffect: off, all is drawn as MMD alone does it.</param>
/// <param name="IsWireframe">ワイヤーフレーム表示, see <see cref="FacetStage.Scene.FrameState.IsWireframe"/>. MMD has it off when it starts.</param>
/// <param name="HasMipmaps">ミップマップ(異方性フィルタ), see <see cref="FacetStage.Scene.FrameState.HasMipmaps"/>. MMD has it on when it starts.</param>
/// <param name="ShowsBodies">剛体表示, see <see cref="ProjectPhysics.Bodies"/>: only for whoever looks at the window. MMD has it off when it starts.</param>
public sealed record PlayOptions(bool Antialiases = true, bool IsTranslucent = false, bool HidesModels = false, bool HasFineShadows = false, bool OnOffWhilePlaying = false,
    bool UsesEffects = true, bool IsWireframe = false, bool HasMipmaps = true, bool ShowsBodies = false)
{
    /// <summary>ASSUMED, as no recording and no readme says how much of them is left.</summary>
    private const float Translucent = 0.5f;

    /// <summary>What nobody has switched.</summary>
    public static PlayOptions Usual { get; } = new();

    internal float ModelOpacity => HidesModels ? 0 : IsTranslucent ? Translucent : 1;
}
