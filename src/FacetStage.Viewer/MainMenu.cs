using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>MMD's menus in their order, with ベイク of our own in that of physics, and one of our own at the end. What this program does not do is grey, and says why below the mouse.</summary>
internal sealed class MainMenu : FirstClickMenu
{
    /// <summary>Null is a line.</summary>
    private static readonly (Func<string> Name, Command?[] Items)[] Menus =
    [
        (() => Texts.FileMenu,
        [
            Command.New, Command.Open, Command.Save, Command.SaveAs, null, Command.ExportFilm, Command.ExportPicture, null, Command.LoadPose, Command.SavePose, null,
            Command.LoadMotion, Command.SaveMotion, null, Command.LoadSound, Command.SoundWhenStepping, Command.SilenceSound, null, Command.KeepLastFolder, null, Command.Quit,
        ]),
        (() => Texts.EditMenu,
        [
            Command.EnterValues, Command.ZeroAngles, null, Command.RemoveNeedlessKeys, null, Command.SelectCameraKeys, Command.SelectLightKeys, Command.SelectSelfShadowKeys,
            Command.SelectGravityKeys, Command.SelectAccessoryKeys, null, Command.CorrectCameraKeys, null, Command.SelectBoneKeys, Command.SelectMorphKeys, Command.SelectDisplayKeys, null,
            Command.PasteToFrame, null, Command.InsertFrame, Command.RemoveFrame, Command.InsertMorphFrame, Command.RemoveMorphFrame, null, Command.CorrectBoneKeys,
            Command.CorrectMorphKeys, null, Command.AddCentreBias,
        ]),
        (() => Texts.ViewMenu,
        [
            Command.OutputSize, null, Command.OtherWindow, Command.OtherWindowOnTop, null, Command.FollowCamera, null, Command.ShowInformation, Command.ShowAxes, null,
            Command.ShowGroundShadow, Command.GroundShadowColor, Command.GroundShadowTransparent, null, Command.Translucent, Command.HideModel, null, Command.EdgeSize, Command.EdgeColor,
            null, Command.Antialiasing, null, Command.Mipmaps, null, Command.ShowSelfShadow, null, Command.Wireframe, null, Command.FullScreen, null, Command.RateUnlimited,
            Command.Rate30, Command.Rate60, null, Command.SaveEnergy,
        ]),
        (() => Texts.BackgroundMenu,
        [
            Command.EditAccessories, Command.DrawOrder, Command.CalculationOrder, null, Command.BlackBackground, null, Command.LoadFilm, Command.LoadPicture, null, Command.ShowFilm,
            Command.ShowPicture, null, Command.CaptureOff, Command.Capture1, Command.Capture2, Command.Capture3,
        ]),
        (() => Texts.MorphMenu,
        [
            Command.RemoveLipKeys, Command.LipSync, Command.ShiftLipKeys, null, Command.RemoveEyeKeys, Command.Blink, null, Command.RemoveBrowKeys, null, Command.ResetMorphs, null,
            Command.RegisterMorphs,
        ]),
        (() => Texts.PhysicsMenu,
        [
            Command.PhysicsOnOff, Command.PhysicsAlways, Command.PhysicsTrace, Command.PhysicsNone, null, Command.OnOffWhilePlaying, null, Command.ShowBodies, null,
            Command.GravitySettings, Command.ResetBodies, null, Command.PhysicsFloor, null, Command.SelectPhysicsBones, Command.SelectPhysicsKeys, Command.ConvertPhysicsKeys, Command.Bake, null,
            Command.AboutPhysics,
        ]),
        (() => Texts.KinectMenu,
        [
            Command.Kinect, null, Command.KinectCapture, null, Command.KinectMirror, Command.KinectLostBones, Command.KinectDepth, null, Command.KinectFile,
        ]),
        (() => Texts.HelpMenu,
        [
            Command.EnglishMode, null, Command.EnglishNames, Command.ToonTextures, Command.EditPhysics, null, Command.SaveExtendedModel, null, Command.ReloadTextures, null, Command.About,
        ]),
        (() => Texts.EffectMenu,
        [
            Command.AssignEffects, null, Command.UseEffects, Command.RefreshEffects, Command.SaveAssignment, null, Command.UpdateEffects, Command.EffectLog, null, Command.AboutEffects,
        ]),
        (() => Texts.SettingsMenu, [Command.ChooseMmd, Command.PlaybackOnly]),
    ];

    private readonly CommandTable _commands;
    private readonly Func<Command, bool> _isSwitched;
    private readonly Dictionary<Command, ToolStripMenuItem> _items = [];

    /// <summary>What only opens others.</summary>
    private readonly List<(ToolStripMenuItem Item, Func<string> Name)> _titles = [];

    /// <param name="edit">Gives the project that is open, or null; asked whenever a menu is opened.</param>
    /// <param name="isSwitched">Says what is on that belongs to no project.</param>
    public MainMenu(CommandTable commands, Func<EditSession?> edit, Func<Command, bool> isSwitched)
    {
        (_commands, _isSwitched) = (commands, isSwitched);
        Dock = DockStyle.Top;

        // In a narrow window the last ones go behind an arrow.
        CanOverflow = true;
        this.Says(_ =>
        {
            foreach (var (command, item) in _items)
            {
                item.Text = Texts.NameOf(command);
            }

            _titles.ForEach(title => title.Item.Text = title.Name());
        });
        foreach (var (name, items) in Menus)
        {
            var menu = new ToolStripMenuItem(name()) { Overflow = ToolStripItemOverflow.AsNeeded };
            Fill(menu, items);
            menu.DropDownOpening += (_, _) => Show(edit());
            Items.Add(menu);
            _titles.Add((menu, name));
        }
    }

    /// <summary>It has the keys: after Alt or F10, or as one of its menus is open.</summary>
    public bool IsActive { get; private set; }

    public ToolStripMenuItem ItemOf(Command command) => _items[command];

    /// <summary>What is possible now, and what is switched on.</summary>
    public void Show(EditSession? edit)
    {
        foreach (var (command, item) in _items)
        {
            (item.Enabled, item.ToolTipText) = (_commands.CanRun(command), _commands.IsAttached(command) ? null : Texts.NotYet(command));
            item.Checked = IsOn(command, edit?.Document);
        }
    }

    /// <summary>What a menu says of the project, also when it cannot be changed here.</summary>
    public bool IsOn(Command command, PmmDocument? document) => command == Command.SaveAssignment || _isSwitched(command) || (document?.Settings is { } settings && command switch
    {
        Command.ShowInformation => settings.ShowsInformation,
        Command.ShowAxes => settings.ShowsAxes,
        Command.ShowGroundShadow => settings.ShowsGroundShadow,
        Command.GroundShadowTransparent => settings.IsGroundShadowTransparent,
        Command.ShowSelfShadow => settings.ShowsSelfShadow,
        Command.RateUnlimited => settings.FrameRate is <= 0 or > 60,
        Command.Rate30 => settings.FrameRate == 30,
        Command.Rate60 => settings.FrameRate == 60,
        Command.BlackBackground => settings.HasBlackBackground,
        Command.ShowFilm => settings.Film.IsShown,
        Command.ShowPicture => settings.Picture.IsShown,
        Command.CaptureOff => settings.ScreenCapture == 0,
        Command.Capture1 => settings.ScreenCapture == 1,
        Command.Capture2 => settings.ScreenCapture == 2,
        Command.Capture3 => settings.ScreenCapture == 3,
        Command.PhysicsNone => settings.PhysicsMode == 0,
        Command.PhysicsAlways => settings.PhysicsMode == 1,
        Command.PhysicsOnOff => settings.PhysicsMode == 2,
        Command.PhysicsTrace => settings.PhysicsMode == 3,
        Command.PhysicsFloor => settings.HasPhysicsFloor,
        _ => false,
    });

    protected override void OnMenuActivate(EventArgs e)
    {
        IsActive = true;
        base.OnMenuActivate(e);
    }

    protected override void OnMenuDeactivate(EventArgs e)
    {
        IsActive = false;
        base.OnMenuDeactivate(e);
    }

    private static string KeyShown(Command command) => command switch
    {
        // The others have it in their name, as in MMD.
        Command.New => "Ctrl+N",
        Command.Open => "Ctrl+O",
        Command.Save => "Ctrl+S",
        Command.UseEffects => "Ctrl+Shift+E",
        _ => "",
    };

    private void Fill(ToolStripMenuItem menu, Command?[] items)
    {
        var place = menu.DropDownItems;
        foreach (var item in items)
        {
            if (item == Command.EnglishNames)
            {
                // MMD has those from here on in a menu of their own.
                var inner = new ToolStripMenuItem(Texts.ModelMenu);
                _titles.Add((inner, () => Texts.ModelMenu));
                menu.DropDownItems.Add(inner);
                place = inner.DropDownItems;
            }

            place.Add(item is { } command ? ItemFor(command) : new ToolStripSeparator());
            if (item == Command.SaveExtendedModel)
            {
                place = menu.DropDownItems;
            }
        }
    }

    private ToolStripMenuItem ItemFor(Command command)
    {
        var item = new ToolStripMenuItem(Texts.NameOf(command), null, (_, _) => _commands.Run(command)) { Tag = command, ShortcutKeyDisplayString = KeyShown(command) };
        _items.Add(command, item);
        return item;
    }
}
