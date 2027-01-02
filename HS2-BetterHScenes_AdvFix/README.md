# BetterHScenes ADV Fix

A small BepInEx plugin for **Honey Select 2 / Honey Select 2 Libido DX**. When an H scene ends, it puts back
the body offsets that **Better H Scenes** leaves on the characters, so they do not carry over into the ADV
that follows.

Honey Select 2 / Honey Select 2 Libido DX 向けの小さな BepInEx プラグインです。H シーンが終わったとき、
**Better H Scenes** がキャラに残した体の補正を元に戻し、直後の ADV に持ち越さないようにします。

> **Version 0.1.0.0 (beta)** — usable, but see [Known limitations](#known-limitations--既知の制限).
> **v0.1.0.0（β版）** — 実用可能ですが [既知の制限](#known-limitations--既知の制限) を確認してください。

---

## Concept / コンセプト

Better H Scenes lets you adjust each H position (the whole body, hands, feet and more). When the H scene
ends, it simply stops, and the last adjustment stays on the bones. The game goes straight into the ADV with
the same characters, so a girl whose whole body was tilted or shifted for a position stays tilted in the ADV.
This plugin only cleans up after Better H Scenes. It does nothing during the H scene.

Better H Scenes では、H の体位ごとに全身・手・足などを補正できます。ところが H が終わると、
Better H Scenes は処理を止めるだけで、最後の補正が骨に残ります。ゲームは同じキャラのまま ADV へ進むので、
体位のために全身を傾けたりずらしたりした女の子が、ADV でも傾いたままになります。
本プラグインは Better H Scenes の後始末だけをします。H シーンの間は何もしません。

---

## What it does / 何ができるか

| | |
|---|---|
| **At the start of H** / H の始まり | Notes each character's bones before Better H Scenes starts adjusting them / Better H Scenes が補正を掛ける前に、キャラごとに骨の値を控える |
| **At the end of H** / H の終わり | Puts them back right after Better H Scenes stops / Better H Scenes が止まった直後に、控えの値へ戻す |

What it puts back / 戻すもの:

| Part / 部位 | Bones / 骨 | What / 中身 |
|---|---|---|
| Whole body / 全身 | `cf_N_height` | Position and rotation (not the height) / 位置と向き（身長の大きさは触らない） |
| Butt / お尻 | `cf_J_Siri_L/R`, `cf_J_SiriDam_L/R` | Position, rotation and scale / 位置・向き・大きさ |
| Joint correction / 関節補正 | `Expression` | Removes the one Better H Scenes added during H. Better H Scenes adds it again in the next H / H の間に Better H Scenes が足したものを外す。次の H で Better H Scenes がまた足す |

Every time it puts something back, it writes one line to the BepInEx log (`[BHSFIX] …`).
戻すたびに、BepInEx のログに1行出します（`[BHSFIX] …`）。

---

## Requirements / 動作環境

- Honey Select 2 Libido DX, main game (`HoneySelect2.exe`). Not Studio, not VR.
  Honey Select 2 Libido DX の本編（`HoneySelect2.exe`）。スタジオ・VR は対象外。
- BepInEx 5.4.x
- Better H Scenes (`HS2_BetterHScenes`). Checked with 2.8.0. Without it the plugin has nothing to do.
  Better H Scenes（`HS2_BetterHScenes`）。2.8.0 で確認。入っていなければ、することがありません。

---

## Installation / インストール

This plugin is shipped in the HS2 Custom Map Director archive. If you installed that archive, it is already in place.
本プラグインは HS2 Custom Map Director のアーカイブに同梱しています。そのアーカイブを入れていれば、もう入っています。

1. Copy `BepInEx` into the game folder.
   `BepInEx` をゲームのフォルダへコピーします。
   ```
   BepInEx\plugins\HS2_BetterHScenesAdvFix\HS2_BetterHScenesAdvFix.dll
   ```
2. Start the game. The log shows `[BHSFIX] HS2-BetterHScenes ADV Fix v… を読み込んだ`.
   ゲームを起動します。ログに `[BHSFIX] HS2-BetterHScenes ADV Fix v… を読み込んだ` が出ます。

---

## Usage / 使い方

Nothing to do. Play H as usual. At the end of H the log shows lines like these:
操作はありません。いつもどおり H を遊んでください。H の終わりに、ログに次のような行が出ます。

```
[BHSFIX] H の始まりに 2 人の骨を控えた
[BHSFIX] キャラA の全身（cf_N_height）を戻した: 位置 (0, -1.412, 4)、向き (-17.5, 0, 0) → 位置 (0, 0, 0)、向き (0, 0, 0)
[BHSFIX] キャラA の関節補正を外した（H の間に Better H Scenes が足したもの）
[BHSFIX] H の終わり: 2 人を H の前の状態に戻した
```

---

## Configuration / 設定項目

None. The plugin writes no settings file. To turn it off, remove the DLL.
ありません。設定ファイルも作りません。止めるときは DLL を外してください。

---

## Known limitations / 既知の制限

- **Only the bones listed above are put back.** Hands, feet and the head are moved by the ADV animation
  every frame, so Better H Scenes' offsets on them do not stay.
  **戻すのは上の表の骨だけです。** 手・足・頭は ADV のモーションが毎フレーム動かすので、Better H Scenes の補正は残りません。
- **The values are taken at the start of H.** If a character already carried offsets from an earlier H when
  this H started (for example, the first H after installing this plugin without restarting), those are
  what it goes back to. The log says so (`H の始まりの時点で既に動いていた`).
  **戻す値は H の始まりに取ります。** H の始まりの時点で、前の H の補正がもう残っていたキャラ
  （たとえば、本プラグインを入れてからゲームを再起動せずに遊んだ最初の H）は、その値に戻ります。
  そのときはログに `H の始まりの時点で既に動いていた` と出ます。
- **The bones are put back at the end of H, while the screen fades out.** The body may jump back for a
  moment during the fade. Better H Scenes' hand and foot offsets stop at the same moment anyway.
  **骨を戻すのは H の終わり、画面が暗転していく間です。** 暗転の途中で、体が一瞬元の姿勢へ戻って見えることがあります。
  手足の補正は、Better H Scenes 自身がこの時点で止めています。

---

## For developers / 開発者向け仕様解説

This part is for people reading the source. It describes how the plugin works now and why.
ソースを読む人向けです。今の作りと、その理由を書きます。

### Architecture / 構成

| Hook / フック | What / 中身 |
|---|---|
| `HScene.SetStartAnimationInfo` Prefix | Called once from the H scene's start-up coroutine. Better H Scenes takes the characters in its Postfix here and starts adjusting from `Update` afterwards, so the bones are still as they were before H. Takes a `CharaSnapshot` for every female and male in `GetFemales()` / `GetMales()` / H の初期化のコルーチンから1回だけ呼ばれる。Better H Scenes はここの Postfix でキャラを掴み、その後の `Update` から補正を掛け始めるので、Prefix の時点の骨は H の前の値。全員の `CharaSnapshot` を取る |
| `HScene.EndProc` Postfix, after Better H Scenes (`HarmonyAfter`) | `EndProc` calls `EndProcADV`, which books the ADV. Better H Scenes' own Postfix here drops its references, and all its per-frame patches do nothing while `hScene` is null. Puts every snapshot back and clears the list / `EndProc` は中で `EndProcADV` を呼んで ADV を予約する。Better H Scenes はここの Postfix で参照を捨て、毎フレームのパッチは `hScene` が null なら何もしない。控えを全員戻して消す |

### Source map / ソースの地図

| File / ファイル | Role / 役割 |
|---|---|
| `BetterHScenesAdvFix.cs` | Plugin, `BonePose` (one bone), `CharaSnapshot` (one character), `Hooks` (the two patches) / プラグイン本体・`BonePose`（骨1本の控え）・`CharaSnapshot`（1人分の控え）・`Hooks`（2つのパッチ） |
| `Properties/AssemblyInfo.cs` | Assembly attributes. Keep the version in step with `VersionInfo.PluginVersion` / アセンブリ属性。版数は `VersionInfo.PluginVersion` と揃える |

Source files are UTF-8 with BOM and CRLF. ソースは BOM 付き UTF-8・CRLF。

### Interfaces / 外部との接点

- GUID `com.isimodaman.betterhscenesadvfix`. Do not change it after release.
  GUID は `com.isimodaman.betterhscenesadvfix`。配布後は変えない。
- Soft dependency on `HS2_BetterHScenes`, only so that it loads first. The plugin does not touch any Better
  H Scenes type.
  `HS2_BetterHScenes` へのソフト依存は、先に読み込ませるためだけ。Better H Scenes の型には触らない。

### Design decisions / 設計上の判断

- **Put back the values from the start of H, rather than zero.** Better H Scenes writes
  `cf_N_height = built-in offset + your offset`, which assumes the rest pose is zero. Taking the value at
  the start of H also keeps anything else that moved the bone before H.
  **0 ではなく、H の始まりの値へ戻す。** Better H Scenes は `cf_N_height` に「組み込みの補正＋利用者の補正」を
  そのまま書くので、元は 0 の前提。H の始まりの値を取れば、H の前にほかが動かしていた分も保てる。
- **Do not call Better H Scenes' reset.** `SliderUI.ResetPositions` sets your offsets to zero but still
  applies the built-in offset for the position, so the body would stay moved.
  **Better H Scenes のリセットは呼ばない。** `SliderUI.ResetPositions` は利用者の補正を 0 にするが、
  体位ごとの組み込みの補正は掛けたままなので、体は動いたまま残る。
- **The height scale of `cf_N_height` is left alone.** Better H Scenes only writes its position and
  rotation. The scale is the character's height (ShapeBody, ABMX).
  **`cf_N_height` の大きさ（身長）は触らない。** Better H Scenes が書くのは位置と向きだけで、
  大きさはキャラの身長（ShapeBody・ABMX が書く）。
- **Remove the `Expression` Better H Scenes added, instead of switching it off.** The main game never adds
  `Expression` (only Studio does). Better H Scenes adds one when the component is missing, and never
  switches the component itself back on. Removing it returns the character to the vanilla state, and the
  next H gets a fresh one.
  **Better H Scenes が足した `Expression` は、止めるのではなく外す。** 本編のバニラは `Expression` を付けない
  （付けるのはスタジオだけ）。Better H Scenes は無いときだけ足し、部品そのもののオンは戻さない。
  外せばバニラと同じ状態になり、次の H では新しく足される。

### Pitfalls / 落とし穴

- Better H Scenes finds the body bone with `name.Contains("cf_N_height")` among the active transforms and
  takes the first one. This plugin uses the same search so that it gets the same bone.
  Better H Scenes は全身の骨を、有効な Transform のうち名前に `cf_N_height` を含む最初のもので掴む。
  同じ骨を掴むため、本プラグインも同じ探し方をする。
- Better H Scenes applies its Harmony patches only while the `HScene` scene is loaded, and unpatches
  everything when another scene is loaded. Its patches therefore do not show in the log at start-up.
  Better H Scenes は `HScene` のシーンを読み込んだときだけパッチを当て、別のシーンを読むと全部外す。
  起動時のログにパッチが出ないのはそのため。

---

## Building from source / ソースからのビルド

- The references are the DLLs in `lib\` at the repository root, shared with Custom Map Director:
  `Assembly-CSharp.dll`, `UnityEngine.dll` and `UnityEngine.CoreModule.dll` from the game's
  `HoneySelect2_Data\Managed\`, and `BepInEx.dll` and `0Harmony.dll` from BepInEx 5.4.23.2. They are not distributed.
  参照するのは、リポジトリ直下の `lib\` の DLL です（Custom Map Director と共用）。ゲームの
  `HoneySelect2_Data\Managed\` から `Assembly-CSharp.dll`・`UnityEngine.dll`・`UnityEngine.CoreModule.dll` を、
  BepInEx 5.4.23.2 から `BepInEx.dll`・`0Harmony.dll` を置きます。配布物には入れません。
- `MSBuild HS2_BetterHScenesAdvFix.csproj -restore -p:Configuration=Release` → `bin\Release\HS2_BetterHScenesAdvFix.dll`
- Target: .NET Framework 4.6, C# 7.3.

---

## Credits / クレジット

- Concept, specification — **isimodaman**
  企画・仕様策定 — **いしもだマン**
- Implementation — **Claude (Anthropic)**
  実装 — **Claude (Anthropic)**
- Testing — **isimodaman**
  テスト — **いしもだマン**
- Better H Scenes — Mantas-2155X and contributors
  Better H Scenes — Mantas-2155X 氏ほか

---

## License / ライセンス

MIT. See [LICENSE](LICENSE). The license covers the source of this plugin only.
MIT。[LICENSE](LICENSE) を見てください。本プラグインのソースにのみ適用されます。
