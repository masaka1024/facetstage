#nullable enable
using FacetStage.Scene;

namespace FacetStage.Physics;

/// <summary>
/// How the bones of one model stood that physics moves, for the picture after: <see cref="MmdAssumptions.SwingsOnePictureLate"/>.
/// <para>
/// MMD takes it from the last picture that it drew, so the way is half as long when it draws 60 a second. Here it is as long as a picture should take, by what the project says, and not by the display or how
/// fast the PC is: <see cref="ProjectPhysics.FollowsFrameRate"/>, for the window. Without that it is from the whole frame before, 1/30 second, as in a film of MMD with 30 pictures a second. A film that is written into
/// a file has it from the picture before, as MMD: <see cref="ProjectPhysics.PerSecond"/>. What is said of frames here goes for its pictures then.
/// </para>
/// </summary>
/// <param name="onlyTurns">For each bone, whether physics only turns it. Its move is then that of its keys.</param>
internal sealed class SwingMemory(bool[] onlyTurns)
{
    /// <summary>At the last whole frame, for the one after.</summary>
    private readonly SwungBone?[] _last = new SwungBone?[onlyTurns.Length];
    private readonly BoneSwing _swing = new(onlyTurns.Length);

    /// <summary>For pictures with a shorter delay: how the bones stand at the last whole frame, and the way to there. Null until there was one.</summary>
    private SwungBone?[]? _now;
    private BoneSwing? _short;

    /// <param name="rate">How far the picture is from the frame before the last whole one to that.</param>
    /// <param name="late">How many frames the swing is behind the picture: more than 0, at most 1.</param>
    public BoneSwing At(float rate, float late = 1)
    {
        if (late >= 1)
        {
            _swing.Rate = rate;
            return _swing;
        }

        _short ??= new BoneSwing(0);
        if (rate <= late)
        {
            _short.Set(_swing.From, _swing.To, rate - late + 1);
            return _short;
        }

        // A bone that keys have out of physics is where they say, see GoOn; what is remembered of it is older.
        _now ??= new SwungBone?[_last.Length];
        for (var i = 0; i < _now.Length; i++)
        {
            _now[i] = _swing.To[i] is { IsSwung: false } keyed ? keyed : _last[i];
        }

        _short.Set(_swing.To, _now, rate - late);
        return _short;
    }

    /// <summary>All of it, to come back to with <see cref="PutBack"/>.</summary>
    /// <param name="kept">Is made anew when it does not fit.</param>
    public void KeepAll(ref (SwungBone?[] Last, SwungBone?[] From, SwungBone?[] To, float Rate) kept)
    {
        if (kept.Last?.Length != _last.Length)
        {
            kept = (new SwungBone?[_last.Length], new SwungBone?[_last.Length], new SwungBone?[_last.Length], 0);
        }

        _last.CopyTo(kept.Last!, 0);
        _swing.From.CopyTo(kept.From, 0);
        _swing.To.CopyTo(kept.To, 0);
        kept.Rate = _swing.Rate;
    }

    public void PutBack(in (SwungBone?[] Last, SwungBone?[] From, SwungBone?[] To, float Rate) kept)
    {
        kept.Last.CopyTo(_last, 0);
        kept.From.CopyTo(_swing.From, 0);
        kept.To.CopyTo(_swing.To, 0);
        _swing.Rate = kept.Rate;
    }

    /// <summary>Nothing has swung yet.</summary>
    public void Forget()
    {
        Array.Clear(_last);
        Array.Clear(_swing.From);
        Array.Clear(_swing.To);
    }

    /// <summary>The model stands still since long: the picture before was the same.</summary>
    /// <param name="pose">Solved to the end with everything hanging on where physics has its parent now.</param>
    public void Stand(SceneModel pose)
    {
        Keep(pose);
        _last.CopyTo(_swing.From, 0);
        _last.CopyTo(_swing.To, 0);
    }

    /// <summary>The next whole frame.</summary>
    /// <param name="pose">With the values of that frame.</param>
    /// <param name="followsKeys">Whether keys can take a bone out of physics.</param>
    public void GoOn(SceneModel pose, bool followsKeys)
    {
        _swing.TakeTurns();
        var isOff = pose.PhysicsOff;
        for (var i = 0; i < _last.Length; i++)
        {
            _swing.To[i] = followsKeys && isOff[i] ? new SwungBone(pose.Moves[i], pose.Rotations[i], false) : _last[i];
        }
    }

    /// <summary>After a whole frame.</summary>
    /// <param name="pose">Solved to the end.</param>
    public void Keep(SceneModel pose) => pose.KeepSwing(_last, onlyTurns);

    /// <summary>The same for somebody else, whose memory it is.</summary>
    public void Keep(SceneModel pose, SwungBone?[] swing) => pose.KeepSwing(swing, onlyTurns);
}
