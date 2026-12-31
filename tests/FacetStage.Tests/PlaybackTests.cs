using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>What plays a project, with a made-up clock and a made-up sound device. No test here can be heard.</summary>
public sealed class PlaybackTests
{
    private const double Picture = 1 / 60.0;

    /// <summary>What was seen where a film goes back to.</summary>
    private static readonly PmmDocument Document = FacetStage.Edit.ModelEdits.NewProject();

    /// <summary>The time of the PC, which a test moves on.</summary>
    private sealed class Clock
    {
        public double Seconds { get; set; } = 1234.5;

        public TimeSpan Now() => TimeSpan.FromSeconds(Seconds);
    }

    /// <summary>Plays into nothing, by a clock.</summary>
    private sealed class Device(Clock clock) : IWaveDevice
    {
        private double _start;
        private WaveFormat _format;
        private uint _length;

        /// <summary>How fast its own clock goes against that of the PC.</summary>
        public double Speed { get; init; } = 1;

        /// <summary>Seconds that are added to what it says it has played.</summary>
        public Func<double, double> Error { get; init; } = _ => 0;

        public Func<WaveFormat, WaveOpening> Opening { get; set; } = _ => WaveOpening.Opened;

        /// <summary>Samples that it says it has played already when it begins.</summary>
        public uint Before { get; set; }

        public bool IsInBytes { get; init; }

        public bool IsGone { get; set; }

        public bool RefusesSamples { get; init; }

        /// <summary>False when it does not let go of what it plays.</summary>
        public bool LetsGo { get; init; } = true;

        /// <summary>Seconds after which it no longer goes on.</summary>
        public double SticksAt { get; set; } = double.MaxValue;

        public List<string> Calls { get; } = [];

        public byte[] Written { get; private set; } = [];

        public WaveFormat Format => _format;

        private double Seconds => Math.Min((clock.Seconds - _start) * Speed, SticksAt);

        public double Heard => Math.Min(Seconds, (double)_length / _format.Rate);

        public WaveOpening Open(WaveFormat format)
        {
            Calls.Add("open");
            _format = format;
            return Opening(format);
        }

        public bool Write(nint samples, int bytes)
        {
            Calls.Add("write");
            if (RefusesSamples)
            {
                return false;
            }

            Written = new byte[bytes];
            Marshal.Copy(samples, Written, 0, bytes);
            (_start, _length) = (clock.Seconds, (uint)(bytes / (_format.Channels * _format.Bits / 8)));
            return true;
        }

        public bool IsDone => Seconds * _format.Rate >= _length;

        public WaveCount? Played => IsGone ? null
            : new WaveCount(unchecked(Before + (uint)((long)Math.Max((Heard + Error(Seconds)) * _format.Rate, 0) * (IsInBytes ? _format.Channels * _format.Bits / 8 : 1))), IsInBytes);

        public bool Reset()
        {
            Calls.Add("reset");
            return LetsGo;
        }

        public void Close() => Calls.Add("close");
    }

    private static WavData Sound(double seconds, int rate = 8000, int channels = 1) => new(channels, rate, 16, false, [.. new byte[(int)(seconds * rate) * channels * 2]]);

    /// <summary>With both marks: from the shown frame on, and it stays where it stopped.</summary>
    private static PlayRange All(double last = 100_000) => new(0, last, false, StartsAtShown: true, Stays: true);

    [Fact]
    public void NoSound_UsesClock()
    {
        var clock = new Clock();
        var playback = new Playback(All(), null, clock.Now);
        Assert.Equal((0, false), (playback.Frame, playback.IsPlaying));
        clock.Seconds += 5;
        Assert.Equal(new PlayPoint(0, 0, false), playback.Next());

        playback.Play();
        var start = clock.Seconds;
        foreach (var seconds in new[] { 0, 0.5, 1, 1.01, 20, 600.1 })
        {
            clock.Seconds = start + seconds;
            Assert.Equal(seconds * 30, playback.Next().Frame, 0.01);
        }

        // Nothing adds up over many small steps.
        for (clock.Seconds = start + 700; clock.Seconds < start + 800; clock.Seconds += 0.0007)
        {
            _ = playback.Next();
        }

        Assert.Equal((clock.Seconds - start - 0.0007) * 30, playback.Frame, 0.05);
        var frame = Math.Floor(playback.Frame);
        playback.Stop();
        clock.Seconds += 10;
        Assert.Equal((frame, false), (playback.Next().Frame, playback.IsPlaying));

        // It goes on where it was, and nothing begins anew.
        var begins = playback.Next().Begins;
        playback.Play();
        clock.Seconds += 1;
        Assert.Equal(frame + 30, playback.Next().Frame, 0.01);
        Assert.Equal(begins, playback.Next().Begins);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoDevice_StillPlays(bool refusesFormats)
    {
        var opening = refusesFormats ? WaveOpening.FormatRefused : WaveOpening.NoDevice;
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(10), new Device(clock) { Opening = _ => opening });
        var playback = new Playback(All(), sound, clock.Now);
        playback.Play();
        Assert.False(sound.Available);
        Assert.Null(sound.Position);
        clock.Seconds += 3;
        Assert.Equal(new PlayPoint(90, 0, true), playback.Next());
    }

    /// <summary>Also a sound of nothing, and playing that begins behind the end of the sound.</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 0)]
    [InlineData(2, 90)]
    public void SoundShorterThanMotion_GoesOn(double length, double from)
    {
        // The clock of the device goes 2 % slower, so that the hand-over is no accident.
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(length), new Device(clock) { Speed = 0.98 });
        var playback = new Playback(All(), sound, clock.Now);
        playback.Seek(from);
        playback.Play();
        var last = playback.Next().Frame;
        for (var i = 0; i < 300; i++)
        {
            clock.Seconds += Picture;
            var frame = playback.Next().Frame;
            Assert.InRange(frame - last, 0.4, 0.6);
            last = frame;
        }

        Assert.True(playback.IsPlaying);
        Assert.Null(sound.Position);
    }

    [Fact]
    public void Seek_MovesSound()
    {
        var clock = new Clock();
        var device = new Device(clock);
        using var sound = new SoundOutput(Sound(20), device);
        var playback = new Playback(All(), sound, clock.Now);
        playback.Seek(60);
        Assert.Empty(device.Calls);
        Assert.Equal((60, false), (playback.Next().Frame, playback.IsPlaying));

        playback.Play();
        Assert.Equal(2, sound.Position!.Value.TotalSeconds, 0.001);
        clock.Seconds += 1;
        var before = playback.Next();
        Assert.Equal(90, before.Frame, 0.01);

        // Also back, and also only a little on: physics must not go there step by step.
        foreach (var target in new[] { 300, 30, 31 })
        {
            playback.Seek(target);
            Assert.Equal(target / 30.0, sound.Position!.Value.TotalSeconds, 0.001);
            var after = playback.Next();
            Assert.Equal((target, before.Begins + 1), (after.Frame, after.Begins));
            before = after;
        }

        clock.Seconds += 1;
        Assert.Equal(61, playback.Next().Frame, 0.01);
        playback.Stop();
        Assert.Null(sound.Position);
        playback.Seek(double.NaN);
        Assert.Equal(0, playback.Frame);
        playback.Seek(-5);
        Assert.Equal(0, playback.Frame);
    }

    /// <summary>
    /// ﾌﾚｰﾑ移動時WAVを鳴らす: the device gets only the short piece. So it is over by itself also while the thread that draws is held up, by effects that are converted, and asks for no picture.
    /// </summary>
    [Fact]
    public void Step_GivesTheDeviceOnlyAPiece()
    {
        var clock = new Clock();
        var device = new Device(clock);
        using var sound = new SoundOutput(Sound(20), device);
        var playback = new Playback(All(), sound, clock.Now) { SoundsWhenStepping = true };
        playback.Hold();
        playback.Seek(60);
        Assert.Equal(8000 / 10 * 2, device.Written.Length);
        Assert.Equal(2, sound.Position!.Value.TotalSeconds, 0.001);
        clock.Seconds += 0.11;
        Assert.True(device.IsDone);
        Assert.Null(sound.Position);
        playback.Release();
        Assert.Equal((60, false), (playback.Next().Frame, playback.IsPlaying));

        // Near its end there is less, and playing has all of it.
        playback.Seek((20 * 30) - 1);
        Assert.InRange(device.Written.Length, 530, 540);
        playback.Seek(0);
        playback.Play();
        Assert.Equal(20 * 8000 * 2, device.Written.Length);
    }

    /// <summary>Whatever a control asks for, with a sound that needs a time for it.</summary>
    [Theory]
    [InlineData(double.PositiveInfinity, ProjectFile.LargestFrame)]
    [InlineData(1e300, ProjectFile.LargestFrame)]
    [InlineData(double.NegativeInfinity, 0)]
    [InlineData(double.NaN, 0)]
    public void Seek_KeepsToWhatIsPossible(double frame, double expected)
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(1), new Device(clock));
        var playback = new Playback(All(double.MaxValue), sound, clock.Now);
        playback.Play();
        playback.Seek(frame);
        Assert.Equal((expected, true), (playback.Next().Frame, playback.IsPlaying));
        playback.Stop();
        playback.Seek(frame);
        playback.Play();
        Assert.Equal(expected, playback.Next().Frame);
    }

    /// <summary>MMD 9.32: without ﾌﾚ･ｽﾀｰﾄ playing begins at 開始, with it at the shown frame, wherever that is, and the sound with it.</summary>
    [Theory]
    [InlineData(false, 60, 30)]
    [InlineData(false, 10, 30)]
    [InlineData(false, 500, 30)]
    [InlineData(false, 30, 30)]
    [InlineData(true, 60, 60)]
    [InlineData(true, 10, 10)]
    public void StartMark_SaysWherePlayingBegins(bool startsAtShown, double shown, double first)
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(20), new Device(clock));
        var playback = new Playback(new PlayRange(30, 90, false, startsAtShown), sound, clock.Now);
        playback.Seek(shown);
        var before = playback.Next();
        playback.Play();

        // Physics begins anew only where the frame does not follow from the shown one.
        Assert.Equal(new PlayPoint(first, before.Begins + (first == shown ? 0 : 1), true), playback.Next());
        Assert.Equal(first / 30, sound.Position!.Value.TotalSeconds, 0.001);
        clock.Seconds += 0.5;
        Assert.Equal(first + 15, playback.Next().Frame, 0.01);
    }

    /// <summary>MMD 9.32: ﾌﾚ･ｽﾀｰﾄ behind 終了 stops at once and stays there. ASSUMED: also with くり返し.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void StartBehindTheEnd_StopsAtOnce(bool stays, bool repeats)
    {
        var clock = new Clock();
        var device = new Device(clock);
        using var sound = new SoundOutput(Sound(20), device);
        var playback = new Playback(new PlayRange(30, 90, repeats, StartsAtShown: true, stays), sound, clock.Now);
        playback.Seek(200);
        var before = playback.Next();
        playback.Play();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(before, playback.Next());
            clock.Seconds += 1;
        }

        Assert.Empty(device.Calls);
    }

    /// <summary>MMD 9.32: with ﾌﾚ･ｽﾄｯﾌﾟ it stays where it stopped, ASSUMED: at the whole frame before; without it the frame comes back that was shown before, which is a jump. By hand and at the end.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void StopMark_SaysWhereItEnds(bool stays, bool startsAtShown, bool toTheEnd)
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(20), new Device(clock));
        var playback = new Playback(new PlayRange(30, 90, false, startsAtShown, stays), sound, clock.Now);
        playback.Seek(60);
        playback.Play();
        clock.Seconds += 0.52;
        var before = playback.Next();
        Assert.True(before.IsPlaying);
        Assert.NotEqual(Math.Floor(before.Frame), before.Frame);
        if (toTheEnd)
        {
            clock.Seconds += 5;
        }
        else
        {
            playback.Stop();
        }

        var expected = stays ? new PlayPoint(toTheEnd ? 90 : Math.Floor(before.Frame), before.Begins, false) : new PlayPoint(60, before.Begins + 1, false);
        Assert.Equal(expected, playback.Next());
        Assert.Null(sound.Position);

        // To stop once more changes nothing.
        playback.Stop();
        Assert.Equal(expected, playback.Next());
    }

    /// <summary>MMD 9.32: くり返し goes to 開始, also when playing began elsewhere. What was shown before all that comes back at the end.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(10)]
    [InlineData(90)]
    public void Loop_GoesToTheFirstFrame(double shown)
    {
        var clock = new Clock();
        var playback = new Playback(new PlayRange(30, 90, true, StartsAtShown: true), null, clock.Now);
        playback.Seek(shown);
        playback.Play();
        Assert.Equal(shown < 90 ? shown : 30, playback.Next().Frame);
        clock.Seconds += 2.8;
        var round = playback.Next();
        if (shown < 90)
        {
            Assert.Equal((30, 2), (round.Frame, round.Begins));
        }

        // Also when it stops at the very frame where it began: the bodies have gone another way since.
        playback.Stop();
        Assert.Equal(new PlayPoint(shown, round.Begins + 1, false), playback.Next());
    }

    /// <summary>The user sets the marks and the numbers while a project is open.</summary>
    [Fact]
    public void Range_CanBeSet()
    {
        var clock = new Clock();
        var playback = new Playback(new PlayRange(0, 90, false), null, clock.Now);
        playback.Seek(20);
        playback.Range = playback.Range with { StartsAtShown = true };
        playback.Play();
        Assert.Equal(20, playback.Next().Frame);
        clock.Seconds += 1;
        playback.Range = playback.Range with { Last = 40, Stays = true };
        Assert.Equal((40, false), (playback.Next().Frame, playback.IsPlaying));
    }

    /// <summary>The same rule for the numbers of the user as for those of the PMM: an end of 0, or one that is not behind the start, is the last key.</summary>
    [Theory]
    [InlineData(0, 0, 0, 380)]
    [InlineData(100, 50, 100, 380)]
    [InlineData(100, 100, 100, 380)]
    [InlineData(500, 0, 500, 500)]
    [InlineData(-5, 60, 0, 60)]
    [InlineData(20, 60, 20, 60)]
    public void Range_ByHand_HasTheRuleOfTheProject(double from, double to, double first, double last)
    {
        var clock = new Clock();
        var playback = new Playback(new PlayRange(0, 60, false, Stays: true), null, clock.Now, lastKey: 380);
        playback.Range = playback.Range with { First = from, Last = to };
        Assert.Equal((first, last), (playback.Range.First, playback.Range.Last));
        playback.Play();
        clock.Seconds += 100;
        playback.Next();
        Assert.Equal(last, playback.Frame);

        // While it plays, at 50: it goes on to the last key.
        playback = new Playback(new PlayRange(0, 60, false, Stays: true), null, clock.Now, lastKey: 380);
        playback.Play();
        clock.Seconds += 50 / 30.0;
        playback.Next();
        playback.Range = playback.Range with { Last = 0 };
        clock.Seconds += 1;
        Assert.Equal((80, true), (Math.Round(playback.Next().Frame, 6), playback.IsPlaying));
    }

    /// <summary>The new end lies before what is shown, so the frame goes back, and that is a jump.</summary>
    [Fact]
    public void EndSetBeforeTheShownFrame_IsAJump()
    {
        var clock = new Clock();
        var playback = new Playback(new PlayRange(0, 90, false, Stays: true), null, clock.Now);
        playback.Play();
        clock.Seconds += 2;
        var before = playback.Next();
        playback.Range = playback.Range with { Last = 40 };
        Assert.Equal(new PlayPoint(40, before.Begins + 1, false), playback.Next());
    }

    /// <summary>While the user drags, or while the effects of the next project are converted: nothing goes on and nothing is heard, and then all goes on from there.</summary>
    [Fact]
    public void Hold_StandsStill_AndGoesOnFromThere()
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(100), new Device(clock));
        var playback = new Playback(All(), sound, clock.Now);
        playback.Play();
        clock.Seconds += 1;
        var before = playback.Next();
        playback.Hold();
        Assert.Null(sound.Position);
        clock.Seconds += 20;
        Assert.Equal(before, playback.Next());

        // Two of them at the same time, and somebody presses the keys meanwhile.
        playback.Hold();
        playback.Seek(300);
        Assert.Null(sound.Position);
        playback.Release();
        clock.Seconds += 20;
        Assert.Equal(new PlayPoint(300, before.Begins + 1, true), playback.Next());
        Assert.Null(sound.Position);
        playback.Release();
        Assert.Equal(10, sound.Position!.Value.TotalSeconds, 0.001);
        clock.Seconds += 1;
        Assert.Equal(new PlayPoint(330, before.Begins + 1, true), playback.Next());

        // Begun while it is held; and stopped.
        playback.Stop();
        playback.Hold();
        playback.Play();
        Assert.Null(sound.Position);
        clock.Seconds += 5;
        Assert.Equal((330, true), (playback.Next().Frame, playback.IsPlaying));
        playback.Release();
        clock.Seconds += 1;
        Assert.Equal(360, playback.Next().Frame, 0.001);
        playback.Hold();
        playback.Stop();
        playback.Release();
        Assert.Null(sound.Position);
        Assert.False(playback.Next().IsPlaying);
    }

    [Fact]
    public void SoundSwitch_DoesNotDisturbThePictures()
    {
        var clock = new Clock();
        var device = new Device(clock);
        using var sound = new SoundOutput(Sound(100), device);
        var playback = new Playback(All(), sound, clock.Now) { PlaysSound = false };
        playback.Play();
        clock.Seconds += 1;
        Assert.Equal(30, playback.Next().Frame, 0.001);
        Assert.Empty(device.Calls);
        playback.PlaysSound = true;
        Assert.Equal(1, sound.Position!.Value.TotalSeconds, 0.001);
        clock.Seconds += 1;
        var point = playback.Next();
        Assert.Equal((60, 0), (Math.Round(point.Frame, 2), point.Begins));
        Assert.Equal(2, sound.Position!.Value.TotalSeconds, 0.001);
        clock.Seconds += 1;
        playback.PlaysSound = false;
        Assert.Null(sound.Position);
        clock.Seconds += 1;
        Assert.Equal(120, playback.Next().Frame, 0.01);

        // Not heard either after a seek or in the next film, nor when it is switched on while nothing plays.
        playback.Seek(30);
        playback.Stop();
        playback.Play();
        Assert.Null(sound.Position);
        playback.Stop();
        playback.PlaysSound = true;
        Assert.Null(sound.Position);
    }

    /// <summary>After the graphics card was lost: whatever the marks say, the frame stays whose number is shown.</summary>
    [Fact]
    public void Halt_StaysAtTheShownFrame()
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(100), new Device(clock));
        var playback = new Playback(new PlayRange(30, 90, false), sound, clock.Now);
        playback.Seek(10);
        playback.Play();
        clock.Seconds += 1.02;
        var before = playback.Next();
        Assert.Equal(60.6, before.Frame, 0.01);
        playback.Halt();
        Assert.Equal(new PlayPoint(60, before.Begins, false), playback.Next());
        Assert.Null(sound.Position);
        playback.Stop();
        Assert.Equal(60, playback.Next().Frame);
    }

    /// <summary>The user does not want to wait for frame 80, where he has gone from 10. What he does until that is heard is another matter.</summary>
    [Fact]
    public void GoBackTo_LeavesWhatWasAskedSince()
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(100), new Device(clock));
        var playback = new Playback(new PlayRange(0, 90, false, StartsAtShown: true), sound, clock.Now);
        playback.Seek(10);
        var seen = playback.Next();

        playback.Seek(80);
        playback.Next();
        playback.GoBackTo(seen, Document, playback.Asked);
        Assert.Equal(seen, playback.Next());
        Assert.Same(Document, playback.Back);

        // Another frame, also the same once more.
        foreach (var frame in (double[])[20, 80])
        {
            playback.Seek(80);
            playback.Next();
            var asked = playback.Asked;
            playback.Seek(frame);
            playback.GoBackTo(seen, Document, asked);
            Assert.Equal((frame, false, null), (playback.Frame, playback.IsPlaying, playback.Back));
            Assert.NotEqual(asked.Begins, playback.Next().Begins);
        }

        // It plays from what is seen, and is heard.
        var then = playback.Asked;
        playback.Play();
        playback.GoBackTo(seen, Document, then);
        Assert.Equal(seen with { IsPlaying = true }, playback.Next());
        Assert.Null(playback.Back);
        clock.Seconds += 1;
        Assert.Equal(40, playback.Next().Frame, 0.01);
        Assert.Equal(40 / 30.0, sound.Position!.Value.TotalSeconds, 0.01);
        playback.Stop();
        Assert.Equal(10, playback.Next().Frame);
        Assert.Same(Document, playback.Back);

        // What played when he said so ends.
        playback.Play();
        clock.Seconds += 1;
        var film = playback.Next();
        clock.Seconds += 1;
        playback.Next();
        playback.GoBackTo(film, Document, playback.Asked);
        Assert.Equal(new PlayPoint(Math.Floor(film.Frame), film.Begins, false), playback.Next());
        Assert.Null(sound.Position);
    }

    /// <summary>What played when the user gave up the picture ends, also when he has gone to another frame since. What he has begun since goes on.</summary>
    [Fact]
    public void GoBackTo_EndsWhatPlayedThen()
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(100), new Device(clock));
        var playback = new Playback(new PlayRange(0, 90, false), sound, clock.Now);
        playback.Play();
        clock.Seconds += 1;
        var film = playback.Next();
        var asked = playback.Asked;
        playback.Seek(20);
        playback.GoBackTo(film, Document, asked);
        Assert.Equal((20, false), (playback.Next().Frame, playback.IsPlaying));
        Assert.Null(sound.Position);

        playback.Play();
        film = playback.Next();
        asked = playback.Asked;
        playback.Seek(20);
        playback.Stop();
        playback.Play();
        playback.Seek(25);
        playback.GoBackTo(film, Document, asked);
        Assert.Equal((25, true), (playback.Next().Frame, playback.IsPlaying));

        // The same when the picture was there in time.
        playback.HaltWhatPlayed(asked);
        Assert.True(playback.IsPlaying);
        playback.HaltWhatPlayed(playback.Asked);
        Assert.Equal((25, false), (playback.Next().Frame, playback.IsPlaying));
    }

    /// <summary>Without ﾌﾚ･ｽﾀｰﾄ it begins at the first frame, also when that is the one whose picture was given up. When it ends the frame is there again that was seen before all that.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    public void GoBackTo_BeginsWherePlayingBegins(double givenUp)
    {
        var clock = new Clock();
        var playback = new Playback(new PlayRange(0, 90, false), null, clock.Now);
        playback.Seek(10);
        var seen = playback.Next();
        playback.Seek(givenUp);
        playback.Next();
        var asked = playback.Asked;
        playback.Play();
        playback.GoBackTo(seen, Document, asked);
        var first = playback.Next();
        Assert.Equal((0, true), (first.Frame, first.IsPlaying));
        Assert.NotEqual(seen.Begins, first.Begins);
        clock.Seconds += 1;
        Assert.Equal(30, playback.Next().Frame, 0.01);
        playback.Stop();
        Assert.Equal((10, false), (playback.Next().Frame, playback.IsPlaying));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Loop_StartsAgain(bool hasSound)
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(20), new Device(clock));
        var playback = new Playback(new PlayRange(30, 90, true), hasSound ? sound : null, clock.Now);
        Assert.Equal(30, playback.Frame);
        playback.Play();
        var last = playback.Next();
        var rounds = 0;
        for (var i = 0; i < 60 * 7; i++)
        {
            clock.Seconds += Picture;
            var now = playback.Next();
            Assert.InRange(now.Frame, 30, 90);
            if (now.Frame < last.Frame)
            {
                rounds++;
                Assert.Equal((30, last.Begins + 1), (now.Frame, now.Begins));
                Assert.InRange(last.Frame, 89, 90);
                if (hasSound)
                {
                    Assert.Equal(1, sound.Position!.Value.TotalSeconds, 0.001);
                }
            }
            else
            {
                Assert.Equal(last.Begins, now.Begins);
            }

            last = now;
        }

        Assert.Equal((3, true), (rounds, playback.IsPlaying));
    }

    [Fact]
    public void End_StopsAtTheLastFrame()
    {
        var clock = new Clock();
        using var sound = new SoundOutput(Sound(20), new Device(clock));
        var playback = new Playback(new PlayRange(30, 90, false, Stays: true), sound, clock.Now);
        playback.Play();
        clock.Seconds += 5;
        Assert.Equal(new PlayPoint(90, 0, false), playback.Next());
        Assert.Null(sound.Position);

        // Once more: from the beginning.
        playback.Play();
        Assert.Equal(new PlayPoint(30, 1, true), playback.Next());

        // One frame repeated is no film; it would begin again with every picture.
        playback = new Playback(new PlayRange(0, 0, true), null, clock.Now);
        playback.Play();
        Assert.False(playback.Next().IsPlaying);
    }

    /// <summary>
    /// Ten minutes with a device whose clock goes 1 in 1000 slower than that of the PC, so 0.6 seconds by the end, whose position goes in steps of 10 ms and
    /// now and then back by up to 25, more than lies between two pictures. The pictures come unevenly too.
    /// </summary>
    [Fact]
    public void Drift_StaysUnder50ms()
    {
        var random = new Random(8);
        var clock = new Clock();
        var device = new Device(clock) { Speed = 0.999, Error = seconds => (Math.Floor(seconds * 100) / 100) - seconds - (random.Next(10) == 0 ? 0.025 : 0) };
        using var sound = new SoundOutput(Sound(700), device);
        var playback = new Playback(All(), sound, clock.Now);
        playback.Play();
        var (start, last, worst) = (clock.Seconds, 0.0, 0.0);
        while (clock.Seconds < start + 600)
        {
            clock.Seconds += random.Next(100) == 0 ? 0.3 : 0.01 + (0.01 * random.NextDouble());
            var point = playback.Next();
            Assert.True(point.Frame >= last, $"{last} -> {point.Frame}");
            worst = Math.Max(worst, Math.Abs((point.Frame / 30) - device.Heard));
            last = point.Frame;
        }

        Assert.Equal(0, playback.Next().Begins);
        Assert.InRange(worst, 0.001, 0.05);
        Assert.InRange(last, 599 * 30, 600 * 30);
    }

    /// <summary>The device is taken away: it says so, or it says nothing and stands still.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeviceTakenAway_GoesOn(bool saysSo)
    {
        var clock = new Clock();
        var device = new Device(clock);
        using var sound = new SoundOutput(Sound(100), device);
        var playback = new Playback(All(), sound, clock.Now);
        playback.Play();
        var last = 0.0;
        for (var i = 0; i < 600; i++)
        {
            if (i == 120)
            {
                (device.IsGone, device.SticksAt) = (saysSo, 2);
            }

            clock.Seconds += Picture;
            var frame = playback.Next().Frame;
            Assert.InRange(frame - last, 0, 0.6);
            last = frame;
        }

        Assert.InRange(last, saysSo ? 299 : 265, 300.1);
        Assert.Null(sound.Position);

        // It is not kept, and the next time one is opened anew.
        Assert.Equal((1, "close"), (device.Calls.Count(call => call == "open"), device.Calls[^1]));
        (device.IsGone, device.SticksAt) = (false, double.MaxValue);
        playback.Seek(30);
        Assert.Equal(1, sound.Position!.Value.TotalSeconds, 0.001);
        Assert.Equal(2, device.Calls.Count(call => call == "open"));
    }

    /// <summary>What the settings of a project make of it: from, to, and what is played. The marks change nothing about the numbers.</summary>
    [Theory]
    [InlineData(0, 0, 0, 380)]
    [InlineData(100, 0, 100, 380)]
    [InlineData(0, 200, 0, 200)]
    [InlineData(100, 200, 100, 200)]
    [InlineData(0, 1000, 0, 1000)]
    [InlineData(200, 100, 200, 380)]
    [InlineData(200, 200, 200, 380)]
    [InlineData(500, 0, 500, 500)]
    [InlineData(-5, -7, 0, 380)]
    public void Range_IsThatOfTheProject(int from, int to, double first, double last)
    {
        foreach (var (repeats, starts, stays) in new[] { (false, false, false), (true, false, false), (false, true, false), (false, false, true) })
        {
            var project = Open("move_basic", settings => settings with { PlayFrom = from, PlayTo = to, Repeats = repeats, StartsAtShownFrame = starts, StaysWhereStopped = stays });
            Assert.Equal(380, project.LastFrame);
            Assert.Equal(new PlayRange(first, last, repeats, starts, stays), PlayRange.Of(project));
        }
    }

    /// <summary>With an end of 0 a new last key counts at once, also after the user has changed another mark; one that the user has set stays.</summary>
    [Fact]
    public void Range_FollowsTheLastKey()
    {
        var playback = new Playback(new PlayRange(5, 0, false), lastKey: 100);
        Assert.Equal((100, 0), (playback.Range.Last, playback.Written.Last));
        playback.LastKey = 200;
        Assert.Equal(200, playback.Range.Last);
        playback.Range = playback.Range with { Repeats = true };
        playback.LastKey = 50;
        Assert.Equal((new PlayRange(5, 50, true), new PlayRange(5, 0, true)), (playback.Range, playback.Written));

        playback.Range = playback.Range with { Last = 30 };
        playback.LastKey = 400;
        Assert.Equal((30, 30), (playback.Range.Last, playback.Written.Last));
        playback.Range = playback.Range with { Last = 0 };
        Assert.Equal((400, 0), (playback.Range.Last, playback.Written.Last));

        // The numbers of a PMM that nobody has touched are saved as they were.
        var settings = new PmmSettings { PlayFrom = 10, PlayTo = 3, StaysWhereStopped = true };
        Assert.Same(settings, new Playback(PlayRange.In(settings), lastKey: 100).Written.Into(settings));
        Assert.Equal(settings with { PlayTo = 20 }, (PlayRange.In(settings) with { Last = 20 }).Into(settings));
    }

    [Fact]
    public void Sound_BeginsAtTheRightSample()
    {
        var clock = new Clock();
        var device = new Device(clock);
        var samples = new byte[8000 * 4];
        for (var i = 0; i < 8000; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(samples.AsSpan(i * 4), i);
        }

        var sound = new SoundOutput(new WavData(2, 8000, 16, false, [.. samples]), device);
        sound.Play(TimeSpan.FromSeconds(0.25));
        Assert.Equal((2000, 6000 * 4), (BinaryPrimitives.ReadInt32LittleEndian(device.Written), device.Written.Length));
        Assert.Equal(new WaveFormat(2, 8000, 16, false), device.Format);
        clock.Seconds += 0.5;
        Assert.Equal(0.75, sound.Position!.Value.TotalSeconds, 0.001);
        sound.Play(TimeSpan.Zero);
        clock.Seconds += 1.1;
        Assert.Null(sound.Position);
        sound.Play(TimeSpan.Zero);
        sound.Dispose();
        sound.Play(TimeSpan.Zero);
        sound.Dispose();

        // Each time the device gives back what it has before it gets more, and before it is closed.
        Assert.Equal(["open", "write", "reset", "write", "reset", "write", "reset", "close"], device.Calls);
    }

    /// <summary>The device counts in 32 bits. A wrong step back near that place is no round of 24 hours either.</summary>
    [Fact]
    public void Position_GoesOnBehind32Bits()
    {
        var clock = new Clock();
        var isWrong = false;
        var device = new Device(clock) { Error = _ => isWrong ? -0.01 : 0 };
        using var sound = new SoundOutput(Sound(100), device);
        sound.Play(TimeSpan.Zero);
        foreach (var played in new uint[] { 2_000_000_000, 4_000_000_000, uint.MaxValue - 80_000 })
        {
            device.Before = played;
            _ = sound.Position;
        }

        clock.Seconds += 9;
        var before = sound.Position!.Value.TotalSeconds;
        clock.Seconds += 5;
        Assert.Equal(before + 5, sound.Position!.Value.TotalSeconds, 0.001);
        isWrong = true;
        Assert.InRange(sound.Position!.Value.TotalSeconds, before + 4.98, before + 5.001);
    }

    /// <summary>A device that counts in bytes goes round after 2^32 of them, which is no whole number of its samples here.</summary>
    [Fact]
    public void Position_CountsBytes()
    {
        var clock = new Clock();
        var device = new Device(clock) { IsInBytes = true };
        using var sound = new SoundOutput(Sound(100, channels: 3), device);
        sound.Play(TimeSpan.FromSeconds(1));
        clock.Seconds += 2;
        Assert.Equal(3, sound.Position!.Value.TotalSeconds, 0.001);
        foreach (var played in new uint[] { 2_000_000_000, 4_000_000_000, uint.MaxValue - 200_000 })
        {
            device.Before = played;
            _ = sound.Position;
        }

        var before = sound.Position!.Value.TotalSeconds;
        clock.Seconds += 5;
        Assert.Equal(before + 5, sound.Position!.Value.TotalSeconds, 0.001);
    }

    /// <summary>The samples of a project are not kept in memory once the device has let go of them; and are kept, for good, when it does not.</summary>
    [Theory]
    [InlineData("stopped", true)]
    [InlineData("closed", true)]
    [InlineData("played again", true)]
    [InlineData("at the end", true)]
    [InlineData("taken away", true)]
    [InlineData("stands still", true)]
    [InlineData("refused", true)]
    [InlineData("does not let go", false)]
    public void Samples_AreLetGo(string how, bool areGone)
    {
        var samples = Play(how);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.Equal(areGone, !samples.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Play(string how)
        {
            var clock = new Clock();
            var device = new Device(clock) { RefusesSamples = how == "refused", LetsGo = how != "does not let go" };
            var data = Sound(1);
            var sound = new SoundOutput(data, device);
            sound.Play(TimeSpan.Zero);
            Assert.Equal(how != "refused", sound.Available);
            switch (how)
            {
                case "closed":
                    sound.Dispose();
                    break;
                case "played again":
                    sound.Play(TimeSpan.FromSeconds(0.5));
                    sound.Stop();
                    break;
                case "at the end":
                    clock.Seconds += 2;
                    Assert.Null(sound.Position);
                    break;
                case "taken away":
                    device.IsGone = true;
                    Assert.Null(sound.Position);
                    break;
                case "stands still":
                    sound.GiveUp();
                    break;
                default:
                    sound.Stop();
                    break;
            }

            return new WeakReference(ImmutableCollectionsMarshal.AsArray(data.Samples));
        }
    }

    /// <summary>What the device does not take as it is, it gets as two channels of 16 bits.</summary>
    [Theory]
    [InlineData(1, 8, false, new byte[] { 0x80, 0xFF, 0x00 }, new short[] { 0, 0x7F00, -0x8000 })]
    [InlineData(1, 24, false, new byte[] { 0x99, 0x34, 0x12, 0x00, 0x00, 0x80 }, new short[] { 0x1234, -0x8000 })]
    [InlineData(1, 32, false, new byte[] { 0x99, 0x99, 0x34, 0x12 }, new short[] { 0x1234 })]
    [InlineData(1, 32, true, new byte[] { 0, 0, 0, 0x3F, 0, 0, 0, 0xC0, 0, 0, 0xC0, 0x7F }, new short[] { 0x4000, -0x8000, 0 })]
    [InlineData(3, 16, false, new byte[] { 1, 0, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0 }, new short[] { 1, 2, 4, 5 })]
    public void FormatRefused_IsConverted(int channels, int bits, bool isFloat, byte[] samples, short[] expected)
    {
        var device = new Device(new Clock()) { Opening = format => format.Bits == 16 && format.Channels <= 2 ? WaveOpening.Opened : WaveOpening.FormatRefused };
        using var sound = new SoundOutput(new WavData(channels, 8000, bits, isFloat, [.. samples]), device);
        sound.Play(TimeSpan.Zero);
        Assert.True(sound.Available);
        Assert.Equal(new WaveFormat(Math.Min(channels, 2), 8000, 16, false), device.Format);
        Assert.Equal(expected, MemoryMarshal.Cast<byte, short>(device.Written).ToArray());
    }

    /// <summary>The device of this PC, with silence. Without one the sound is just not there.</summary>
    [Fact]
    public void RealDevice_PlaysSilence()
    {
        using var sound = new SoundOutput(Sound(0.5, 44100, 2));
        sound.Play(TimeSpan.FromSeconds(0.1));
        TestContext.Current.TestOutputHelper!.WriteLine($"available: {sound.Available}");
        if (!sound.Available)
        {
            Assert.Null(sound.Position);
            return;
        }

        Assert.InRange(sound.Position!.Value.TotalSeconds, 0.1, 0.5);
        var watch = Stopwatch.StartNew();
        var last = 0.0;
        while (sound.Position is { } position && watch.Elapsed.TotalSeconds < 20)
        {
            Assert.InRange(position.TotalSeconds, 0.1, 0.5);
            last = position.TotalSeconds;
            Thread.Sleep(5);
        }

        Assert.Null(sound.Position);
        Assert.InRange(last, 0.11, 0.5);
        sound.Play(TimeSpan.Zero);
        sound.Stop();
        Assert.Null(sound.Position);
    }

    /// <summary>However few pictures there is time for, physics goes over every frame between: the same pose as with all pictures.</summary>
    [Fact]
    public void SlowFrame_SkipsPicturesNotPhysics()
    {
        var (every, few) = (new ProjectPhysics(ProjectFiles.Load("physics_2")), new ProjectPlayer(ProjectFiles.Load("physics_2")));
        every.Jump(0);
        for (var frame = 0; frame <= 240; frame++)
        {
            every.Play(frame / 2f);
        }

        foreach (var frame in new[] { 0, 3.3, 30, 59.5, 60, 89.9, 119, 120 })
        {
            few.Evaluate(frame, playing: true);
        }

        AssertSame(every, few.Physics);
    }

    /// <summary>The last picture of a film, and the one where the user stops, is the pose that physics has reached; the next one that is looked at begins anew.</summary>
    [Theory]
    [InlineData("physics_2", 100, 200)]
    [InlineData("sample2", 100, 160)]
    public void Stopped_KeepsThePoseOfTheFilm(string name, float first, float last)
    {
        var (whole, played) = (new ProjectPhysics(ProjectFiles.Load(name)), new ProjectPlayer(ProjectFiles.Load(name)));
        whole.Jump(first);
        whole.Play(last);
        for (var frame = first; frame < last; frame += 0.7f)
        {
            played.Evaluate(frame, playing: true);
        }

        played.Evaluate(last, playing: false);
        AssertSame(whole, played.Physics);
        played.Evaluate(last, playing: false);
        AssertSame(whole, played.Physics);

        whole.Jump(last + 1);
        played.Evaluate(last + 1, playing: false);
        AssertSame(whole, played.Physics);
    }

    /// <summary>More than a second late, or sought: physics begins anew there instead of going all the way.</summary>
    [Fact]
    public void LateOrSought_BeginsAnew()
    {
        var there = new ProjectPlayer(ProjectFiles.Load("physics_2"));
        there.Evaluate(200, playing: true);

        var late = new ProjectPlayer(ProjectFiles.Load("physics_2"));
        late.Evaluate(100, playing: true);
        late.Evaluate(200, playing: true);
        AssertSame(there, late);

        var sought = new ProjectPlayer(ProjectFiles.Load("physics_2"));
        sought.Evaluate(190, playing: true);
        sought.Jump();
        sought.Evaluate(200, playing: true);
        AssertSame(there, sought);

        var back = new ProjectPlayer(ProjectFiles.Load("physics_2"));
        back.Evaluate(210, playing: true);
        back.Evaluate(200, playing: true);
        AssertSame(there, back);

        // While it is stopped the user goes from frame to frame; each is a place of its own.
        var stopped = new ProjectPlayer(ProjectFiles.Load("physics_2"));
        stopped.Evaluate(199, playing: false);
        stopped.Evaluate(200, playing: false);
        AssertSame(there, stopped);

        // To stop, to look and to go on changes nothing.
        there.Evaluate(200, playing: false);
        AssertSame(there, stopped);
        var (goesOn, paused) = (there, new ProjectPlayer(ProjectFiles.Load("physics_2")));
        paused.Evaluate(200, playing: true);
        goesOn.Evaluate(210.5, playing: true);
        paused.Evaluate(210.5, playing: true);
        AssertSame(goesOn, paused);
    }

    /// <summary>The numbers that effects get, without drawing. See also ProjectPlayTests.EffectTime_PlayingAndStopped.</summary>
    [Fact]
    public void Times_PlayingAndStopped()
    {
        var clock = 50.0;
        var player = new ProjectPlayer(ProjectFiles.Load("move_basic"), PhysicsMode.Off, () => clock);
        Assert.Equal((2, 1 / 30f, null), Times(player.Evaluate(60, playing: true)));
        clock += 7;
        Assert.Equal((61.5f / 30, 1.5f / 30, null), Times(player.Evaluate(61.5, playing: true)));
        Assert.Equal((61.5f / 30, 0, null), Times(player.Evaluate(61.5, playing: true)));
        clock += 0.25;
        Assert.Equal((61.5f / 30, 0, new ClockTime(7.25f, 0.25f)), Times(player.Evaluate(61.5, playing: false)));
        clock += 0.5;
        Assert.Equal((61.5f / 30, 0, new ClockTime(7.75f, 0.5f)), Times(player.Evaluate(61.5, playing: false)));
        Assert.Equal((0, 1 / 30f, null), Times(player.Evaluate(0, playing: true)));

        static (float, float, ClockTime?) Times(FrameState state) => (state.Time, state.Elapsed, state.Clock);
    }

    private static void AssertSame(ProjectPlayer expected, ProjectPlayer actual) => AssertSame(expected.Physics, actual.Physics);

    private static void AssertSame(ProjectPhysics expected, ProjectPhysics actual)
    {
        foreach (var (one, other) in expected.Project.Models.Zip(actual.Project.Models))
        {
            Assert.Equal(one.Model.Worlds.ToArray(), other.Model.Worlds.ToArray());
        }
    }

    /// <summary>A project with other settings than those in its file.</summary>
    internal static Project Open(string name, Func<PmmSettings, PmmSettings> change)
    {
        var path = ProjectFiles.PathOf(name);
        var loader = new ProjectLoader(path, new AssetLocator(PmmFiles.Recording, path));
        var document = loader.ReadDocument();
        return loader.Build(document with { Settings = change(document.Settings) });
    }
}
