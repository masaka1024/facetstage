# FacetStage

*[English below](#facetstage-english)*

FacetStageは、MikuMikuDance（MMD）の作品（PMM）を開き、編集し、動画に書き出せる、Windows用のプログラムです。C#とDirectX 12で、一から作りました。

> **公式のMMDではありません。** MMDやMME（MikuMikuEffect）を作った方とは関係のない、個人が作った別のプログラムです。MMDやMMEの作者の方へは問い合わせないでください。

> **試用版です。** 今のところ、作者のPC1台（グラフィックボードはAMD）でしか試していません。大事な作品は、先に控えを取ってから開いてください。

## できること

- MMDの作品（PMM）を開き、編集し、MMDでも開ける形で保存する
- モデル（PMD、PMX）、モーション（VMD）、ポーズ（VPD）、アクセサリ（X、VAC）、曲（WAV）を読む
- MME用のエフェクト（`.fx`）を、MMEなしで描く。[ray-mmd](https://github.com/ray-cast/ray-mmd) 1.5.2も使える
- MP4、AVI、連番PNGに書き出す
- 髪や服の揺れ（物理演算）をキーに変える「ベイク」。PCの違いで揺れが変わるのを防げる
- 表情やカメラの編集も「元に戻す」で戻せる
- 画面は日本語と英語

できないことは、[使い方](使い方.md)の8章にあります。

### 試したエフェクト

本物のMMDとMMEで同じ場面を撮り、絵を見比べた物です。どれも一部の場面だけなので、ほかの使い方では違う所があるかもしれません。

- ray-mmd 1.5.2
- そぼろ氏の次の47種
  - 光：AutoLuminous3、AutoLuminous4、KeyLuminous3、ObjectLuminous、PanelLight、SpotLight 2.0
  - 影：ExcellentShadow、ExcellentShadow2、AbsoluteShadow、SvSSAO
  - カメラとぶれ：SvDOF2、XDOF、TrueCamera、TrueCameraLX、MotionBlur、MotionBlur2、MotionBlur3、GhostMotion、CheapLens、FishEye、FishEye2
  - 画面の色と加工：Diffusion6、Diffusion7、ColorShift、GaussianVariable、NL-Means、ShapeMosaic、NightFog、BlackOut3、Invert4
  - 天気：Blizzard、WorldSnow、TexSnowLite、RainLite、SnowCovor2
  - そのほか：BaseSet、Clone3、Clone4、Kamitachi（かまいたち）、Map、Oppai、Plastic、PostAlphaEye、Rule_of_Thirds（三分割法）、Stealth、StencilClear、VisionView

配布されたままでは見比べられなかった物が、いくつかあります。

- **Clone3**：試したMME 0.37では読み込めませんでした。1行だけ変えた写しで見比べました。FacetStageでは、配布されたままで使えます
- **VisionView**：試したPCでは、MMDの側の絵が崩れました。3か所変えた写しで見比べました
- **SpotLight 2.0**：付属の作成ツールは使わず、ひな形から手で組み立てた物で見比べました
- **ObjectLuminous**：中の`OL_SimpleSelect.fx`は、MMEでもFacetStageでも読み込めません。ほかのファイルで見比べました
- **Oppai**：人のモデルではなく、単純な柱の形で見比べました

エフェクトは入っていません。FacetStageで使って困ったことは、エフェクトの作者の方ではなく、このページの「Issues」へお願いします。

## 必要な物

- Windows 10か11（64ビット）
- DirectX 12が動くグラフィックボード
- MMDのフォルダー（作品が使うモデルや曲を探すため）。MMDは、作者の公式サイト「VPVP」で配られています

モデル、曲、MMD、MME、ray-mmdは入っていません。それぞれの配布元の決まりに従って、ご自分で用意してください。

## 使い始める

1. このページの「Releases」からZIPを取り、全部を展開します。
2. `FacetStage.exe`をダブルクリックします。

署名がないため、Windowsの警告が出ることがあります。意味と確かめ方は、[使い方](使い方.md)の1章にあります。

## 意見をください

とくに、**Blender、Mayaなど、ほかの動画やモーションのソフトを使っている方の意見**を探しています。今の画面と操作はMMDに合わせてあり、「分かりにくい」という声があるためです。集まった意見をもとに、画面を変えたり、数種類から選べるようにしたりすることを考えています。

「Issues」に、使いにくい所と不具合の受け付け欄があります。うまくまとまっていなくてもかまいません。日本語でも英語でもどうぞ。

個人が空いた時間に作っています。**返事や修正は、お約束できません。** ご了承ください。

## ソースから作る

[.NET 10のSDK](https://dotnet.microsoft.com/download)が要ります。

```powershell
dotnet build FacetStage.slnx -c Release
dotnet run --project src/FacetStage.App -c Release
```

作りとテストの説明は、[docs/開発.md](docs/開発.md)にあります。

## 使用条件

[MITライセンス](LICENSE)です。自由に使い、直し、配れます。ただし、保証はありません。

使っているほかの方の部品と、その決まりは、[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)にあります。

このプログラムは、作者がAI（AnthropicのClaude）と一緒に作りました。

---

# FacetStage (English)

FacetStage is a Windows program that opens, edits and saves MikuMikuDance (MMD) projects (PMM) and turns them into videos. It was written from scratch in C# with DirectX 12.

> **This is not an official product.** It is made by an individual and has nothing to do with the authors of MMD or MME (MikuMikuEffect). Please do not ask them for help with it.

> **This is a trial version.** So far it has been tried on one PC only, the author's, with an AMD graphics card. Please make a copy of important projects before opening them.

## What it does

- Opens and edits MMD projects (PMM), and saves them so that MMD can open them
- Reads models (PMD, PMX), motions (VMD), poses (VPD), accessories (X, VAC) and sound (WAV)
- Draws effects made for MME (`.fx`) without MME, including [ray-mmd](https://github.com/ray-cast/ray-mmd) 1.5.2
- Writes MP4, AVI and numbered PNG pictures
- Bakes the physics of hair and clothes into keys, so that it moves the same on every PC
- Undoes edits of expressions and cameras as well
- Speaks Japanese and English

What it cannot do is in chapter 8 of the [guide](使い方.md) (the English part follows the Japanese one).

### Effects that were tried

The same scenes were recorded with the real MMD and MME, and the pictures compared. Only some scenes were, so other uses may still look different.

- ray-mmd 1.5.2
- 47 by Sovoro:
  - Light: AutoLuminous3, AutoLuminous4, KeyLuminous3, ObjectLuminous, PanelLight, SpotLight 2.0
  - Shadow: ExcellentShadow, ExcellentShadow2, AbsoluteShadow, SvSSAO
  - Camera and blur: SvDOF2, XDOF, TrueCamera, TrueCameraLX, MotionBlur, MotionBlur2, MotionBlur3, GhostMotion, CheapLens, FishEye, FishEye2
  - Colour and picture: Diffusion6, Diffusion7, ColorShift, GaussianVariable, NL-Means, ShapeMosaic, NightFog, BlackOut3, Invert4
  - Weather: Blizzard, WorldSnow, TexSnowLite, RainLite, SnowCovor2
  - Others: BaseSet, Clone3, Clone4, Kamitachi, Map, Oppai, Plastic, PostAlphaEye, Rule_of_Thirds, Stealth, StencilClear, VisionView

Some could not be compared as they are published:

- **Clone3**: MME 0.37 could not load it, so a copy with one line changed was compared. FacetStage takes it as it is published
- **VisionView**: the picture of MMD was broken on the PC used, so a copy changed in three places was compared
- **SpotLight 2.0**: put together by hand from its template, without the tool that comes with it
- **ObjectLuminous**: neither MME nor FacetStage can load its `OL_SimpleSelect.fx`, so another of its files was used
- **Oppai**: compared on a plain pillar, not on a model of a person

No effects are included. If one gives trouble in FacetStage, please write under "Issues" here and do not ask the author of the effect.

## What you need

- Windows 10 or 11 (64 bit)
- A graphics card that runs DirectX 12
- The folder of MMD, in which the models and songs of a project are looked for. MMD is on its author's official site, "VPVP"

No models, songs, MMD, MME or ray-mmd are included. Please get them from where they are published, and keep to their terms.

## Getting started

1. Take the ZIP from "Releases" on this page, and extract all of it.
2. Double-click `FacetStage.exe`.

It is not signed, so Windows may warn you. Chapter 1 of the [guide](使い方.md) says what that means.

## Please tell me what you think

I am looking above all for **the views of people who use Blender, Maya or other programs for animation and video**. The screen and the controls follow MMD, which many find hard to understand. Depending on what I hear, I may change them, or offer several to choose from.

There are forms under "Issues" for what is hard to use and for what is broken. It need not be well put. Japanese and English are both welcome.

I make this alone in my spare time, so **I cannot promise answers or fixes**.

## Building it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build FacetStage.slnx -c Release
dotnet run --project src/FacetStage.App -c Release
```

[docs/開発.md](docs/開発.md) (in Japanese) describes the parts and the tests.

## Terms

[MIT License](LICENSE): you may use, change and share it freely, without any warranty. The parts made by others, with their terms, are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The author made this program together with an AI (Claude by Anthropic).
