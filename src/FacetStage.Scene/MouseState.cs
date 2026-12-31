using System.Numerics;

namespace FacetStage.Scene;

/// <summary>What effects may know of a button of the mouse.</summary>
/// <param name="Place">Where it was pressed last, as in <see cref="MouseState.Place"/>.</param>
/// <param name="Time">The TIME of the picture that was the first to know of it, in seconds.</param>
public readonly record struct MouseButton(Vector2 Place, bool IsDown, float Time);

/// <summary>The mouse over the picture. Without a window it stands still: all is 0.</summary>
/// <param name="Place">The middle of the picture is 0, 0, its lower left corner -1, -1 and the upper right one 1, 1.</param>
public readonly record struct MouseState(Vector2 Place, MouseButton Left, MouseButton Middle, MouseButton Right);
