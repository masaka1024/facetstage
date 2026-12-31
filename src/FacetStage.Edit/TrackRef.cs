namespace FacetStage.Edit;

/// <summary>In the order in which one edit numbers the keys that it sets.</summary>
public enum TrackKind { Bone, Morph, Display, Camera, Light, SelfShadow, Gravity, Accessory }

/// <summary>One row of keys of a project.</summary>
/// <param name="Owner">Position in <see cref="Formats.PmmDocument.Models"/> or <see cref="Formats.PmmDocument.Accessories"/>, not the number. Nothing for the others.</param>
/// <param name="Item">Position in <see cref="Formats.PmmModel.BoneNames"/> or <see cref="Formats.PmmModel.MorphNames"/>. Nothing for the others.</param>
public readonly record struct TrackRef(TrackKind Kind, int Owner, int Item);
