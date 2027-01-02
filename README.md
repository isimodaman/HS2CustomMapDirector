# HS2 Custom Map Director

A BepInEx plugin for **Honey Select 2 / Honey Select 2 Libido DX** that brings maps and scenes
you built in **Studio** into the **main game's H scenes**.

Honey Select 2 / Honey Select 2 Libido DX 向けの BepInEx プラグイン。
**スタジオ**で組んだマップやシーンを、**本編の H シーン**へ持ち込みます。

> **Version 0.40.0.3 (beta)** — usable, but see [Known limitations](#known-limitations--既知の制限).
> **v0.40.0.3（β版）** — 実用可能ですが [既知の制限](#known-limitations--既知の制限) を確認してください。

---

## Concept / コンセプト

**Studio and the main game share the same content, yet as things stand, aren't the ways you play
them too far apart?**\
**This plugin is one link in a chain that reconnects them and creates a functional synergy between
the two.**

**現状のスタジオと本編は、同じコンテンツでありながら遊び方が離れすぎているのではないでしょうか。**\
**本プラグインは、それをつなぎ直し両者の機能的シナジーを創生するための鎖のひとつです。**

**Custom maps you build in Studio can be enjoyed in main-game play as well.**

**スタジオで作ったカスタムマップを、ゲーム本編のプレイでも楽しむことができるようになります。**

```
Studio + HS2 Studio Map Editor   →   Custom Map Director   →   H scene map + Composition Director
スタジオ＋HS2 Studio Map Editor   →   Custom Map Director   →   本編の H シーン＋Composition Director
        (build / 作る)                (carry over / 持ち込む)          (play / 使う)
```

- **Building happens in Studio.** Placing things, lighting and screen effects are all done there.
  This plugin carries them over; it is not an editor.
  **作り込みはスタジオで行います。** 配置・ライト・画面効果はすべてスタジオの仕事です。
  本プラグインは持ち込むための道具で、編集ツールではありません。
- **Small touch-ups to an existing H scene map are the one exception.** With HS2 Studio Map Editor
  installed you can move, hide or duplicate things inside the current map in the main game and
  keep the result as part of a saved configuration.
  **例外は、既存の H シーンのマップへの小さな手直しです。** HS2 Studio Map Editor を入れておくと、
  本編で今のマップの中の物を動かす・隠す・複製することができ、その結果を設定の一部として保存できます。
- **Large changes belong in Studio.** Rebuild the map there, save it as a scene, and load the scene
  onto a blank base map here.
  **大きく作り変えるならスタジオで。** スタジオでマップを組み直してシーンとして保存し、
  ここで空のベースマップの上に読み込みます。
- **Where the characters stand in each H position is made with [Composition Director](https://github.com/isimodaman/HS2CompositionDirector).**
  A map you bring in has no per-position placement for the characters (in every position they
  stand at the H point), so all of it is made in Composition Director, together with the camera.
  CMD places the map, not the characters. Composition Director keeps the placement under the
  configuration's name.
  **体位ごとのキャラの立ち位置は、[Composition Director](https://github.com/isimodaman/HS2CompositionDirector) で作ります。** 持ち込んだマップには、
  体位ごとのキャラの位置の設定がありません（キャラはどの体位でも H ポイントに立ちます）。
  体位ごとの立ち位置は、カメラと一緒に全部 Composition Director で作ります。CMD が置くのはマップで、
  キャラは動かしません。Composition Director は、それを設定の名前ごとに覚えます。

The links in the chain are meant to mature together. This plugin alone is only part of it.

鎖の各部は足並みをそろえて仕上げていく前提です。本プラグイン単体では全体の一部にすぎません。

---

## What it does / 何ができるか

|                                                        |                                                                                                                                                                                                                                                                                                                     |
| ------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Load a Studio scene** / シーンの読み込み             | Reads a Studio scene PNG and places its items, its base map and its lights in the H scene / スタジオのシーン PNG を読み、アイテム・ベースマップ・ライトを H シーンに置く                                                                                                                                            |
| **Load a Studio map mod** / スタジオ用マップの読み込み | Places a Studio map `.zipmod` directly / スタジオ用マップの `.zipmod` をそのまま置く                                                                                                                                                                                                                                |
| **Position adjustment** / 座標調整                     | Move, rotate and scale what you loaded with a drag pad or number fields, singly or as a group, with undo and redo / 読み込んだものを、ドラッグのパッドか数値欄で、単体またはまとめて移動・回転・拡縮（取り消し・やり直し可）                                                                                        |
| **Lighting and look** / 照明と見た目                   | Saves the vanilla screen effects, the DHH setup and CMD's own lighting with each configuration, and restores them on load, automatically. Loading a scene applies the scene's own look / バニラの画面効果・DHH の設定・CMD 自身の照明を、設定ごとに自動で保存・復元する。シーンを読むと、そのシーンの見た目を当てる |
| **Blank Stage and the ADV** / Blank Stage と ADV       | On the blank base map, skips the opening ADV and keeps your layout as the background of the ADV after H / 空のベースマップでは、冒頭の ADV を飛ばし、H の後の ADV の背景に配置を残す                                                                                                                                |
| **Saved configurations** / 設定の保存                  | Saves the whole setup under a name and restores it later / 構成一式を名前を付けて保存し、あとで復元する                                                                                                                                                                                                             |
| **Map edits** / マップの編集                           | Saves edits made in the main game with HS2 Studio Map Editor together with the configuration / HS2 Studio Map Editor で本編のマップをいじった分も、設定と一緒に保存する                                                                                                                                             |
| **Integrations** / 連携                                | Composition Director, HS2 Light Config Saver, DHH / Composition Director・HS2 Light Config Saver・DHH                                                                                                                                                                                                               |
| **Japanese or English** / 日本語・英語                 | The panel and the settings in ConfigurationManager can be shown in English. Choose it in `Language` / パネルと ConfigurationManager の設定画面を英語でも出せる。`Language` で選ぶ                                                                                                                                   |

### What gets saved / 設定に入るもの

One configuration (`<name>.json`, plus `<name>.dhs` for DHH) holds:

1つの設定（`<名前>.json`。DHH の分は `<名前>.dhs`）には次のものが入ります。

- Every loaded scene / map mod and where you placed it / 読み込んだシーン・マップ MOD と、置いた位置
- Whether the vanilla map is shown / バニラのマップの表示状態
- **The look:** the vanilla screen effects, the DHH setup and CMD's own lighting (see
  [Lighting and look](#lighting-and-look--照明と見た目)) / **見た目:** バニラの画面効果・DHH の設定・
  CMD 自身の照明（[照明と見た目](#lighting-and-look--照明と見た目) を参照）
- Map edits made with HS2 Studio Map Editor (only when there are any) / HS2 Studio Map Editor でのマップの編集（ある場合だけ）

The configuration **name** is also what links the other plugins: Composition Director keys its
per-position character placement and camera sets to it, and DHH loads a `.dhs` of the same name.

設定の**名前**は、ほかのプラグインとの連携の鍵でもあります。Composition Director はこの名前に
体位ごとのキャラの立ち位置とカメラの設定を結び付け、DHH は同じ名前の `.dhs` を読みます。

---

## Requirements / 動作環境

|                 |                                                                                                                                                        |
| --------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Game / ゲーム   | Honey Select 2, Honey Select 2 Libido DX                                                                                                               |
| Runs in / 対象  | Main game only (H scenes) / 本編専用（H シーン）                                                                                                       |
| Platform        | Unity 2018.4.11f1 base                                                                                                                                 |
| BepInEx         | **5.4.23.2 (Mono x64)** — built and tested / ビルド・動作確認                                                                                          |
| Required / 必須 | BepisPlugins (Sideloader, ExtensibleSaveFormat)                                                                                                        |
| Bundled / 同梱  | `AssetsTools.NET.dll`, `netstandard.dll`, `System.IO.Compression.dll`, `System.IO.Compression.FileSystem.dll` (see [License](#license--ライセンス))    |
| Recommended     | [ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)                                                                        |
| Optional / 任意 | HS2 Studio Map Editor, [Composition Director](https://github.com/isimodaman/HS2CompositionDirector), HS2 Light Config Saver, DHH, HS2_DependencyLoader |

**No hotkey is assigned by default.** The panel opens by itself only on the blank base map
(`[CMD] Blank Stage`). On any other map you need a hotkey, so ConfigurationManager is
effectively required.

**ホットキーは既定で未割り当てです。** パネルが自動で開くのは空のベースマップ（`[CMD] Blank Stage`）
のときだけです。それ以外のマップでは割り当てが要るので、ConfigurationManager は実質必須です。

The blank base map `[CMD] Blank Stage.zipmod` is included. It is an empty H scene map that keeps
only what the game needs (screen-effect volumes, reflection probe, H points), so whatever you
bring in from Studio is all you see. Characters start at its H points, 0.5 above the origin; if
the floor and their feet do not line up, move the map up or down with `Pos Y`. Where the
characters stand in each position is made with Composition Director.

空のベースマップ `[CMD] Blank Stage.zipmod` を同梱しています。ゲームが必要とするもの
（画面効果の設定・映り込みのプローブ・H ポイント）だけを残した、中身が空の H シーン用マップです。
スタジオから持ち込んだものだけが見えます。キャラは原点から高さ 0.5 の H ポイントに立ちます。
床と足元が合わないときは、座標調整の `Pos Y` でマップを上下させてください。
体位ごとのキャラの立ち位置は、Composition Director で作ります。

On this map CMD also changes how the ADV scenes before and after H play; see
[Blank Stage and the ADV](#blank-stage-and-the-adv--blank-stage-と-adv).

このマップでは、H の前後の ADV の流れも CMD が変えます。
[Blank Stage と ADV](#blank-stage-and-the-adv--blank-stage-と-adv) を参照してください。

The small plugin HS2-BetterHScenes ADV Fix is also included. It is not part of CMD and works on
every map. If you adjust H positions with Better H Scenes, the last adjustment (for example, the
whole body tilted for a position) stays on the characters in the ADV after H; this plugin puts
it back when H ends. See [its README](HS2-BetterHScenes_AdvFix/README.md).

小さなプラグイン HS2-BetterHScenes ADV Fix も同梱しています。CMD の一部ではなく、どのマップでも働きます。
Better H Scenes で H の体位を補正していると、最後の補正（体位のために全身を傾けた、など）が H の後の ADV でも
キャラに残ります。本プラグインは、それを H の終わりに元へ戻します。[その README](HS2-BetterHScenes_AdvFix/README.md) を参照してください。

---

## Installation / インストール

1. Copy the `BepInEx` and `mods` folders from the archive into the game folder (the one
   containing `HoneySelect2.exe`). Everything lands in the right place. The archive also contains
   HS2 Studio Map Editor; leave out `BepInEx\plugins\HS2StudioMapEditor\` if you do not want it.
   It also contains HS2-BetterHScenes ADV Fix, which is only needed with Better H Scenes; leave out
   `BepInEx\plugins\HS2_BetterHScenesAdvFix\` if you do not use Better H Scenes.
   アーカイブの `BepInEx` と `mods` フォルダを、ゲームのフォルダ（`HoneySelect2.exe` があるところ）に
   そのままコピーします。全部が正しい場所に入ります。アーカイブには HS2 Studio Map Editor も
   入っています。使わない場合は `BepInEx\plugins\HS2StudioMapEditor\` を除いてください。
   HS2-BetterHScenes ADV Fix も入っています。要るのは Better H Scenes を使っているときだけです。
   使っていない場合は `BepInEx\plugins\HS2_BetterHScenesAdvFix\` を除いてください。

   ```
   BepInEx\plugins\HS2CustomMapDirector\
       HS2CustomMapDirector.dll
       AssetsTools.NET.dll
       netstandard.dll
       System.IO.Compression.dll
       System.IO.Compression.FileSystem.dll
   BepInEx\plugins\HS2StudioMapEditor\        (HS2 Studio Map Editor)
       HS2StudioMapEditor.dll
       AssetsTools.NET.dll
       netstandard.dll
   BepInEx\plugins\HS2_BetterHScenesAdvFix\   (HS2-BetterHScenes ADV Fix)
       HS2_BetterHScenesAdvFix.dll
   mods\
       [CMD] Blank Stage.zipmod
   ```

2. Launch the game once so the config file is generated.
   一度ゲームを起動して設定ファイルを生成させます。

3. In ConfigurationManager, set:
   ConfigurationManager で次を設定します。

   - `General / Language / 言語` — `日本語` (default) or `English` / `日本語`（既定）か `English`
   - `Paths / Scene PNG folder` (`シーン PNG のフォルダ`) — the folder with your Studio scene PNGs / スタジオのシーン PNG を置いたフォルダ
   - `Paths / Zipmod folder` (`zipmod のフォルダ`) — the folder with your Studio map mods / スタジオ用マップ MOD を置いたフォルダ
   - `UI / UI hotkey` (`UI のホットキー`) — a key to open the panel / パネルを開くキー

Both folders are searched including subfolders.

どちらのフォルダもサブフォルダまで探します。

---

## Usage / 使い方

### Typical workflow / 基本的な流れ

```
Load (scene / map mod)  →  Adjust positions  →  Save the configuration
読み込み（シーン／マップ MOD）  →  座標調整  →  設定を保存
```

The panel is an accordion with one section per step. Only one section is open at a time; click a
section's title bar to open it, click it again to fold everything. The panel sits at the bottom
of the screen and grows upward, so the map stays visible while you adjust positions.

パネルは手順ごとのアコーディオンです。開くのは常に1つで、タイトルバーを押すと開き、
もう一度押すと全部畳みます。パネルは画面の下端に固定され、上へ伸びるので、
座標を調整している間もマップが見えます。

1. **Enter an H scene.** On `[CMD] Blank Stage` the panel opens automatically; elsewhere press
   your hotkey.
   **H シーンに入ります。** `[CMD] Blank Stage` ならパネルが自動で開きます。
   それ以外のマップではホットキーを押します。
2. **Load (読み込み).** Pick a scene PNG from the thumbnails and press `Import Scene`, or pick a
   map mod from the list and press `Load`. You can load several.
   **読み込み。** サムネイルからシーン PNG を選んで `Import Scene`、またはマップ MOD を選んで
   `Load` を押します。複数読み込めます。
3. **Adjust (座標調整).** Tick the targets in the list on the right, then drag a wedge on the
   left or type into the number fields in the middle (see [below](#position-adjustment-pad--座標調整のパッド)).
   `↶ Undo` / `↷ Redo` undo and redo position changes.
   **座標調整。** 右の一覧で対象にチェックを入れ、左のくさびをドラッグするか、中の数値欄に
   打ち込みます（[下](#position-adjustment-pad--座標調整のパッド)を参照）。`↶ Undo` / `↷ Redo` で
   座標の変更を取り消し・やり直しできます。
4. **Save (設定).** Type a name and press `保存`. Use `読込` to restore it later.
   **保存。** 名前を入れて `保存` を押します。あとで `読込` で復元できます。
5. **Place the characters (Composition Director).** With the configuration loaded, set where the
   characters stand in each position with Composition Director and save it there. It is kept under
   the configuration's name, so it comes back whenever you load the configuration.
   **キャラの立ち位置を詰める（Composition Director）。** 設定を読み込んだ状態で、体位ごとのキャラの
   立ち位置を Composition Director で決め、そちらで保存します。設定の名前ごとに残るので、
   その設定を読み込めば戻ってきます。

`配置状況を初期化` in the settings section unloads everything and, if HS2 Studio Map Editor is
installed, also drops its map edits.

設定のセクションの `配置状況を初期化` は、読み込んだものを全部外します。HS2 Studio Map Editor が
入っていれば、そのマップの編集もやめます。

### Position adjustment pad / 座標調整のパッド

The section has three columns.

セクションは3列です。

| Column / 列 |                                                                                                                                                                                                                                                                                                                                          |
| ----------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Left / 左   | Three rows, each an icon and a wedge with 5 steps. Press a wedge and drag. Where you press sets the sensitivity: the narrow left end moves finely, the wide right end moves a lot / 3行。各行はアイコンと5段のくさび。くさびを押してドラッグします。押した位置で感度が決まり、左の細いところほど細かく、右の太いところほど大きく動きます |
| Middle / 中 | Number fields `Pos Y` / `Pos X` / `Pos Z` / `Rot Y` / `Scale` (in %). Absolute values; what you type is applied as is. With several items ticked, they show the group as a whole / 数値欄（`Scale` は %）。絶対値で、打ち込んだ値をそのまま当てます。複数にチェックを入れているときは、まとめたグループの値です                          |
| Right / 右  | The list of loaded items, with `全選択` / `全解除` / `選択削除` / `↶ Undo` / `↷ Redo`. The ticked items move together / 読み込んだものの一覧。チェックを入れたものをまとめて動かします                                                                                                                                                   |

| Row / 行 | Drag / ドラッグ                                                                                                                                                                                                                           |
| -------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1        | Horizontal move, as seen on screen: drag right to move right, drag up to move away / 水平移動。画面の見た目どおりで、右へ引けば右へ、上へ引けば奥へ                                                                                       |
| 2        | A vertical drag moves up and down; a horizontal drag rotates around Y. One drag does only one of them, whichever direction you moved first / 縦に引くと上下、横に引くと Y 軸の回転。1回のドラッグで効くのは、最初に動かした向きの片方だけ |
| 3        | Uniform scale. Drag right or up to enlarge / 均一の拡縮。右か上へ引くと大きくなる                                                                                                                                                         |

**Rotation and scaling pivot on the point where the line of sight from the center of the screen
meets the object's base plane** (the horizontal plane at the height of its origin). Bring the spot
you want to turn around to the center of the screen before you drag. When the line of sight does
not reach the plane (for example, when looking up), the object's origin is used.

**回転と拡縮の中心は、画面の中央から伸ばした視線と、物の基準面（原点の高さの水平面）が交わる点です。**
中心にしたい所を画面の中央に入れてからドラッグしてください。視線が基準面に当たらないとき
（見上げているときなど）は、物の原点を中心にします。

While you drag, the cursor stays where you pressed and only the mouse movement counts.
Sensitivities are in the `Pad` section of the configuration.

ドラッグの間、カーソルは押した位置に留まり、マウスを動かした量だけが効きます。
感度は設定項目の `Pad` で変えられます。

### The status bar / パネルの下の帯

The bar at the bottom of the panel shows whether the vanilla map and ambient light are on, the
**MapKey**, and how many items are loaded and selected. MapKey is the name DHH looks for: the
configuration name while one is loaded, otherwise the H scene map's name. `コピー` copies it, so you
can save a DHH setup under exactly that name.

パネルの下の帯には、バニラのマップと環境光の状態、**MapKey**、読み込んだ数と選んだ数が出ます。
MapKey は DHH が探す名前で、設定を読み込んでいればその設定名、いなければ H シーンのマップの名前です。
`コピー` で写せるので、DHH の設定をその名前で保存するときに使ってください。

### Two ways to use it / 2通りの使い方

|                          | On the blank base map / 空のベースマップで                                    | On an existing map / 既存のマップで                                         |
| ------------------------ | ----------------------------------------------------------------------------- | --------------------------------------------------------------------------- |
| For / 用途               | Bringing over a map you built in Studio / スタジオで組んだマップを持ち込む    | Adding a few things, small touch-ups / 少し物を足す・小さな手直し           |
| Base / 土台              | `[CMD] Blank Stage` (empty) / 中身が空                                        | Any vanilla or mod H scene map / バニラ・MOD の H シーン用マップ            |
| Map edits / マップの編集 | Not available (edit the scene in Studio) / できない（シーンはスタジオで編集） | Available with HS2 Studio Map Editor / HS2 Studio Map Editor があればできる |

### Old Map Controller scenes / 古い Map Controller のシーン

Scenes saved with the old Map Controller (`mikke.MapController`) still load. Press
`変換して書き出す（_cmd）` to write a converted copy, `<original name>_cmd.png`, next to the
original. The copy stores the edits in HS2 Studio Map Editor's format. The original file is not
touched.

古い Map Controller（`mikke.MapController`）で保存したシーンもそのまま読めます。
`変換して書き出す（_cmd）` を押すと、変換した写しを元と同じフォルダに `元の名前_cmd.png` で
書き出します。写しは編集を HS2 Studio Map Editor の形式で持ちます。元のファイルには触りません。

---

## Lighting and look / 照明と見た目

**A CMD configuration saves the look of the scene together with the layout, and loading it brings
the look back.** The look is spread over three places: the vanilla screen effects, DHH, and CMD's
own lighting. The configuration takes care of all three. There is no need to save the screen-effect
panel or DHH separately; saving and loading the configuration is all it takes.

**CMD の設定は、配置と一緒にシーンの見た目も保存し、読み込むと見た目ごと戻します。** 見た目は
バニラの画面効果・DHH・CMD 自身の照明の3か所に分かれていますが、3つとも設定が面倒を見ます。
画面効果のパネルや DHH を別に保存する必要はありません。設定を保存して読み込むだけです。

### The three layers / 3つの層

| Layer / 層                                    | What is stored / 記憶するもの                                                                                                                                                                                                                                                                                                                                                                                       | Where / 保存先        |
| --------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------- |
| **Vanilla screen effects** / バニラの画面効果 | Every value of the H scene's screen-effect panel: bloom, AO, depth of field, color grading, fog, sun shafts, ambient light (sky / equator / ground), reflection probe, vignette, SSR, self shadow / H シーンの画面効果パネルの値すべて: ブルーム・AO・被写界深度・色調整・フォグ・サンシャフト・環境光（3色）・リフレクションプローブ・ビネット・SSR・セルフシャドウ                                                | `<name>.json`         |
| **DHH**                                       | DHH's whole setup at the time you save / 保存したときの DHH の設定一式                                                                                                                                                                                                                                                                                                                                              | `DHH_Data\<name>.dhs` |
| **CMD's own lighting** / CMD 自身の照明       | The character light (color, intensity, direction, shadow, sub light), whether the vanilla ambient light is on, and 明るさ補正 (the `環境光` / `ライト` / `影` multipliers). Scene lights are rebuilt from the loaded scene PNG / キャラライト（色・強度・向き・影・サブライト）、バニラの環境光のオン・オフ、明るさ補正（`環境光` / `ライト` / `影` の倍率）。シーン内のライトは、読み込んだシーン PNG から作り直す | `<name>.json`         |

### On save and on load / 保存と読み込みのとき

| Layer / 層                                | Save / 保存                                                                                                                                                                                                                      | Load / 読み込み                                                                                                                                                                                                                                                                                                                                                 |
| ----------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Vanilla screen effects / バニラの画面効果 | Takes the screen-effect panel's current values / 画面効果のパネルの今の値を取る                                                                                                                                                  | Writes them back; the panel shows the restored values / 書き戻す。パネルにも戻した値が出る                                                                                                                                                                                                                                                                      |
| DHH                                       | Has DHH write its current setup as `DHH_Data\<name>.dhs`. An existing file is kept once as `.dhs.bak` / DHH に今の設定を `DHH_Data\<名前>.dhs` として書かせる。同名のファイルは `.dhs.bak` に1世代だけ残す                       | DHH reads `<name>.dhs`, or its default if there is none. DHH sets itself up again on every scene change (the ADV too) and loads its default while doing so, so CMD applies the `.dhs` again each time / DHH が `<名前>.dhs` を読む（無ければ DHH の既定）。DHH はシーンが変わるたび（ADV も）に初期化し直して既定を読むので、CMD はそのたびに `.dhs` を当て直す |
| CMD's own lighting / CMD 自身の照明       | Takes the character light (from the light itself, not the panel's sliders), the vanilla ambient on/off and 明るさ補正 / キャラライト（パネルのスライダーではなくライトの実体から）・バニラの環境光のオン・オフ・明るさ補正を取る | Restores them. 明るさ補正 is set before the items load, so the scene's lights are created already corrected / 戻す。明るさ補正はアイテムを読む前に合わせるので、シーン内のライトは補正済みで作られる                                                                                                                                                            |

The DHH part can be turned off with `DHH の設定も一緒に保存` (saving) and `DHH 連携` (loading).

DHH の分は、`DHH の設定も一緒に保存`（保存）と `DHH 連携`（読み込み）で切れます。

**Without a configuration, DHH still follows the map.** On any H scene map, CMD has DHH read
`<map name>.dhs` if it exists, so vanilla and mod maps can have their own DHH setup without placing
anything with CMD. The name to use is shown as MapKey at the bottom of the panel
(see [The status bar](#the-status-bar--パネルの下の帯)).

**設定を使わないときも、DHH はマップに追従します。** どの H シーンのマップでも、`<マップ名>.dhs` が
あれば CMD が DHH に読ませます。CMD で何も置かなくても、バニラや MOD のマップごとに DHH の設定を
持たせられます。付ける名前は、パネルの下の帯に MapKey として出ます
（[パネルの下の帯](#the-status-bar--パネルの下の帯) を参照）。

### Vanilla or DHH / バニラと DHH の受け持ち

- **Where the vanilla screen effects and DHH overlap, leave it to DHH.** That means bloom, AO, depth of
  field, color grading, vignette and SSR. Fog, sun shafts, self shadow and the reflection probe are
  not in DHH, so use them from the vanilla screen effects; they work alongside DHH.
  **バニラの画面効果と DHH が重なるところは、DHH に任せてください。** ブルーム・AO・被写界深度・
  色調整・ビネット・SSR がそれにあたります。フォグ・サンシャフト・セルフシャドウ・
  リフレクションプローブは DHH に無いので、バニラの画面効果で使います。DHH と一緒に効きます。
- While DHH's skybox is active, the vanilla ambient colors have no effect, and with DHH the
  brightness and LUT of the vanilla color grading do not apply (see
  [Known limitations](#known-limitations--既知の制限)).
  DHH のスカイボックスが有効な間はバニラの環境光の色が効かず、DHH 併用時はバニラの色調整の明度と
  LUT が効きません（[既知の制限](#known-limitations--既知の制限) を参照）。

### A scene's own look / シーンの見た目

When a scene PNG is loaded, the following are taken from it and applied to the H scene. They are
put back when you reset the setup or leave the H scene.

シーン PNG を読み込むと、次のものをシーンから取り出して H シーンに当てます。
配置を初期化するか H シーンを抜けると元に戻します。

|                                                                                       |                                                                                                                                                                      |
| ------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Ambient light (sky / equator / ground) / 環境光（3色）                                | `RenderSettings`                                                                                                                                                     |
| Color grading (saturation, brightness, contrast) / 色調整（彩度・明度・コントラスト） | The vanilla map LUT is removed / バニラのマップ用 LUT は外す                                                                                                         |
| Screen effects (9 groups) / 画面効果（9系統）                                         | Bloom, AO, DOF, Vignette, SSR, reflection probe, Fog, sun shafts, self shadow                                                                                        |
| Character light / キャラライト                                                        | Color, intensity, direction, shadow / 色・強度・向き・影                                                                                                             |
| Scene lights / シーン内のライト                                                       | The 9 vanilla light types only / バニラの9種だけ                                                                                                                     |
| The map's own lights / マップに入っているライト                                       | Lights switched off in HS2 Studio Map Editor's `マップのライト` are switched off here too / HS2 Studio Map Editor の `マップのライト` で消したライトは、本編でも消す |

**A saved configuration wins over the scene.** While a configuration is loaded (or right after you
save one), its screen effects and character light stay in place, even if you load another scene PNG
on top to add items. Only the values the configuration does not have are taken from the scene.

**保存した設定のほうがシーンより優先です。** 設定を読み込んでいる間（保存した直後も）は、アイテムを
足すためにシーン PNG を追加で読み込んでも、設定の画面効果とキャラライトはそのまま残ります。
設定が持っていない値だけをシーンから取ります。

### Brightness correction / 明るさ補正

Studio and the main game do not render identically, so the same scene can look brighter or darker.
明るさ補正 in the settings section corrects for that, and is saved with each configuration.
**Matching Studio pixel for pixel is not a goal.**

スタジオと本編は描画の条件が同じではないため、同じシーンでも明るさが食い違うことがあります。
設定のセクションの明るさ補正は、そのための補正値で、設定ごとに保存されます。
**スタジオと見た目を完全に一致させることは目的にしていません。**

| Row / 行 | Range / 範囲 |                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| -------- | ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `環境光` | ×0.1–×3      | The scene's ambient light / シーンの環境光                                                                                                                                                                                                                                                                                                                                                                                                       |
| `ライト` | ×0.1–×3      | The lights created from the scene / シーンから作ったライトの強さ                                                                                                                                                                                                                                                                                                                                                                                 |
| `影`     | ×0–×1        | Shadow strength of every light that casts shadows, including lights built into a map mod; the DHH light and the character light DHH controls are left to DHH. Vanilla self shadow is only on or off, so this is where its darkness is set / 影を落とすライトすべての影の強さ（マップ MOD に入っているライトも含む。DHH ライトと、DHH が受け持つキャラライトは DHH に任せる）。バニラのセルフシャドウはオン・オフしかないので、濃さはここで決める |

To the right of 明るさ補正 are three buttons, stacked. They are common to all configurations.

明るさ補正の右に、ボタンが3つ縦に並んでいます。どれも全設定に共通です。

| Button / ボタン     | Default / 既定                                     |                                                                                                                                                                                                                                                                                |
| ------------------- | -------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `DHHライト軸線固定` | OFF                                                | Keeps the DHH light's direction fixed in the world, so it does not turn with the camera. DHH's light-direction sliders then work in world space / DHH ライトの向きをワールドに固定し、カメラを回しても一緒に回らないようにする。DHH の光の向きのスライダーはワールド基準になる |
| `ADV中は補正オフ`   | ON                                                 | Treats 明るさ補正 as ×1 during the ADV before and after H. It only has an effect when a Blank Stage setup is carried over into the ADV after H / H の前後の ADV の間、明るさ補正を ×1 として扱う。効くのは Blank Stage の配置を事後の ADV に持ち越したときだけ                 |
| `CMD補正`           | ON (back to ON at every start / 起動するたびに ON) | OFF treats 明るさ補正 as ×1 for now. The slider values stay as they are and are what a saved configuration stores / OFF の間は明るさ補正を ×1 として扱う。スライダーの値はそのまま残り、設定に保存されるのもその値                                                             |

### Help for DHH / DHH への手当て

CMD also smooths over a few things in DHH.

CMD は DHH のいくつかの点も手当てしています。

|                                                                 |                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| --------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| **DHH light direction** / DHH ライトの向き                      | DHH turns its light with the camera. `DHHライト軸線固定` (above) fixes it in the world / DHH は自分のライトをカメラと一緒に回す。`DHHライト軸線固定`（上）でワールドに固定できる                                                                                                                                                                                                                                                                                   |
| **HDRI button** / HDRI ボタン                                   | DHH's HDRI button sometimes only reloads the previous image ("Custom HDRI pic loaded.") and leaves HDRI off. CMD clears DHH's remembered HDRI path while HDRI is not selected, so the button always opens the file dialog. Automatic / DHH の HDRI ボタンは、前の画像を読み直すだけで（「Custom HDRI pic loaded.」）HDRI がオフのままになることがある。HDRI を選んでいない間は DHH が覚えている HDRI のパスを CMD が消すので、ボタンはいつもファイラーを開く。自動 |
| **`.dhs` after a scene change** / シーンが変わったあとの `.dhs` | DHH loads its default every time it sets itself up again. CMD applies the configuration's `.dhs` again afterwards. Automatic / DHH は初期化し直すたびに既定を読む。CMD はそのあとで設定の `.dhs` を当て直す。自動                                                                                                                                                                                                                                                  |

### Not saved per configuration / 設定ごとには保存しないもの

- The three buttons next to 明るさ補正, and the `Scene` / `Link` options in the configuration
  (see [Configuration](#configuration--設定項目)), are common to all configurations.
  明るさ補正の右の3つのボタンと、設定項目の `Scene` / `Link` は、全設定に共通です
  （[設定項目](#configuration--設定項目) を参照）。
- Configurations saved before v0.35.0.0 have no 明るさ補正, and those saved before v0.37.0.0 have no
  `影`. Loading one keeps the current values; save it again to store them.
  v0.35.0.0 より前に保存した設定は明るさ補正を、v0.37.0.0 より前のものは `影` を持っていません。
  読み込んでも今の値のままです。保存し直すと記録されます。

---

## Blank Stage and the ADV / Blank Stage と ADV

On `[CMD] Blank Stage` nothing is placed yet when the H scene starts, so the ADV scenes around H
would play on an empty stage. CMD handles them as follows. Each can be turned off in the `Scene`
section of the configuration.

`[CMD] Blank Stage` では、H シーンが始まる時点ではまだ何も置かれていないので、H の前後の ADV が
空の舞台で流れてしまいます。CMD はこれを次のように扱います。どちらも設定項目の `Scene` で切れます。

|                       |                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |
| --------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Before H** / H の前 | Choosing Blank Stage in free H (the lobby) skips the opening ADV and goes straight to the H scene. This includes the first H with a girl. Other first-time events skipped this way are not used up; they play the next time you choose another map / フリーH（ロビー）で Blank Stage を選ぶと、冒頭の ADV を飛ばして直接 H シーンに入ります。その子と初めての H も同じです。こうして飛ばしたほかの初回のイベントは消化されず、次に別のマップを選んだときに流れます                                                                                            |
| **After H** / H の後  | The layout stays as the background of the ADV after H, together with its lighting (baked lighting, ambient light, fog, the map's post-processing, the reflection probe). It is cleared when the ADV moves on to another scene. After the first H with a girl, the first-meeting farewell plays as usual / 配置はそのまま H の後の ADV の背景に残ります。照明（焼き込み照明・環境光・フォグ・マップのポストプロセス・映り込みのプローブ）も一緒です。ADV から別のシーンへ移るときに片付けます。その子と初めての H の後は、いつもどおり初対面の別れ際が流れます |

- **Characters in the ADV stand at Blank Stage's fixed spot (the origin).** Depending on your layout
  they may stand inside furniture.
  **ADV のキャラは、Blank Stage の決まった位置（原点）に立ちます。** 配置によっては家具に
  めり込みます。
- Other maps are not affected. The ADV loads the map again, and what CMD placed is cleared when H
  ends.
  ほかのマップには影響しません。ADV でマップが読み直され、CMD が置いたものは H の終わりで片付けます。
- DHH sets itself up again in the ADV, and CMD applies the configuration's `.dhs` again. For
  明るさ補正 in the ADV, see `ADV中は補正オフ` under [Brightness correction](#brightness-correction--明るさ補正).
  DHH は ADV で初期化し直し、CMD は設定の `.dhs` を当て直します。ADV での明るさ補正は、
  [明るさ補正](#brightness-correction--明るさ補正) の `ADV中は補正オフ` を参照してください。

---

## Integrations / 連携

| Plugin                                                                           | What happens / 動作                                                                                                                                                                                                                                                                                                                                                                                                                                                |
| -------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| **HS2 Studio Map Editor**                                                        | Edits made in the main game are saved into the configuration (`mapEdit`). Without the editor, CMD still applies saved edits itself, but you cannot change them / 本編でいじった分を設定（`mapEdit`）に保存。エディタが無くても保存済みの編集は CMD が当てる（変更はできない）                                                                                                                                                                                      |
| **[Composition Director](https://github.com/isimodaman/HS2CompositionDirector)** | Follows the configuration name and switches its per-position character placement and camera sets / 設定名に追従して、体位ごとのキャラの立ち位置とカメラの設定を切り替える                                                                                                                                                                                                                                                                                          |
| **HS2 Light Config Saver**                                                       | Follows the configuration name. The H scene light itself is saved by CMD / 設定名に追従。H シーンの光源そのものは CMD が保存する                                                                                                                                                                                                                                                                                                                                   |
| **DHH**                                                                          | Its setup is saved and restored with each configuration, and follows the map when no configuration is loaded. CMD also fixes the DHH light's direction on request and works around the HDRI button. See [Lighting and look](#lighting-and-look--照明と見た目) / 設定ごとに保存・復元し、設定を読み込んでいないときはマップに追従する。DHH ライトの向きの固定（任意）と HDRI ボタンの回避も CMD が受け持つ。[照明と見た目](#lighting-and-look--照明と見た目) を参照 |
| **HS2_DependencyLoader**                                                         | Lets hooh-style map mods load their texture bundles / hooh 系のマップ MOD の依存バンドル（テクスチャ等）を読ませる                                                                                                                                                                                                                                                                                                                                                 |

---

## Configuration / 設定項目

| Section | Key                                           | Default           |                                                                                                                                                              |
| ------- | --------------------------------------------- | ----------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| General | `Language`                                    | `Japanese`        | Language of the panel and of the settings screen. Radio buttons `日本語` / `English` / パネルと設定画面の表示の言語。ラジオボタンで `日本語` / `English`     |
| General | `Enable Plugin`                               | `true`            | Turns the plugin on or off / プラグインの有効・無効                                                                                                          |
| UI      | `UI Hotkey`                                   | *(none / なし)*   | Opens and closes the panel / パネルの開閉                                                                                                                    |
| UI      | `UI 表示倍率`                                 | `1.0`             | Panel scale, 0.5–1.5. Lower it if the panel does not fit / パネルの拡大縮小。収まらないとき下げる                                                            |
| Paths   | `Scene PNG Folder`                            | *(empty / 空)*    | Where scene PNGs are / シーン PNG のフォルダ                                                                                                                 |
| Paths   | `Zipmod Folder`                               | *(empty / 空)*    | Where Studio map mods are / スタジオ用マップ MOD のフォルダ                                                                                                  |
| Link    | `DHH 連携`                                    | `true`            | Loads `<MapKey>.dhs` / `<MapKey>.dhs` を読む                                                                                                                 |
| Link    | `DHH の設定も一緒に保存`                      | `true`            | Saving a configuration also saves the DHH setup as `<name>.dhs` / 設定の保存で、DHH の設定も `<名前>.dhs` に保存する                                         |
| Scene   | `シーン内ライトを再現`                        | `true`            | Creates the scene's lights / シーンのライトを作る                                                                                                            |
| Scene   | `シーンの環境光を再現`                        | `true`            | Applies the scene's ambient light / シーンの環境光を当てる                                                                                                   |
| Scene   | `シーンの色調整を再現`                        | `true`            | Applies the scene's color grading / シーンの色調整を当てる                                                                                                   |
| Scene   | `Blank Stage では冒頭の ADV を飛ばす`         | `true`            | Skips the opening ADV on Blank Stage / Blank Stage では冒頭の ADV を飛ばして直接 H へ                                                                        |
| Scene   | `Blank Stage では事後の ADV に配置を持ち越す` | `true`            | Keeps the layout as the background of the ADV after H / H の後の ADV の背景に配置を残す                                                                      |
| Pad     | `移動の感度 最小` / `移動の感度 最大`         | `0.005` / `1.0`   | Move per pixel at wedge step 1 / step 5. Steps in between are interpolated exponentially / くさびの1段目・5段目での 1px あたりの移動量。間の段は指数でつなぐ |
| Pad     | `回転の感度 最小` / `回転の感度 最大`         | `0.02` / `1.0`    | Rotation, degrees per pixel / 回転。1px あたりの度                                                                                                           |
| Pad     | `拡縮の感度 最小` / `拡縮の感度 最大`         | `0.0002` / `0.01` | Scale, ratio per pixel / 拡縮。1px あたりの比率                                                                                                              |
| Debug   | `Show Debug Info`                             | `false`           | Extra buttons and detailed logs, including how long the Studio lists take to load / 診断用のボタンと詳しいログ（スタジオのリストの読み込みにかかった時間も） |

明るさ補正 and the three buttons to its right are set in the panel, not here. They are kept in the
config file but not shown in ConfigurationManager; `CMD補正` is not kept at all.

明るさ補正と、その右の3つのボタンは、ここではなくパネルで設定します。設定ファイルには残りますが、
ConfigurationManager には出しません。`CMD補正` は保存しません。

The Key column is the name in the config file, and it stays the same in both languages.
ConfigurationManager shows each setting under a name in the chosen language instead
(for example `Enable Plugin` is shown as `プラグインを有効にする` in Japanese).
The panel switches as soon as you change `Language`; ConfigurationManager shows the new names
the next time you open it. Logs stay in Japanese. The labels quoted in this document are the Japanese ones.

Key の列は設定ファイルの中の名前で、どちらの言語でも変わりません。ConfigurationManager では、
選んだ言語の名前で出ます（たとえば `Enable Plugin` は日本語では `プラグインを有効にする`）。
`Language` を変えるとパネルはすぐ切り替わります。ConfigurationManager は次に開いたときに新しい名前になります。
ログは日本語のままです。この文書に引いている画面の文言は、日本語の表示のものです。

---

## Saved data / データの保存先

|                                                                        |                                                                                                              |
| ---------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| Configurations / 設定                                                  | `UserData\setting_CustomMap Director\<name>.json`                                                            |
| DHH setup saved with a configuration / 設定と一緒に保存した DHH の設定 | `DHH_Data\<name>.dhs` (previous one: `.dhs.bak` / 前のもの: `.dhs.bak`)                                      |
| Static-batch cache / 静的バッチのキャッシュ                            | `BepInEx\cache\HS2MapEdit_Unbatch\` (safe to delete; rebuilt when needed / 消してよい。必要になれば作り直す) |

`設定フォルダを開く` in the settings section opens the configuration folder.

設定のセクションの `設定フォルダを開く` で、設定のフォルダを開けます。

---

## Known limitations / 既知の制限

- **DHH's skybox overrides the ambient light colors.** While DHH's skybox is active, the three
  ambient colors (from the scene or from the panel) have no effect. For configurations that need
  them, create a `.dhs` with the same name that does not use DHH's skybox.
  **DHH のスカイボックスが環境光の色を上書きします。** 有効な間は、環境光の3色（シーンの値も
  パネルでの変更も）が効きません。色を使いたい設定では、DHH のスカイボックスを使わない同名の
  `.dhs` を作ってください。
- **With DHH, brightness and LUT of the vanilla color grading do not apply.** DHH overrides color
  grading in HDR. This is DHH's behavior, not a bug.
  **DHH 併用時は、バニラの色調整の明度と LUT が効きません。** DHH が HDR で色調整を上書きする
  ためで、不具合ではありません。
- **Lights from mods in a scene are not created.** The main game has no runtime for them. Only the
  9 vanilla light types are reproduced.
  **シーンの中の MOD のライトは作りません。** 本編にそのための仕組みがありません。
  再現するのはバニラの9種だけです。
- **Placed maps have no fluid or floor collision.** Mod maps generally do not carry collision.
  **置いたマップには体液や床の当たり判定がありません。** MOD のマップはふつう当たり判定を持ちません。
- **A configuration does not record which H scene map it was made on** (except for map edits).
  Loading it on another map places the items there anyway.
  **設定は、どの H シーンのマップで作ったかを記録していません**（マップの編集は別）。
  別のマップで読み込むと、そのマップの上に置きます。
- **Map edits are tied to the map they were made on.** On a different map they are not applied,
  and a warning is logged.
  **マップの編集は、作ったマップに結び付いています。** 違うマップでは当てず、ログに警告を出します。
- **Loading a configuration replaces unsaved map edits.** A configuration without map edits returns
  the map to its original state.
  **設定を読み込むと、保存していないマップの編集は置き換わります。** マップの編集を持たない設定を
  読み込むと、マップは元の姿に戻ります。
- **Contents loaded by this plugin cannot be edited in the main game.** On `[CMD] Blank Stage`,
  edit the scene in Studio.
  **本プラグインが読み込んだものは、本編では編集できません。** `[CMD] Blank Stage` では、
  シーンをスタジオで編集してください。
- **Statically batched maps need a one-time preparation.** To move things inside such maps, the
  original map bundle is unpacked into a cache the first time (a few seconds for LZ4, up to about
  20 s for large LZMA mods).
  **静的バッチのマップは、初回だけ準備が要ります。** 中の物を動かすために、元のマップのバンドルを
  キャッシュへ展開します（LZ4 なら数秒、大きな LZMA の MOD で 20 秒ほど）。
- **`影` does not reach the DHH light or DHH's main light.** DHH rewrites their shadow strength every
  frame; use DHH's own sliders for them.
  **`影` は DHH ライトと、DHH のメインライトには効きません。** DHH が毎フレーム影の強さを書き直すので、
  DHH のスライダーで調整してください。
- **On maps with baked lighting, a moved object's shadow stays behind.** Turn off the map's baked
  lighting in HS2 Studio Map Editor if that bothers you, and light the scene with Studio lights.
  **焼き込み照明のマップでは、動かした物の影が元の位置に残ります。** 気になる場合は
  HS2 Studio Map Editor でマップの焼き込み照明を外し、スタジオのライトで照明を組んでください。

---

## For developers / 開発者向け仕様解説

This section is for people (and AI assistants) reading the source. It describes the current
design and why it is that way, not the development history.

ソースを読む人（と AI）向けの章です。今の設計と、そうした理由を書きます。開発の経緯は書きません。

### Architecture / 構成

```
H scene starts
  └ Update: resolve MapKey → auto-open on [CMD] Blank Stage → apply DHH preset
            (again once DHH finishes its own init) → switch off stray AudioListeners
            → apply 影 to shadow-casting lights
Load (scene PNG)
  └ SceneImportRoutine
      ├ EnsureStudioInfoRoutine   build Studio.Info's tables in the main game
      ├ parse the scene PNG       items, lights, base map, ESF data
      ├ SpawnMapSceneRoutine      load the base map scene, move its roots into a container
      ├ ApplyMapEditToMap         HS2 Studio Map Editor edits (static batch handled here)
      ├ spawn items / lights
      └ ApplySceneAmbient → ApplySceneColorGrading → ApplySceneScreenEffect → ApplySceneCharaLight
Load (map mod)
  └ LoadZipmodRoutine / LoadZipmodAsItemsRoutine
Save / load configuration
  └ SaveConfig / LoadConfigRoutine → MapEditorBridge.Import → publish CurrentConfigName
                                     (SaveConfig also saves the DHH setup as <name>.dhs)
Blank Stage and the ADV
  ├ lobby start      GetGeneralEventNo → -1: H is loaded without the opening ADV
  ├ HScene.EndProcADV  event 24 put back (first-meeting farewell)
  ├ LoadReserve(ADV) move the layout to DontDestroyOnLoad, keep copies of the scene's lighting
  ├ ADV map loaded   put the lighting back on the ADV's Blank Stage
  └ LoadReserve(next) destroy the layout
DHH (both on DHH_Main.ApplyGraphicSetting, postfix)
  ├ DHH light   unparent the light and set world angles (DHHライト軸線固定)
  └ HDRI path   clear the remembered HDRI path while HDRI is not selected
```

Everything CMD creates in the scene is named with the prefix `HS2Importer_` (containers, scene
roots). HS2 Studio Map Editor uses that prefix to leave CMD's objects alone in the main game.

CMD がシーンに作るものは、すべて名前が `HS2Importer_` で始まります（入れ物・シーンのルート）。
HS2 Studio Map Editor は本編でこの接頭辞を見て、CMD のものには触りません。

### Source map / ソースの地図

| File                                      |                                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| ----------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `hs2importer_main.cs`                     | The plugin's main part, divided by `// ==== … ====` section markers (UI modes, Studio.Info init, asset resolution, ambient / color grading / screen effects / character light, scene import, config save/load, integrations, item management, undo, static batching). `HS2_ImporterCore` is a partial class; the files below add to it / 本体。`// ==== … ====` の区切りで分けてある。`HS2_ImporterCore` は partial で、下のファイルが続きを持つ |
| `CmdPad.cs`                               | The position adjustment pad: wedges, number fields, target list, redo / 座標調整のパッド。くさび・数値欄・対象の一覧・やり直し                                                                                                                                                                                                                                                                                                                   |
| `BlankStageAdv.cs`                        | Skips the opening ADV on Blank Stage / Blank Stage で冒頭の ADV を飛ばす                                                                                                                                                                                                                                                                                                                                                                         |
| `AdvCarryOver.cs`                         | Carries the layout and its lighting into the ADV after H / 事後の ADV へ配置と照明を持ち越す                                                                                                                                                                                                                                                                                                                                                     |
| `DhhLightPin.cs`                          | `DHHライト軸線固定`                                                                                                                                                                                                                                                                                                                                                                                                                              |
| `DhhHdriFix.cs`                           | Works around DHH's HDRI button / DHH の HDRI ボタンの不具合の回避                                                                                                                                                                                                                                                                                                                                                                                |
| `CorrectionToggles.cs`                    | `ADV中は補正オフ` and `CMD補正`: when 明るさ補正 is in effect / いつ明るさ補正を効かせるか                                                                                                                                                                                                                                                                                                                                                       |
| `ShadowStrength.cs`                       | 明るさ補正 `影`                                                                                                                                                                                                                                                                                                                                                                                                                                  |
| `Assets/*.png`                            | Pad icons and the wedge image, embedded in the DLL. The wedge's 5 steps are read from transparent gaps in the image, so a redrawn image only needs to replace the file / パッドのアイコンとくさびの絵。DLL に埋め込む。くさびの5段の境目は絵の透明な隙間から読むので、描き直した絵はファイルを差し替えるだけで合う                                                                                                                               |
| `MapEditorBridge.cs`                      | Finds HS2 Studio Map Editor at run time and exchanges map edits; applies them itself when the editor is absent / エディタを実行時に探して編集を受け渡す。エディタが無ければ自分で当てる                                                                                                                                                                                                                                                          |
| `Shared/MapEditFormat.cs`                 | The map-edit format, **shared with HS2 Studio Map Editor** (linked into both projects). The only definition of the format / マップの編集の保存形式。**エディタと共有**（両方のプロジェクトからリンク）。形式の定義はここだけ                                                                                                                                                                                                                     |
| `Shared/UiText.cs`                        | Japanese / English display, **shared with HS2 Studio Map Editor**: the `Language` setting, its radio buttons, and translated names in ConfigurationManager / 日英の表示（**エディタと共有**）。`Language` の設定とそのラジオボタン、ConfigurationManager の名前の訳                                                                                                                                                                              |
| `Lang.xml`                                | The English text for the panel and the settings, embedded in the DLL. Each entry maps the Japanese source text to English / パネルと設定の英語の文。DLL に埋め込む。日本語の原文から英語への対応表                                                                                                                                                                                                                                               |
| `Shared/StaticUnbatch/MapBundleSource.cs` | Reads the original map bundle and takes objects out of a static batch / 元のマップのバンドルを読み、静的バッチから物を外す                                                                                                                                                                                                                                                                                                                       |
| `Shared/StaticUnbatch/FastBundle.cs`      | Minimal reader for UnityFS bundles, with its own LZ4 unpacker / UnityFS バンドルの最小限の読み手（LZ4 の自前展開つき）                                                                                                                                                                                                                                                                                                                           |
| `Shared/StaticUnbatch/LightmapToggle.cs`  | Turns a map's baked lighting off and back on / マップの焼き込み照明の切り替え                                                                                                                                                                                                                                                                                                                                                                    |
| `HS2-BlankStage/`                         | The blank base map: Unity builder (`UnityAssets/Editor/BlankStageBuilder.cs`, Unity 2018.4.11f1) and packer (`pack_blankstage.py`) / 空のベースマップ。Unity のビルダーと zipmod への梱包                                                                                                                                                                                                                                                        |
| `tools/`                                  | Verification scripts. Not shipped / 検証用のスクリプト。配布しない                                                                                                                                                                                                                                                                                                                                                                               |

`hs2importer_main.cs` is **UTF-8 with BOM**; the other source files are UTF-8 without BOM.
`.gitattributes` turns off line-ending conversion.

`hs2importer_main.cs` は **UTF-8（BOM 付き）**、ほかのソースは BOM なしの UTF-8 です。
`.gitattributes` で改行の変換を止めています。

### Data formats / 保存形式

**Configuration `<name>.json`** — format version `"4"`. Written and read by a small JSON
implementation in the plugin, because `JsonUtility` returns `{}` under BepInEx.

**設定 `<名前>.json`** — 形式の版数は `"4"`。プラグイン内の小さな JSON 実装で読み書きします
（`JsonUtility` は BepInEx の下で `{}` を返すため使いません）。

| Key                                                      |                                                                                                                                                                                                                                                                          |
| -------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `configVersion`, `pluginVersion`, `savedAt`, `itemCount` | Who saved what and when / いつ・どの版で・何件保存したか                                                                                                                                                                                                                 |
| `vanillaMapVisible`, `vanillaAmbientLight`               | Vanilla map and ambient light state. Absent in old files / バニラのマップと環境光。古いファイルには無い                                                                                                                                                                  |
| `screenEffect`                                           | Screen-effect panel values. When present, the scene's ambient / color grading are not applied / 画面効果パネルの値。あればシーンの環境光・色調整は当てない                                                                                                               |
| `charaLight`                                             | H scene light, taken from the light itself (not from the panel's sliders) / H シーンの光源。値はパネルのスライダーではなくライトの実体から取る                                                                                                                           |
| `ambientScale`, `lightScale`                             | 明るさ補正 multipliers (0.1–3). The ambient colors in `screenEffect` already include `ambientScale`. Absent in files saved before v0.35.0.0 / 明るさ補正の倍率（0.1〜3）。`screenEffect` の環境光3色は `ambientScale` を掛けた後の色。v0.35.0.0 より前のファイルには無い |
| `shadowScale`                                            | 明るさ補正 `影` (0–1). Absent in files saved before v0.37.0.0 / 明るさ補正の `影`（0〜1）。v0.37.0.0 より前のファイルには無い                                                                                                                                            |
| `mapEdit`                                                | `{"version": 1, "data": {…}}`, HS2 Studio Map Editor's format as is. Omitted when there are no edits / エディタの保存形式そのまま。編集が無ければキーごと書かない                                                                                                        |
| `loadedMaps[]`                                           | `type` (`"zipmod"` / `"scenePng"`), `zipmodFileName`, `guid`, `modName`, `posX`, `posY`, `posZ`, `rotationY`, `scale`                                                                                                                                                    |

New keys are added without raising the version. Readers ignore keys they do not know.

項目を足すだけなら版数は上げません。読む側は知らないキーを無視します。

**Map edits** — see [HS2 Studio Map Editor's README](StudioMapEditor/README.md#data-formats--保存形式).

**マップの編集** — [HS2 Studio Map Editor の README](StudioMapEditor/README.md#data-formats--保存形式) を参照。

### Interfaces / 外部との接点

**Published to other plugins / ほかのプラグインに公開しているもの**

|                                                      |                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| ---------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `HS2_ImporterCore.CurrentConfigName` (static string) | Name of the configuration last saved or loaded. `null` when there is none, or after the play space has returned to vanilla (resetting the placement, deleting all placed items, entering or leaving an H scene). Adding or removing some items does not clear it, so it does not guarantee that the current setup matches the configuration / 最後に保存または読み込んだ設定の名前。無いとき、およびプレイ空間がバニラに戻ったとき（配置状況の初期化・置いたアイテムを全部消した・Hシーンに入る／抜ける）は `null`。一部のアイテムを足した・消しただけでは変わらないので、今の構成が設定と一致していることは保証しない |
| `HS2_ImporterCore.ConfigLoadSerial` (static int)     | Incremented each time the name is set (on save, and when a load has **finished**) or cleared, even if the name is unchanged. Decide whether to reload by comparing the name, not this number / 名前を立てたとき（保存時と、読み込みが**終わったとき**）と解除したときに +1。名前が同じでも増える。読み直すかどうかは、この番号ではなく名前の比較で決めること                                                                                                                                                                                                                                                           |

**Called by reflection, no reference / 参照なしで、実行時に型名で呼んでいるもの**

| Target                                                |                                                                                                                                                                                                  |
| ----------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `HS2StudioMapEditor.GameBridge`                       | `MapEditCount()`, `ExportMapEdit()`, `ImportMapEdit(int, IDictionary)`                                                                                                                           |
| `Sideloader.Sideloader.Zipmods` (internal)            | Locates a map bundle inside a zipmod (archive path and offset) / zipmod の中のマップのバンドルの場所                                                                                             |
| DHH `LoadGraphicSetting(string)`                      | Applies a `.dhs` by full path; an empty string means DHH's default / `.dhs` をフルパスで当てる。空文字で DHH の既定                                                                              |
| DHH `SaveGraphicSetting(string)` (private)            | Saves the DHH setup together with a configuration / 設定と一緒に DHH の設定を保存する                                                                                                            |
| DHH `isIniting`, `postEffectInited` (private)         | Tells when DHH's own init has finished. The init loads DHH's default, so the `.dhs` is applied again after it / DHH の初期化の終わりを見る。初期化が既定を読むので、そのあとで `.dhs` を当て直す |
| DHH `SkyboxID`, `CusHDRI` (private)                   | The HDRI button workaround / HDRI ボタンの回避                                                                                                                                                   |
| DHH `DHHLight`, `GraphicColor`, `MainLight` (private) | `DHHライト軸線固定`, and keeping DHH's lights out of `影` / DHHライト軸線固定と、`影` から DHH のライトを外すため                                                                                |
| `Manager.Sound._audioListener` (non-public)           | The game's own AudioListener, to tell it apart from ones left in map mods / ゲーム本体の AudioListener。マップ MOD に残ったものと見分けるため                                                    |
| `Dependency.LoadDependency` (HS2_DependencyLoader)    | Loads a mod's dependency bundles first / MOD の依存バンドルを先に読ませる                                                                                                                        |
| `Renderer.SetStaticBatchInfo` (internal)              | Takes a renderer out of its static batch / 静的バッチから外す                                                                                                                                    |

**Harmony patches / Harmony パッチ**

| Target                                                    |                                                                                                                                                                                                                                                                                                             |
| --------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Studio.Info.LoadItemColorData` (finalizer)               | Swallows a `NullReferenceException` caused by some mods' item data, which would otherwise abort loading of the whole Studio table / 一部 MOD のアイテムデータで出る例外を握り潰す。放っておくとスタジオの表の読み込み全体が止まる                                                                           |
| `Studio.ObjectInfo.Load` (prefix)                         | Peeks the item key (`dicKey`) the importer would discard. Active only while CMD parses a scene / 取り込みで読み捨てられるアイテムのキーを先読みする。CMD がシーンを解析している間だけ                                                                                                                       |
| `HS2.GlobalHS2Calc.GetGeneralEventNo` (postfix)           | Returns -1 for Blank Stage, so the lobby loads the H scene without the opening ADV / Blank Stage なら -1 を返し、ロビーが冒頭の ADV を通らず H シーンを読む                                                                                                                                                 |
| The lobby's start confirmation (prefix / postfix)         | A compiler-generated lambda in `HS2.LobbyMapSelectUI`, found by its call to `GetGeneralEventNo`. Lets event 24 (first H) through the check above / `HS2.LobbyMapSelectUI` の中のラムダ（名前はコンパイラ任せなので、`GetGeneralEventNo` を呼んでいるもので探す）。イベント 24（初めての H）も上の判定を通す |
| `HScene.EndProcADV` (prefix)                              | Puts event 24 back, so the ADV after H is the first-meeting farewell / イベント 24 に戻し、事後の ADV を初対面の別れ際にする                                                                                                                                                                                |
| `Manager.Scene.LoadReserve` / `LoadReserveAsync` (prefix) | Carries the layout into the ADV after H, and clears it when the ADV moves on / 事後の ADV へ配置を持ち越し、ADV を出るときに片付ける                                                                                                                                                                        |
| DHH `DHH_Main.ApplyGraphicSetting` (postfix ×2)           | `DHHライト軸線固定` and the HDRI button workaround. Patched once DHH is loaded / DHHライト軸線固定と HDRI ボタンの回避。DHH が読み込まれてから当てる                                                                                                                                                        |

### Design decisions / 設計上の判断

- **The translation table is embedded in the DLL, keyed by the Japanese source text.** A separate
  file next to the DLL would silently fall back to Japanese if it were left out of a package.
  A missing entry shows the Japanese text and logs `[LANG]` once. Config file keys are never
  translated: renaming a key makes it a different setting and resets its value.
  **訳の表は DLL に埋め込み、日本語の原文を見出しにします。** DLL の隣の別ファイルにすると、
  配布物に入れ忘れたとき黙って日本語に戻ります。表に無い文は日本語のまま出て、`[LANG]` を1回ログに出します。
  設定ファイルの項目名は訳しません。名前を変えると別の項目になり、値が既定へ戻るためです。
- **The scene PNG is parsed by CMD itself.** Studio's own loader needs Studio's map control, which
  does not exist in the main game. CMD builds `Studio.Info`'s tables itself and reads the scene
  the same way `Import` does.
  **シーン PNG は CMD が自分で解析します。** スタジオ本来の読み込みはスタジオのマップ制御を前提にして
  おり、本編にはありません。CMD は `Studio.Info` の表を自前で作り、`Import` と同じ手順で読みます。
- **The base map in a scene is identified by `mapInfoGUID` from the ESF data**, not by
  `mapInfo.no`, which collides between mods.
  **シーンのベースマップは ESF の `mapInfoGUID` で特定します。** `mapInfo.no` は MOD 同士で衝突します。
- **Screen-effect on/off is written to the panel's own state** (`ScreenEffectUI.enables`).
  `CameraEffector.ConfigEffectorVolume` rewrites `.active` every frame, so writing `.active`
  directly does not stick. `Config.GraphicData` is game-wide and is not touched.
  **画面効果のオンオフはパネル自身の状態（`ScreenEffectUI.enables`）に書きます。**
  `CameraEffector.ConfigEffectorVolume` が毎フレーム `.active` を書き直すので、`.active` に書いても
  残りません。`Config.GraphicData` はゲーム全体の設定なので触りません。
- **Static batches are undone at run time, per object.** Map files are never rewritten. The original
  bundle is read (from the zipmod via Sideloader's table, or from `abdata` for vanilla maps),
  unpacked once into a cache, and each moved object gets its own slice of the combined mesh.
  **静的バッチは実行時に、物ごとに外します。** マップのファイルは作り変えません。元のバンドルを
  （zipmod なら Sideloader の表から、バニラなら `abdata` から）読んで一度だけキャッシュへ展開し、
  動かす物にだけ結合メッシュから自分の区画を切り出して渡します。
- **Map edits are stored as absolute local values for changed fields only**, addressed by a path of
  names plus "n-th sibling with this name". One broken entry never affects the others.
  **マップの編集は、変えた項目だけをローカルの絶対値で持ちます。** 対象は「名前の並び＋同じ名前の
  兄弟の中で何番目か」で指します。1件が壊れてもほかには影響しません。
- **Blank Stage's opening ADV is skipped through a path the game already has.** When the lobby's
  event number is -1, the game loads the H scene directly, without an ADV. CMD returns -1 only for
  Blank Stage, so the end of H and the ADV after it run as for any normal H.
  **Blank Stage の冒頭の ADV は、ゲームにもともとある道で飛ばします。** ロビーはイベント番号が -1 なら
  ADV を通らず H シーンを直接読みます。CMD は Blank Stage のときだけ -1 を返すので、H の終わり方と
  その後の ADV は普通の H と同じです。
- **The layout reaches the ADV by being moved out of the scene, not by being loaded again.** The ADV
  level is loaded as a single scene, which destroys everything from H. Just before that, CMD moves
  its container to `DontDestroyOnLoad` and keeps copies of what the scene owns (baked lightmaps,
  `RenderSettings`, the map's post-process profiles, the reflection probe). It puts them on the ADV's
  Blank Stage once that has loaded, and keeps checking the baked lighting, which Unity may reorder.
  **配置は読み直さず、シーンの外へ退避させて ADV へ持ち越します。** ADV は単独のシーンとして読まれ、
  H の物は全部消えます。その直前に入れ物を `DontDestroyOnLoad` へ移し、シーンが持つもの（焼き込み照明・
  `RenderSettings`・マップのポストプロセス・映り込みのプローブ）の控えを取ります。ADV の Blank Stage が
  読み終わったら当て直し、Unity が並べ直すことのある焼き込み照明は見張り続けます。
- **明るさ補正 is saved with each configuration.** The ambient colors in `screenEffect` are stored
  with the correction applied. On load CMD divides them by `ambientScale` to get the uncorrected
  colors, so `CMD補正` and `ADV中は補正オフ` can go back to ×1.
  **明るさ補正は設定ごとに保存します。** `screenEffect` の環境光は補正を掛けた後の色で保存します。
  読み込むときは `ambientScale` で割って補正前の色を出すので、`CMD補正` と `ADV中は補正オフ` で ×1 に
  戻せます。
- **`影` scales each light's own shadow strength.** Vanilla self shadow only switches between quality
  levels with and without shadows. How dark a shadow is comes from each light's `shadowStrength`, a
  value of its prefab that no game code sets. CMD remembers each light's value the first time it
  sees it, applies value × multiplier, and restores it when H ends. DHH's lights are left to DHH.
  **`影` は各ライトの影の強さに倍率を掛けます。** バニラのセルフシャドウは、影あり・影なしの画質の
  段階を切り替えるだけです。影の濃さは各ライトの `shadowStrength`（部品の値で、ゲームのコードは書かない）
  で決まります。CMD は初めて見たときの値を控えて「値×倍率」を当て、H を抜けると戻します。
  DHH のライトは DHH に任せます。
- **The DHH light is detached from the camera.** DHH creates its light as a child of the camera and
  writes its local angles from its own sliders every frame. With `DHHライト軸線固定` on, CMD unparents
  it after DHH's update and uses the same slider values as world angles. Nothing is converted, so
  the `.dhs` stays as it is.
  **DHH ライトはカメラから外します。** DHH は自分のライトをカメラの子に作り、毎フレーム自分の
  スライダーの値をローカルの角度に書きます。`DHHライト軸線固定` がオンなら、DHH の更新のあとで親から外し、
  同じスライダーの値をワールドの角度として使います。値は換算しないので、`.dhs` はそのままです。
- **The remembered HDRI path is cleared while HDRI is not selected.** DHH's HDRI button opens the file
  dialog only when HDRI is already selected or no path is remembered. Otherwise it reloads the old
  image ("Custom HDRI pic loaded.") without switching the background to HDRI, so the button does
  nothing visible. DHH saves the path into every `.dhs` whatever the background, so once an HDRI has
  been used this keeps happening. Clearing the path makes the button always open the dialog. The path
  is only used while HDRI is selected, so nothing else changes. Off when `DHH 連携` is off.
  **HDRI を選んでいない間は、DHH が覚えている HDRI のパスを消します。** DHH の HDRI ボタンがファイラーを
  開くのは、HDRI を選んでいるときか、パスを覚えていないときだけです。それ以外は前の画像を読み直すだけで
  （「Custom HDRI pic loaded.」）、背景を HDRI に切り替えないので、押しても何も変わりません。DHH は背景の
  種類に関係なくパスを `.dhs` に保存するので、一度 HDRI を使うとずっと起きます。パスを消せば、ボタンは
  いつもファイラーを開きます。パスが使われるのは HDRI を選んでいる間だけなので、ほかは変わりません。
  `DHH 連携` がオフなら何もしません。
- **Stray AudioListeners from map mods are switched off in H.** The game's own listener is not on
  the camera; it is moved to the camera every frame. Any other enabled AudioListener without an
  enabled camera on the same object is disabled, and logged once.
  **マップ MOD が残した AudioListener は、H の間止めます。** ゲーム本体の聞き手はカメラに付いておらず、
  毎フレームカメラの位置へ動かされています。それ以外の有効な AudioListener のうち、同じ物に有効な
  カメラが無いものを止め、ログに1回出します。

### Pitfalls / 落とし穴

- **`Object.Destroy` is deferred to the end of the frame.** Anything recreated with the same name
  in the same frame will collide with the old object. Detach first.
  **`Object.Destroy` はフレームの終わりまで遅れます。** 同じフレームで同じ名前のものを作り直すと
  古いものとぶつかります。先に切り離すこと。
- **Unpacking LZMA in C# is far too slow** (about 200 s for 38 MB in Studio). LZMA bundles are
  recompressed by Unity (`AssetBundle.RecompressAssetBundleAsync`); LZ4 is unpacked by CMD.
  **C# での LZMA の展開は遅すぎます**（スタジオで 38MB に 200 秒）。LZMA は Unity の再圧縮に任せ、
  LZ4 は自前で展開します。
- **The game discards asset-loading errors.** A silent log is not proof of success.
  **ゲームはアセットの読み込みエラーを捨てます。** ログが静かでも成功とは限りません。
- **`m_IsActive = 0` in a map is only an initial state.** `BaseMap.MapVisible` re-activates every
  entry of `SunLightInfo.RootObjectMaps`.
  **マップの中の `m_IsActive = 0` は初期状態にすぎません。** `BaseMap.MapVisible` が
  `SunLightInfo.RootObjectMaps` の全エントリを有効に戻します。
- **Studio's scale is world scale.** A child item's scale must be divided by its parent's
  `lossyScale`.
  **スタジオの拡縮はワールド基準です。** 子のアイテムの拡縮は、親の `lossyScale` で割る必要があります。
- **DHH sets itself up again on every scene change, ADV included, and loads its default setup while
  doing so.** Apply a `.dhs` after DHH's init has finished, not when the scene starts.
  **DHH はシーンが変わるたび（ADV も）に初期化し直し、その中で既定の設定を読みます。** `.dhs` は
  シーンの開始時ではなく、DHH の初期化が終わってから当てること。
- **Some map mods contain an enabled AudioListener.** With two listeners Unity may use the map's,
  and 3D voices fade out with distance. Hiding the map makes them audible again, which is the tell.
  **マップ MOD には、有効な AudioListener を持つものがあります。** 聞き手が2つになるとマップ側が使われる
  ことがあり、3D の声が距離で減衰して聞こえなくなります。マップを隠すと鳴る、が見分けどころです。
- **DHH's "Main Light Shadow Intensity" only acts on a light whose name contains `Key`** (the H
  character light). In H the shadows often come from lights inside the map mod instead.
  **DHH の「Main Light Shadow Intensity」が効くのは、名前に `Key` を含むライト（H のキャラライト）だけです。**
  H の影は、マップ MOD の中のライトが落としていることがよくあります。
- **BepInEx's `LogOutput.log` may be overwritten on every launch** (`AppendLog = false`). Read it
  before starting the game or Studio again.
  **BepInEx の `LogOutput.log` は起動ごとに上書きされることがあります**（`AppendLog = false`）。
  ゲームやスタジオを次に起動する前に読むこと。

---

## Building from source / ソースからのビルド

Game and BepInEx assemblies are **not redistributed**. Copy the DLLs listed in
`HS2_ImporterCore.csproj` into `lib\` first (from the game's `HoneySelect2_Data\Managed\` and
from BepInEx). `AssetsTools.NET.dll` 3.0 and its `netstandard.dll` facade also go in `lib\`.

ゲーム本体と BepInEx のアセンブリは**同梱していません**。`HS2_ImporterCore.csproj` に並ぶ DLL を、
ゲームの `HoneySelect2_Data\Managed\` と BepInEx から `lib\` へコピーしてください。
`AssetsTools.NET.dll` 3.0 と、その `netstandard.dll` も `lib\` に置きます。

```bash
MSBuild.exe HS2_ImporterCore.csproj -p:Configuration=Release
```

Target framework is .NET Framework 4.6. The output is `bin\Release\HS2CustomMapDirector.dll`.

ターゲットは .NET Framework 4.6。出力は `bin\Release\HS2CustomMapDirector.dll` です。

---

## Credits / クレジット

- Design, specification, UI/UX — **isimodaman**
  企画・仕様策定・UI/UX設計 — **いしもだマン**
- Implementation — **Claude (Anthropic)**
  コーディング・実装 — **Claude (Anthropic)**
- Testing — **isimodaman**
  動作確認・テスト — **いしもだマン**

The idea of editing objects inside a map comes from **Map Controller** by mikke. Scenes made with
it can still be read and converted.

マップの中の物を編集するという発想は、mikke 氏の **Map Controller** によるものです。
Map Controller で作ったシーンも読み込み・変換できます。

---

## License / ライセンス

MIT License — see [LICENSE](LICENSE).

Note that this licence covers **this plugin's source code only**. Game assemblies referenced
at build time remain the property of their respective owners and are not covered.

このライセンスが及ぶのは**本プラグインのソースコードのみ**です。
ビルド時に参照するゲーム側アセンブリは各権利者に帰属し、対象外です。

### Bundled files / 同梱物

| File                                                                | License                                                                                                                                                                  |
| ------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `AssetsTools.NET.dll`                                               | [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET) — MIT                                                                                                      |
| `netstandard.dll`                                                   | .NET Standard facade — MIT                                                                                                                                               |
| `System.IO.Compression.dll`, `System.IO.Compression.FileSystem.dll` | [Mono](https://github.com/mono/mono) class libraries — MIT. Used to read `.zipmod` files; the game does not ship them / `.zipmod` を読むのに使う。ゲームには入っていない |
