namespace FacetStage.Viewer;

/// <summary>
/// All that the user can ask for in the menus, by a button or by a key; the three share it. In the order of MMD's menus, with <see cref="Bake"/> of our own among them. What one does is attached in <see cref="CommandTable"/>; until
/// then it is grey.
/// </summary>
internal enum Command
{
    // ファイル
    New, Open, Save, SaveAs, ExportFilm, ExportPicture, LoadPose, SavePose, LoadMotion, SaveMotion, LoadSound, SoundWhenStepping, SilenceSound, KeepLastFolder, Quit,

    // 編集
    EnterValues, ZeroAngles, RemoveNeedlessKeys, SelectCameraKeys, SelectLightKeys, SelectSelfShadowKeys, SelectGravityKeys, SelectAccessoryKeys, CorrectCameraKeys, SelectBoneKeys,
    SelectMorphKeys, SelectDisplayKeys, PasteToFrame, InsertFrame, RemoveFrame, InsertMorphFrame, RemoveMorphFrame, CorrectBoneKeys, CorrectMorphKeys, AddCentreBias,

    // 表示
    OutputSize, OtherWindow, OtherWindowOnTop, FollowCamera, ShowInformation, ShowAxes, ShowGroundShadow, GroundShadowColor, GroundShadowTransparent, Translucent, HideModel, EdgeSize,
    EdgeColor, Antialiasing, Mipmaps, ShowSelfShadow, Wireframe, FullScreen, RateUnlimited, Rate30, Rate60, SaveEnergy,

    // 背景
    EditAccessories, DrawOrder, CalculationOrder, BlackBackground, LoadFilm, LoadPicture, ShowFilm, ShowPicture, CaptureOff, Capture1, Capture2, Capture3,

    // 表情
    RemoveLipKeys, LipSync, ShiftLipKeys, RemoveEyeKeys, Blink, RemoveBrowKeys, ResetMorphs, RegisterMorphs,

    // 物理演算
    PhysicsOnOff, PhysicsAlways, PhysicsTrace, PhysicsNone, OnOffWhilePlaying, ShowBodies, GravitySettings, ResetBodies, PhysicsFloor, SelectPhysicsBones, SelectPhysicsKeys,
    ConvertPhysicsKeys, Bake, AboutPhysics,

    // ﾓｰｼｮﾝｷｬﾌﾟﾁｬ
    Kinect, KinectCapture, KinectMirror, KinectLostBones, KinectDepth, KinectFile,

    // ヘルプ
    EnglishMode, EnglishNames, ToonTextures, EditPhysics, SaveExtendedModel, ReloadTextures, About,

    // MMEffect
    AssignEffects, UseEffects, RefreshEffects, SaveAssignment, UpdateEffects, EffectLog, AboutEffects,

    // Our own menu
    ChooseMmd, PlaybackOnly,

    // Buttons and keys that stand in no menu of MMD
    Undo, Redo, Play, Register, Copy, Paste, Delete, SelectAllBones, SelectUnregistered, KeepFrame, GoToKept, FineShadow, LocalOrGlobal, Transparent, NextModel, PreviousModel, SwitchMode,
    AutomaticCurves, NextFrame, PreviousFrame, NextKey, KeyBefore, FirstFrame, LastFrame, BoneAbove, BoneBelow, ViewFront, ViewBack, ViewTop, ViewBottom, ViewLeft, ViewRight,
    ViewCamera, ShowCurrentFrame, PasteMirrored, SelectColumns, SelectRange, ScaleRange,
    SelectBones, SelectBox, TurnBones, MoveBones, LookAtModel, LookAtBone,

    // The panels below the picture
    CopyPose, PastePose, PastePoseMirrored, ResetBones, WithPhysics, RegisterEyes, RegisterLips, RegisterBrows, RegisterOtherMorph, LoadModel, RemoveModel, ShowModel, ModelShadow,
    AdditiveModel, OuterParent, IkOn, IkOff, RegisterDisplay, CopyCurve, PasteCurve, StraightCurve,

    // Those of the camera mode
    ResetCamera, Perspective, RegisterCamera, ResetLight, RegisterLight, ShadowOff, ShadowMode1, ShadowMode2, RegisterSelfShadow, LoadAccessory, RemoveAccessory, ShowAccessory,
    AccessoryShadow, AdditiveAccessory, RegisterAccessory,
}
