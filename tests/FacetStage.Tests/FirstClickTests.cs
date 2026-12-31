using System.Runtime.InteropServices;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>A click on a window that is not in front brings it there, and does what it does otherwise: nobody has to click twice.</summary>
[Collection(GpuCollection.Name)]
public sealed class FirstClickTests(GpuFixture gpu) : IDisposable
{
    /// <summary>What a window answers to WM_MOUSEACTIVATE: with these two the click itself is thrown away.</summary>
    private const int ActivateAndEat = 2, NoActivateAndEat = 4;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// Windows Forms throws the click away only when it finds the mouse over the menu, so the menus are put below it for that long, in a window that is never seen. A menu as Windows Forms has it shows
    /// that the test can tell.
    /// </summary>
    [Fact]
    public void Menu_FirstClick_Counts()
    {
        using var window = Opened();
        var effects = EffectFormTests.Show(window);
        window.Do(form =>
        {
            using var plain = new MenuStrip();
            plain.Items.Add("a");
            Assert.Equal(ActivateAndEat, AnswerBelowMouse(plain));
            Assert.Equal((1, 1), (AnswerBelowMouse(form.Menu), AnswerBelowMouse(effects.Bar)));
        });
    }

    /// <summary>Everything else in the windows that stay open beside each other.</summary>
    [Fact]
    public void Parts_FirstClick_Counts()
    {
        using var window = Opened();
        EffectFormTests.Show(window);
        window.Run(Command.EffectLog);
        window.Do(form =>
        {
            Control[] windows = [form, .. form.OwnedForms];
            Assert.Equal(3, windows.Length);
            var parts = windows.SelectMany(All).Where(part => part.IsHandleCreated).ToArray();
            var answers = parts.Select(part => (Kind: $"{part.FindForm()!.GetType().Name}: {part.GetType().Name}", Answer: Ask(part))).Distinct().ToArray();
            TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, answers.Order().Select(answer => $"{answer.Kind} {answer.Answer}")));
            Assert.Contains(answers, answer => answer.Kind.EndsWith(nameof(PictureArea), StringComparison.Ordinal));
            Assert.Contains(answers, answer => answer.Kind.EndsWith(nameof(TimelineView), StringComparison.Ordinal));
            Assert.DoesNotContain(answers, answer => answer.Answer is ActivateAndEat or NoActivateAndEat);
        });

        static IEnumerable<Control> All(Control part) => [part, .. part.Controls.Cast<Control>().SelectMany(All)];
    }

    private static int AnswerBelowMouse(MenuStrip menu)
    {
        var (parent, place) = (menu.Parent, menu.Bounds);
        var at = GetMessagePos();
        var mouse = new System.Drawing.Point((short)(at & 0xFFFF), (short)(at >> 16));
        using var hidden = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Size = new(400, 100) };
        hidden.Controls.Add(menu);

        // As long as the window is not seen, Windows Forms keeps its parts elsewhere.
        SetParent(menu.Handle, hidden.Handle);
        hidden.PerformLayout();
        hidden.Location = mouse - new System.Drawing.Size(menu.Left + (menu.Width / 2), menu.Top + (menu.Height / 2));
        try
        {
            Assert.False(hidden.Visible);
            Assert.True(menu.ClientRectangle.Contains(menu.PointToClient(mouse)), $"{menu.Bounds} {mouse} {menu.PointToClient(mouse)}");
            return Ask(menu);
        }
        finally
        {
            hidden.Controls.Remove(menu);
            if (parent is not null)
            {
                parent.Controls.Add(menu);
                menu.Bounds = place;
            }
        }
    }

    private static int Ask(Control part)
    {
        const int mouseActivate = 0x21, leftDown = 0x201, client = 1;
        return (int)SendMessageW(part.Handle, mouseActivate, part.TopLevelControl!.Handle, (leftDown << 16) | client);
    }

    private PlayerWindow Opened()
    {
        var window = new PlayerWindow(gpu.Gpu, Path.Combine(_folder.Path, "settings.json"));
        window.Open(EffectFormTests.Project(_folder, "p", ("a.pmd", 1)));
        return window;
    }

    [DllImport("user32.dll")]
    private static extern uint GetMessagePos();

    [DllImport("user32.dll")]
    private static extern nint SetParent(nint window, nint parent);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint w, nint l);
}
