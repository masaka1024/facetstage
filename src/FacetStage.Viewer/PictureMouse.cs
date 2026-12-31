using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What the mouse does over a picture, for the effects in it: the window tells, the drawing thread asks.</summary>
internal sealed class PictureMouse
{
    private readonly Lock _gate = new();
    private Vector2 _place;
    private Button _left, _middle, _right;

    private struct Button
    {
        public MouseButton State;

        /// <summary>It was pressed, and no picture knows of it yet.</summary>
        public bool IsNew;
    }

    /// <summary>From now on, for as long as the window lives.</summary>
    public void Follow(PictureArea picture)
    {
        picture.Moved += at => Move(at, picture.ClientSize);
        picture.Pressed += (button, at) => Press(button, at, picture.ClientSize);
        picture.LetGo += (button, at) => LetGo(button);

        // Another window came to the front, for example: nobody hears any more when a button is let go.
        picture.Lost += () => LetGo(MouseButtons.Left | MouseButtons.Middle | MouseButtons.Right);
    }

    /// <summary>For the next picture.</summary>
    /// <param name="time">What TIME is in it.</param>
    public MouseState Next(float time)
    {
        lock (_gate)
        {
            return new MouseState(_place, Take(ref _left), Take(ref _middle), Take(ref _right));
        }

        MouseButton Take(ref Button button)
        {
            if (button.IsNew)
            {
                (button.State, button.IsNew) = (button.State with { Time = time }, false);
            }

            return button.State;
        }
    }

    private void Move(Point at, Size size)
    {
        if (size is { Width: > 0, Height: > 0 })
        {
            lock (_gate)
            {
                _place = new Vector2((at.X * 2f / size.Width) - 1, 1 - (at.Y * 2f / size.Height));
            }
        }
    }

    public void Press(MouseButtons which, Point at, Size size)
    {
        Move(at, size);
        lock (_gate)
        {
            Change(which, (ref button) => button = new Button { State = button.State with { Place = _place, IsDown = true }, IsNew = true });
        }
    }

    private void LetGo(MouseButtons which)
    {
        lock (_gate)
        {
            Change(which, (ref button) => button.State = button.State with { IsDown = false });
        }
    }

    private delegate void Changing(ref Button button);

    private void Change(MouseButtons which, Changing change)
    {
        if ((which & MouseButtons.Left) != 0)
        {
            change(ref _left);
        }

        if ((which & MouseButtons.Middle) != 0)
        {
            change(ref _middle);
        }

        if ((which & MouseButtons.Right) != 0)
        {
            change(ref _right);
        }
    }
}
