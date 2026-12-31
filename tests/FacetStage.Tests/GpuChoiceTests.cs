using System.Collections.Concurrent;
using System.Drawing;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>
/// Which graphics card is used in a PC that has two, and that the user is told when it is the slow one. The cards are made up: whichever works is Windows' software renderer, and no device is
/// really lost.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class GpuChoiceTests(GpuFixture gpu)
{
    private const int Refused = unchecked((int)0x887A0005), TooOld = unchecked((int)0x887A0004);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <param name="id">Windows can give the same card another one after its driver has changed.</param>
    private sealed class Card(string name, long id)
    {
        public long Id { get; set; } = id;

        /// <summary>What it answers; 0 when it works.</summary>
        public int Code { get; set; }

        /// <summary>Off: Windows does not list it.</summary>
        public bool IsThere { get; set; } = true;

        /// <summary>How often it was tried.</summary>
        public int Tries { get; private set; }

        public GpuAdapter Listed => new(Id, name, () =>
        {
            Tries++;
            if (Code != 0)
            {
                return (null, null, Code);
            }

            foreach (var warp in GpuDevice.Warp())
            {
                return warp.Open();
            }

            throw new InvalidOperationException("No software renderer.");
        });
    }

    private readonly Card _fast = new("Fast", 1), _slow = new("Slow", 2);
    private int _lists;

    /// <summary>What happens when Windows is asked for its cards, with how often it was.</summary>
    private Action<int>? _listing;

    private IEnumerable<GpuAdapter> Cards()
    {
        _listing?.Invoke(++_lists);
        foreach (var card in new[] { _fast, _slow }.Where(card => card.IsThere))
        {
            yield return card.Listed;
        }
    }

    private Gpu Open()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        return Gpu.Create(debug: true, Cards);
    }

    [Theory]
    [InlineData(0, true, "Fast", null)]
    [InlineData(Refused, true, "Slow", Refused)]

    // One that never could do it is no loss, and starting again would not help.
    [InlineData(TooOld, true, "Slow", null)]

    // Nobody knows of it.
    [InlineData(0, false, "Slow", null)]
    public void Start_SaysWhatWasPassedOver(int code, bool isThere, string name, int? passedOver)
    {
        (_fast.Code, _fast.IsThere) = (code, isThere);
        using var own = Open();
        Assert.Equal((name, passedOver is { } why ? new PassedOverCard("Fast", why) : null), (own.AdapterName, own.PassedOver));
    }

    [Fact]
    public void Start_NothingWorks_SaysWhy()
    {
        _slow.Code = TooOld;
        _fast.Code = TooOld;
        Assert.Equal(GpuProblem.NoAdapter, Assert.Throws<GpuException>(Open).Problem);
        _fast.Code = Refused;
        Assert.Contains("0x887A0005", Assert.Throws<GpuException>(Open).Message);
    }

    /// <summary>While the card in use may come back the other one is not even tried. Only when it is asked for that is taken, and it is known what is missing.</summary>
    [Theory]
    [InlineData(Refused, true)]
    [InlineData(TooOld, true)]
    [InlineData(0, false)]
    public void Reopen_WaitsForTheSameCard(int code, bool isThere)
    {
        var own = Open();
        (_fast.Code, _fast.IsThere) = (code, isThere);
        Assert.Throws<GpuException>(() => own.Reopen(mayBeAnother: false));
        Assert.Throws<GpuException>(() => own.Reopen(mayBeAnother: false));
        Assert.Equal(0, _slow.Tries);
        using (var other = own.Reopen(mayBeAnother: true))
        {
            Assert.Equal(("Slow", new PassedOverCard("Fast", code)), (other.AdapterName, other.PassedOver));

            // It goes on with this one when that is lost, and what is missing is still missing.
            (_fast.Code, _fast.IsThere) = (0, true);
            using var again = other.Reopen(mayBeAnother: false);
            Assert.Equal(("Slow", new PassedOverCard("Fast", code)), (again.AdapterName, again.PassedOver));

            // The fast one is taken as soon as any may be, and then nothing is missing.
            using var last = again.Reopen(mayBeAnother: true);
            Assert.Equal(("Fast", null), (last.AdapterName, last.PassedOver));
        }

        // The slow one is gone, and the fast one is there: no loss.
        _fast.Code = Refused;
        var slow = Open();
        (_fast.Code, _slow.IsThere) = (0, false);
        using var better = slow.Reopen(mayBeAnother: true);
        Assert.Equal("Fast", better.AdapterName);
        Assert.Null(better.PassedOver);
    }

    [Fact]
    public void Reopen_KnowsTheCardAfterItsDriverHasChanged()
    {
        var own = Open();
        _fast.Id = 77;
        using var again = own.Reopen(mayBeAnother: false);
        Assert.Equal(("Fast", null), (again.AdapterName, again.PassedOver));
    }

    [Fact]
    public void Reopen_WithOnlyOneCard_IsAsBefore()
    {
        _slow.IsThere = false;
        var own = Open();
        _fast.Code = Refused;
        foreach (var isLast in new[] { false, true })
        {
            Assert.Contains("0x887A0005", Assert.Throws<GpuException>(() => own.Reopen(isLast)).Message);
        }

        _fast.Code = 0;
        using var again = own.Reopen(mayBeAnother: false);
        Assert.Equal(("Fast", null), (again.AdapterName, again.PassedOver));
    }

    private sealed class Screen : IPlayerScreen
    {
        private int _count;

        /// <summary>Whether the device seems to be lost with the next picture.</summary>
        public volatile bool Loses;

        public Size? WaitForTurn()
        {
            Thread.Sleep(2);
            return new Size(64, 36);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            renderer.Render(state);
            if (Loses)
            {
                Loses = false;
                throw Lost();
            }

            Interlocked.Increment(ref _count);
        }

        public void Dispose()
        {
        }

        public void WaitForPictures(int count)
        {
            var until = Volatile.Read(ref _count) + count;
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _count) >= until, Patience), "No pictures.");
        }
    }

    private static GpuException Lost() => new("GPUが使えなくなりました。") { Problem = GpuProblem.DeviceLost };

    /// <summary>As on 28 December: the fast card is away for some seconds. The film waits for it, and only when it does not come back at all goes on with the other one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Session_WaitsForTheCard_BeforeItTakesAnother(bool comesBack)
    {
        using var folder = new TempFolder();
        using var own = Open();
        var screen = new Screen();
        using var session = new PlayerSession(own, _ => screen, () => new ProjectPlayTests.Mute()) { ReopenPause = 5 };
        var (told, cards) = (new ConcurrentQueue<bool>(), new ConcurrentQueue<Gpu>());
        session.GpuLost += told.Enqueue;
        session.Reopened += cards.Enqueue;
        Assert.Equal(Opening.Done, (await session.Open(ProjectPlayTests.Write(folder, "a"), folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken)).Outcome);
        var project = session.Project;
        _listing = count => _fast.IsThere = comesBack && count > 5;
        (_fast.IsThere, _lists) = (false, 0);
        screen.Loses = true;
        Assert.True(SpinWait.SpinUntil(() => !told.IsEmpty, Patience));
        Assert.Equal([true], told);
        screen.WaitForPictures(2);
        Assert.Same(project, session.Project);
        Assert.Equal(comesBack ? (6, 0) : (20, 1), (_lists, _slow.Tries));
        Assert.Equal(session.Gpu, Assert.Single(cards));
        Assert.Equal(comesBack ? ("Fast", null) : ("Slow", new PassedOverCard("Fast", 0)), (session.Gpu.AdapterName, session.Gpu.PassedOver));
        session.Dispose();
        Assert.Null(session.Failure);
        Assert.Empty(session.Gpu.DebugErrors);
    }

    /// <summary>The window says which card it is, that it may be slow, and what helps: when the program starts, and after a loss; and in the list of warnings as long as it is so.</summary>
    [Fact]
    public void Window_TellsOfTheSlowCard()
    {
        using var folder = new TempFolder();
        folder.Write(@"MMD\MikuMikuDance.exe", []);
        folder.Write(@"MMD\Data\a.txt", []);
        _fast.Code = Refused;
        using var own = Open();
        using var window = new PlayerWindow(own, Path.Combine(folder.Path, "設定", "settings.json"), null, Path.Combine(folder.Path, "MMD"));
        window.WaitUntil(form => form.Notice.Message.Length > 0);
        var text = window.Get(form => form.Notice.Message);
        Assert.All(["「Slow」", "「Fast」", "遅い", "起動し直す", "0x887A0005"], part => Assert.Contains(part, text));
        Assert.Contains(text, window.Get(form => form.WarningList.Text));

        // Once is enough; the list still has it.
        window.Do(form => form.Notice.Clear());
        window.Open(ProjectPlayTests.Write(folder, "a"));
        Assert.Contains(text, window.Get(form => form.WarningList.Text));

        // This one is lost, too, and comes back.
        window.AtNextPicture((_, _) => throw Lost());
        window.WaitUntil(form => form.Notice.Message.Contains("つなぎ直した"));
        Assert.Contains(text, window.Get(form => form.Notice.Message));

        // Lost once more at once: with the next project the fast one is there again.
        window.WaitForPictures(1);
        window.AtNextPicture((_, _) => throw Lost());
        window.WaitUntil(form => form.StartText.Length > 0);
        _fast.Code = 0;
        window.Do(form => form.Notice.Clear());
        window.Open(ProjectPlayTests.Write(folder, "b"));
        Assert.Equal("Fast", window.Session.Gpu.AdapterName);
        Assert.DoesNotContain("Slow", window.Get(form => form.WarningList.Text));
    }

    /// <summary>The fast card was in use, and is gone for good.</summary>
    [Fact]
    public void Window_TellsWhenItGoesOnWithTheSlowCard()
    {
        using var folder = new TempFolder();
        folder.Write(@"MMD\MikuMikuDance.exe", []);
        folder.Write(@"MMD\Data\a.txt", []);
        using var own = Open();
        using var window = new PlayerWindow(own, Path.Combine(folder.Path, "設定", "settings.json"), null, Path.Combine(folder.Path, "MMD"));
        window.Open(ProjectPlayTests.Write(folder, "a"));
        Assert.Equal("", window.Get(form => form.WarningList.Text));
        _fast.Code = Refused;
        window.AtNextPicture((_, _) => throw Lost());
        window.WaitUntil(form => form.Notice.Message.Contains("つなぎ直した"));
        Assert.All(["「Slow」", "「Fast」", "遅い", "起動し直す"], part => Assert.Contains(part, window.Get(form => form.Notice.Message)));
        Assert.Contains("「Slow」", window.Get(form => form.WarningList.Text));
        window.WaitForPictures(2);
    }
}
