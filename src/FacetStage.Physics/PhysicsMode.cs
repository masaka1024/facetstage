#nullable enable
namespace FacetStage.Physics;

/// <summary>
/// MMD's menu 物理演算, with the numbers that a PMM keeps (<see cref="Formats.PmmSettings.PhysicsMode"/>): the four recordings physics_0 to physics_3
/// were made with these numbers, and the menu showed the mark at these entries.
/// </summary>
public enum PhysicsMode
{
    /// <summary>演算しない: every bone follows its keys.</summary>
    Off,

    /// <summary>常に演算: keys that switch the physics of a bone off do not count (physics_1).</summary>
    Always,

    /// <summary>オン/オフモード: they do (physics_2).</summary>
    PlayingOnly,

    /// <summary>トレースモード: they do (physics_3). While MMD stands still it does not calculate physics, so that the first frame of a film is not at rest.</summary>
    Trace,
}
