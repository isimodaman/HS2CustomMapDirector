# HS2 Studio Map Editor

A BepInEx plugin for **Honey Select 2 / Honey Select 2 Libido DX** that lets you move, rotate,
scale, hide and duplicate **the objects inside a map** — in Studio, and in the main game's
H scenes. In Studio, items, folders, lights and characters you placed yourself are handled with
the same controls.

Honey Select 2 / Honey Select 2 Libido DX 向けの BepInEx プラグイン。
**マップの中の物**を、移動・回転・拡縮・非表示・複製できるようにします。スタジオと、
本編の H シーンの両方で使えます。スタジオでは、後から置いたアイテム・フォルダ・ライト・キャラも
同じ操作で扱えます。

> **Version 0.22.3.0 (beta)** — usable, but see [Known limitations](#known-limitations--既知の制限).
> **v0.22.3.0（β版）** — 実用可能ですが [既知の制限](#known-limitations--既知の制限) を確認してください。

---

## Concept / コンセプト

A map is one big object in Studio: you can place it, but not change what is inside. This plugin
opens it up, so a chair can move, a wall can disappear, and a shelf can be filled with copies.

スタジオではマップは1つの大きな物で、置くことはできても中身は変えられません。本プラグインは
その中身を開き、椅子を動かす・壁を消す・棚を複製で埋める、といったことをできるようにします。

**One set of controls for everything in the scene.** Map objects and the Studio items you add
yourself are moved with the same pad, picked with the same click and listed in the same tree,
so you do not have to switch between this panel and Studio's workspace and gizmo.

**シーンの中の物は、ひとつの操作系で扱います。** マップの中の物も、後から置いたスタジオアイテムも、
同じパッドで動かし、同じクリックで選び、同じツリーに並べます。このパネルとスタジオの
ワークスペース・ギズモを行き来せずに済みます。

**Folders work like groups in a 3D tool.** A table and everything on it go into one folder, and
the whole group is moved, rotated and scaled around the folder's origin and along the folder's
axes. Map objects, which cannot be put into Studio folders, get their own kind of folder — the
**studio folder** — that works the same way.

**フォルダは 3D ツールのグループのように扱います。** テーブルとその上の物を1つのフォルダにまとめ、
フォルダの原点とフォルダの軸を基準に、中身ごと移動・回転・拡縮します。スタジオのフォルダに
入れられないマップの物には、同じように使える専用のフォルダ（**studioフォルダ**）を用意しています。

It is one link in a chain with **HS2 Custom Map Director (CMD)**:

**HS2 Custom Map Director（CMD）** と組んで、1本の鎖になります。

```
Studio + this editor   →   Custom Map Director   →   H scene map + Composition Director
スタジオ＋このエディタ   →   Custom Map Director   →   本編の H シーン＋Composition Director
```

- **In Studio** — edit the map of a scene. The edits are saved inside the scene PNG, and CMD
  reproduces them when it brings the scene into the main game.
  **スタジオで** — シーンのマップを編集します。編集はシーン PNG の中に保存され、CMD がシーンを
  本編へ持ち込むときに再現します。
- **In the main game** — make small touch-ups to the H scene's own map. The edits are saved in a
  CMD configuration. Large changes belong in Studio.
  **本編で** — H シーンのマップそのものに小さな手直しをします。編集は CMD の設定に保存します。
  大きく作り変えるならスタジオで。

**Any map should be editable the same way, whatever its internal structure.** Maps whose objects
were merged at build time (static batching) are handled too.

**内部の作りに関係なく、どのマップも同じように編集できること**を目指しています。ビルド時に
物がまとめられたマップ（静的バッチ）も扱えます。

---

## What it does / 何ができるか

| | |
|---|---|
| **Tree** / ツリー | The map and the Studio items, in two sections, with search and an "edited only" filter / 「マップ」と「スタジオアイテム」の2つの節。検索と「変更済みだけ」の絞り込みつき |
| **Pick on screen** / 画面で選ぶ | Ctrl+click picks the object under the cursor, exactly as it is drawn / Ctrl+クリックで、カーソルの下に描かれている物を正確に選ぶ |
| **Move / rotate / scale** / 移動・回転・拡縮 | A drag pad, per-axis wedges and numeric fields / ドラッグパッド・軸ごとのくさび・数値欄 |
| **Show / hide** / 表示・非表示 | A toggle on every tree row and on the selection / ツリーの行ごと、選択中の行にトグル |
| **Map lights** / マップのライト | Lists the lights built into the map and switches each one on or off. Only the light is switched; the object it sits on stays / マップに入っているライトを一覧にし、ライトだけを点け消しする。ライトが付いている物の形は残る |
| **Studio items** / スタジオアイテム | Items, folders, lights and characters move with the same controls, in sync with Studio's workspace. Characters move and turn around the vertical axis only / アイテム・フォルダ・ライト・キャラも同じ操作で。スタジオのワークスペースと選択が連動。キャラは移動と縦軸の回転だけ |
| **Organize** / 整理 | Rename, change parents by dragging tree rows, gather into a new folder / 名前の変更、ツリーの行のドラッグで親子付け、新しいフォルダにまとめる |
| **H motion values** / H モーションの補助値 | Sets a character's `補助1` / `補助2` to the values the main game uses, so furniture fitted in Studio fits in the game / キャラの補助1・補助2 を本編と同じ値にそろえる。スタジオで合わせた家具が本編でも合う |
| **Folders as groups** / フォルダをグループとして | Rotate around the folder's origin, scale along its axes, or move only the origin / フォルダの原点で回す・フォルダの軸で拡縮する・原点だけを動かす |
| **Studio folders** / studioフォルダ | Folders for map objects, with the same group controls. The map itself is not restructured / マップの物のためのフォルダ。同じグループの操作つき。マップの実際の親子は変えない |
| **Duplicate / delete** / 複製・削除 | Copies map objects in place; Studio items and characters are copied with Studio's own function. Deleting can be undone / マップの物はその場に写す。スタジオのもの・キャラはバニラの複製で写す。削除も取り消せる |
| **Undo** / 取り消し | Every operation in the panel. Studio's own undo in Studio; its own history in the main game / パネルの操作は全部取り消せる。スタジオではスタジオの取り消し、本編では自前の履歴 |
| **Static batches** / 静的バッチ | Objects merged at build time can still be moved and duplicated / ビルド時にまとめられた物も動かせる・複製できる |
| **Baked lighting** / 焼き込み照明 | Turns a map's baked lighting off (per map, off by default) / マップの焼き込み照明を外す（マップごと、既定はオフ） |
| **Japanese or English** / 日本語・英語 | The panel and the settings in ConfigurationManager can be shown in English. Choose it in `Language` / パネルと ConfigurationManager の設定画面を英語でも出せる。`Language` で選ぶ |

Items that are really maps (item-type map mods) can be edited inside as well, in Studio.

アイテムとして置くタイプのマップ（アイテム形式のマップ MOD）も、スタジオで中身を編集できます。

---

## Requirements / 動作環境

| | |
|---|---|
| Game / ゲーム | Honey Select 2, Honey Select 2 Libido DX |
| Runs in / 対象 | Studio and the main game (H scenes) / スタジオと本編（H シーン） |
| Platform | Unity 2018.4.11f1 base |
| BepInEx | **5.4.23.2 (Mono x64)** — built and tested / ビルド・動作確認 |
| Required / 必須 | HS2API (KKAPI), BepisPlugins (ExtensibleSaveFormat, Sideloader) |
| Bundled / 同梱 | `AssetsTools.NET.dll`, `netstandard.dll` (see [License](#license--ライセンス)) |
| Recommended | [ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager) |
| For the main game / 本編で使うには | **HS2 Custom Map Director** (saving edits) / **HS2 Custom Map Director**（編集の保存） |

In Studio the panel opens from a button on the left toolbar. **No hotkey is assigned by
default**; for the main game, assign `1. General / Panel hotkey` in ConfigurationManager.

スタジオでは左のツールバーのボタンでパネルを開けます。**ホットキーは既定で未割り当てです。**
本編で使うには、ConfigurationManager で `1. General / パネルのホットキー` を割り当ててください。

---

## Installation / インストール

1. The editor is distributed together with HS2 Custom Map Director. Copy the `BepInEx` and `mods`
   folders from the archive into the game folder; the editor ends up in
   `BepInEx\plugins\HS2StudioMapEditor\`.
   エディタは HS2 Custom Map Director と一緒に配布しています。アーカイブの `BepInEx` と `mods`
   フォルダをゲームのフォルダにそのままコピーすると、エディタは `BepInEx\plugins\HS2StudioMapEditor\`
   に入ります。

   ```
   BepInEx\plugins\HS2StudioMapEditor\
       HS2StudioMapEditor.dll
       AssetsTools.NET.dll
       netstandard.dll
   ```

2. Launch Studio (or the game) once so the config file is generated.
   スタジオ（またはゲーム）を一度起動して設定ファイルを生成させます。
3. **For the main game, assign `1. General / Panel hotkey`.**
   **本編で使うなら、`1. General / パネルのホットキー` を割り当てます。**
   The panel is in Japanese by default. For English, set `1. General / Language / 言語` to `English`.
   パネルの既定は日本語です。英語にするなら `1. General / Language / 言語` を `English` にします。

> ⚠ The main game has no toolbar button. Without a hotkey the panel cannot be opened there.
>
> ⚠ 本編にはツールバーのボタンがありません。ホットキーが無いと、本編ではパネルを開けません。

---

## Usage / 使い方

### Opening the panel / パネルを開く

| | |
|---|---|
| Studio / スタジオ | The `Studio Map Editor` button on the left toolbar, or the hotkey / 左ツールバーの `Studio Map Editor` ボタンか、ホットキー |
| Main game / 本編 | The hotkey, inside an H scene / H シーンの中でホットキー |

Drag the bottom-right corner to resize the panel. The panel stays inside the part of the game screen
that is actually visible on the monitor (in windowed mode, the part hidden by the title bar or the taskbar
is left out). If the bottom of the panel ever ends up out of sight, close it (the `×` at the top or the
hotkey) and open it again: it is fitted to the screen again. While the panel is open in Studio, Studio's own
three-axis gizmo is hidden for the selected objects (the panel draws its own axes); it comes back
when the panel closes.

パネルは右下の角をドラッグすると大きさを変えられます。パネルは、ゲームの画面のうちモニターに実際に見えている
範囲に収まります（ウィンドウ表示でタイトルバーやタスクバーに隠れる分は除きます）。万一パネルの下端が見えなくなったら、
上の `×` かホットキーで閉じて開き直すと、画面に収め直します。スタジオでパネルを開いている間は、選んだ物の
バニラの3軸のギズモを隠します（パネルが自分の軸を描きます）。パネルを閉じると戻ります。

`● 説明文表示` (`Show help`), left of the close button, shows or hides the gray how-to text in the
panel; the tree gets the space back. Warnings about the selection (orange), messages, the range
start and the delete confirmation stay visible. The choice is remembered; it is on by default.

閉じるボタンの左の `● 説明文表示` で、パネルの灰色の操作の説明を出す・隠すを切り替えます。隠すとその分
ツリーが広くなります。選んだ物への注意（橙色）・操作の知らせ・範囲の始点・削除の確かめは隠しません。
状態は覚えておきます（既定は出す）。

### Choosing what to edit / 編集するものを選ぶ

| | |
|---|---|
| Studio, the map / スタジオのマップ | Press `マップを表示`. The map appears in the `マップ` section of the tree / `マップを表示` を押す。ツリーの「マップ」の節に出る |
| Studio, items, folders, lights and characters / スタジオのアイテム・フォルダ・ライト・キャラ | Listed in the `スタジオアイテム` section, as in the workspace / ツリーの「スタジオアイテム」の節に、ワークスペースと同じ親子で並ぶ |
| Main game / 本編 | The current H scene's map, automatically / 今の H シーンのマップ（自動） |

### Selecting / 選択

| | |
|---|---|
| **Ctrl + click** on screen / 画面で | Picks the frontmost object. Click the same spot again to go one layer deeper / 一番手前を選ぶ。同じ場所でもう一度押すと1枚奥へ |
| **Ctrl + Alt + click** on screen / 画面で | Adds the frontmost object to the selection, or removes it if it is already selected / 一番手前を選択に足す。選んでいれば外す |
| Click or Ctrl + click a tree row / ツリーの行をクリック・Ctrl+クリック | Selects only that node / その行だけを選ぶ（それまでの選択は外す） |
| **Ctrl + Alt + click** a tree row / ツリーの行を | Adds that node, or removes it if it is already selected / 選択に足す。選んでいれば外す |
| **Ctrl + Shift + click** tree rows / ツリーの行を | Start and end of a range, alternately: the rows in between that share the same parent are added / 始点と終点を交互に指定。間にある同じ親の行をまとめて足す |
| `◀ 手前` / `奥 ▶` | Steps through what lies under the last click / 直前に押した場所の手前・奥へ選び直す |

On screen, a plain click never selects anything, so you will not grab an object by accident.
Shift + Ctrl + click does nothing on screen.

画面では、修飾キーなしのクリックでは何も選びません。不意に別の物を掴まないためです。画面の
Shift+Ctrl+クリックは何もしません。

**Range selection.** The first Ctrl + Shift + click sets the start (and adds that row); the next
one sets the end and adds every row between them that has the same parent in the tree. The end row
becomes the primary selection. Rows already selected stay selected, and children of the rows are not
added (they move with their parent) — to add a whole folder, Ctrl + Alt + click the folder. If the
end row has a different parent, it becomes the new start instead. Any other selection change in
between forgets the start. In the search / "edited only" list, the rows between that share the same
parent are added. While a start is set, the line under the tree shows it.

**範囲の選択。** 1回目の Ctrl+Shift+クリックが始点で、その行を足します。次が終点で、ツリーで同じ親の下に
ある間の行をまとめて足します。主の選択は終点です。すでに選んでいる行は外さず、行の中身（子）は入れません
（親と一緒に動くため。フォルダごと足すなら、フォルダの行を Ctrl+Alt+クリック）。終点の親が始点と違えば、
その行を新しい始点にします。間にほかの選ぶ操作をすると、始点は忘れます。検索・「変更済みだけ」の一覧でも、
間にある同じ親の行を足します。始点を決めているあいだは、ツリーの下の行に始点を出します。

A studio folder row selects everything inside; Ctrl + Alt + click adds those, or removes them if
they are all selected already. Studio folder rows are not part of a range.

studioフォルダの行を押すと中身がまとめて選ばれます。Ctrl+Alt+クリックなら中身を足し、全部選ばれていれば
外します。studioフォルダの行は範囲には入りません。

Clicking a Studio item picks the item itself. Switch `クリックでアイテムの` to `中の部品を選ぶ` to
pick a part inside it instead (for example, an object inside an item-type map). Selecting an item
or folder also selects it in Studio's workspace, and the other way round.

スタジオアイテムをクリックすると、アイテム本体を選びます。`クリックでアイテムの` を `中の部品を選ぶ` に
切り替えると、中の部品を選びます（アイテム形式のマップの中の物など）。アイテム・フォルダを選ぶと
スタジオのワークスペースでも選ばれ、ワークスペースで選んだときも SME の選択が合わせて変わります。

With several objects selected, the panel shows the values of the last one you picked; whatever you
change is added to all of them (scale is multiplied). The `表示` toggle on the selection line shows
or hides everything selected.

複数を選んでいるときは、最後に選んだ物の値が表示され、変えた分だけが全部に足されます
（拡縮は比率で掛けます）。選択中の行の `表示` のトグルで、選んだもの全部の表示を切り替えます。

### Moving, rotating, scaling / 移動・回転・拡縮

Pick a mode — move, rotate or scale — on the left. Then:

左でモード（移動・回転・拡縮）を選び、次のどれかで操作します。

- **Drag pad (center)** — where you press decides both *what* moves and *how fast*. The direction
  picks the axis or plane; the distance from the center picks the sensitivity (near = fine,
  far = coarse). Movement follows what you see on screen: an arrow moves the object the way the
  arrow points on screen, and the floor face moves it the way the mouse moves.
  **ドラッグパッド（中央）** — 押した場所で「何を動かすか」と「感度」が同時に決まります。
  向きで軸か面を、中心からの距離で感度を選びます（近いと細かく、遠いと大きく）。
  動きは画面での見た目に沿います。矢印は画面の上でその矢印の向きに、床の面はマウスを動かした向きに動きます。
- **Wedges (right)** — one row per axis. Press near the thin left end for fine control, near the
  thick right end for large moves. Movement follows the world axes.
  **くさび（右）** — 1行1軸です。細い左端を押すと細かく、太い右端を押すと大きく動きます。
  動きはワールドの軸に沿います。
- **Numeric fields (right)** — type values directly. Position and rotation are in world space;
  scale is in the object's own axes. The value is applied as you type; the reference point stays
  where it was when you started typing, a scale of 0 is not applied, and one entry is undone in one
  step.
  **数値欄（右）** — 値を直接入れます。位置と回転はワールド、拡縮は物自身の軸の値です。値は打つそばから
  当たります。打っているあいだ基準点は打ち始めの位置のまま動かず、拡縮の 0 は当てません。1回の入力は
  取り消し1回で戻ります。

`位置 Reset` / `回転 Reset` / `拡縮 Reset` return that value to the original. The colored axes drawn
over the selection show the world axes (the object's own axes in scale mode).

`位置 Reset` / `回転 Reset` / `拡縮 Reset` は、その値を元に戻します。選んだ物の上に描かれる
色付きの軸は、ワールドの3軸の向きです（拡縮モードでは物自身の軸）。

The reference point — the center of rotation and scaling, the position in the numeric fields and
where the axes are drawn — is the bottom center of a map object's shape, as with Studio's own
items, so scaling does not lift an object off the floor. Studio items and lights use their own
origin, and folders the folder's origin.

基準点（回転・拡縮の中心、移動の数値欄の位置、軸を描く位置）は、マップの物では形の底面の中央です。
スタジオのアイテムと同じで、拡縮しても床から浮きません。スタジオのアイテム・ライトはその原点、
フォルダはフォルダの原点が基準点です。

Characters can only be moved and turned around the vertical (world Y) axis. Tilting and scaling
are not offered; when fitting furniture to a pose they mostly cause mistakes.

キャラは移動と縦軸（ワールドの Y）の回転だけです。傾けと拡縮は出しません。体位に家具を合わせる
作業では、編集ミスのもとになるためです。

Lights can be moved and rotated, not scaled. While you drag a spot or point light, its range
lines stay visible and follow the light.

ライトは移動・回転できます（拡縮はしません）。スポットライト・ポイントライトをドラッグしている間も、
範囲の線が出たままライトに付いてきます。

### Organizing Studio items / スタジオアイテムの整理

Selecting a Studio item, folder or character shows an organizing section under the tree.

スタジオのアイテム・フォルダ・キャラを選ぶと、ツリーの下に整理の欄が出ます。

| | |
|---|---|
| `名前を変える` / `元の名前` | Renames the selection. Folder names are saved by Studio; item and character names are saved by this editor in the scene (Studio does not save them) / 名前を変える。フォルダの名前はスタジオが、アイテム・キャラの名前は SME がシーンに保存する（スタジオは保存しない） |
| `新しいフォルダにまとめる` | Creates a folder at the center of the selection and puts the selection in it, without moving anything / 選んだものの中心にフォルダを作って入れる。見た目の位置は変わらない |
| `主の選択の下に入れる` / `親から外す` | Changes the parent; world positions are kept / 親子を変える。ワールドの位置は保つ |
| Drag a tree row / ツリーの行をドラッグ | Drop it on another row to put it under that row, or on the `スタジオアイテム` row to move it to the top level / 別の行の上で離すとその下へ、「スタジオアイテム」の行の上なら最上段へ |

A character's name changes only what the workspace shows; the character card keeps its own name.
`元の名前` goes back to the card's name, and so does Studio's character replacement. Characters can
go under folders or at the top level only, and nothing can be put under a character.

キャラの名前で変わるのはワークスペースの表示だけで、キャラカードの名前はそのままです。`元の名前` で
カードの名前に戻ります（バニラのキャラの差し替えでも戻ります）。キャラはフォルダの下か最上段にだけ
入れられ、キャラの下には何も入れられません。

### Folders as groups / フォルダをグループとして使う

Selecting a folder makes the folder's origin the reference point: rotation turns the contents
around it, and the numeric fields show the folder's own position, axes and scale. Scaling a folder
spreads the contents along the folder's axes and scales them by the same ratio; the folder's scale
value is saved by this editor and returns to 1 with `拡縮 Reset`.

フォルダを選ぶと、フォルダの原点が基準になります。回転は中身を原点の周りに回し、数値欄はフォルダ
自身の位置・軸・拡縮を出します。フォルダを拡縮すると、中身の位置をフォルダの軸に沿って広げ、
大きさにも同じ比率を掛けます。フォルダの拡縮の値は SME が保存し、`拡縮 Reset` で 1 に戻ります。

Turn on `座標原点だけを動かす` to move or rotate only the origin and axes while the contents stay
where they are. Scaling is off in that mode.

`座標原点だけを動かす` をオンにすると、中身はその場に残したまま、原点と軸だけを動かす・回せます。
このあいだ拡縮はしません。

Characters inside a folder do not tilt. Rotating the folder moves them and turns them around the
vertical axis only; scaling it moves them without changing their size.

フォルダの中のキャラは傾きません。フォルダを回すと位置と縦軸の向きだけが変わり、拡縮すると
大きさは変わらずに位置だけが動きます。

### Studio folders / studioフォルダ

Map objects cannot go into Studio folders, so the editor has its own folders for them. A studio
folder only groups objects in this panel's list: the map's real hierarchy is not changed, and
CMD does not need to know about it.

マップの物はスタジオのフォルダに入れられないので、SME が専用のフォルダを用意しています。
studioフォルダはこのパネルのリストの上でまとめるだけで、マップの実際の親子は変えません。
CMD も studioフォルダを知る必要はありません。

| | |
|---|---|
| `新しいstudioフォルダにまとめる` | Select map objects first; they move into the new folder / マップの物を選んでから押すと、新しいフォルダに入る |
| `この中にstudioフォルダを作る` | With a studio folder selected, creates one inside it / studioフォルダを選んでいるとき、その中に作る |
| Drag a map row / マップの行をドラッグ | Drop on a studio folder row to put it in, on a row inside a folder to place it before that row, or on the `マップ` row to send it back to its original place / studioフォルダの行で離すと中へ、フォルダの中の行で離すとその前へ、「マップ」の行で離すと本来の場所へ戻る |
| Drag a studio folder row / studioフォルダの行をドラッグ | Nests it inside another studio folder, or back to the top on the `マップ` row / 別の studioフォルダの中へ入れ子に、「マップ」の行で最上段へ |
| `名前を変える` / `studioフォルダを解く` | Renames it, or removes it and moves its contents up one level. An empty one shows `空のstudioフォルダを消す` instead / 名前を変える。解くと中身はひとつ上へ。空のときは `空のstudioフォルダを消す` と出る |
| Toggle at the start of the row / 行の頭のトグル | Shows or hides everything inside / 中身全部の表示を切り替える |

Selecting a studio folder row selects everything inside and works like a Studio folder: rotation
is around the folder's origin, scaling is along its axes, and `座標原点だけを動かす` moves only the
origin and axes. The origin starts at the bottom center of the contents with world-aligned axes.
`位置 Reset` / `回転 Reset` put the contents back and the origin back at the bottom center of the
contents (with `座標原点だけを動かす` on, only the origin). Nested studio folders' origins follow
their parent. Origin changes are undone together with the objects.

studioフォルダの行を選ぶと中身がまとめて選ばれ、スタジオのフォルダと同じように操作できます。
回転はフォルダの原点の周り、拡縮はフォルダの軸に沿い、`座標原点だけを動かす` で原点と軸だけを
動かせます。原点の最初の位置は中身の足元の中央で、軸はワールドに揃っています。`位置 Reset` /
`回転 Reset` は中身を元に戻し、原点を中身の足元の中央へ置き直します（`座標原点だけを動かす` が
オンなら原点だけ）。入れ子の studioフォルダの原点も親と一緒に動きます。原点の変更も、物と一緒に
取り消せます。

### Characters' H motion values / キャラの H モーション

H motions have two values that adjust the pose to the body: `補助1` (height) and `補助2` (breast
size). The main game fills them from the female character's body. Studio leaves them at 0 unless
you change them, so furniture fitted to a pose in Studio can be off in the game — hands above or
below a desk, for example.

H モーションには、体に合わせて姿勢を変える値が2つあります。`補助1`（身長）と `補助2`（胸のサイズ）です。
本編は女キャラの体の値を入れますが、スタジオは触らなければ 0 のままです。そのため、スタジオで体位に
合わせた家具が、本編ではずれることがあります（机に置いた手が浮く・沈むなど）。

With characters selected, a `キャラの H モーション` section lists each one's current and in-game
values; a difference is shown in orange as `今 → 本編`. `本編の値にする` writes the in-game values.
Studio saves them in the scene.

キャラを選ぶと `キャラの H モーション` の欄が出て、キャラごとに今の値と本編の値を並べます。違えば
`今 → 本編` を橙で出します。`本編の値にする` で本編の値に書き換えます。値はスタジオがシーンに保存します。

| Character / キャラ | In-game value / 本編の値 |
|---|---|
| Female, one-female motion / 女1人の体位の女キャラ | Her own height and breast / 本人の身長・胸 |
| Male / 男キャラ | The first selected female's values; select his partner too, otherwise `?` / 最初に選んだ女キャラの値。相手も一緒に選ぶ（いなければ `?`） |
| Female, two-female motion / 女2人の体位の女キャラ | `補助1` = the partner's height; breast = the first selected female's / 補助1 は相手の身長、胸は最初に選んだ女キャラ |

Characters that are not in an H motion show `H モーションではない` and are left alone.

H モーションでないキャラは `H モーションではない` と出て、書き換えの対象になりません。

### Duplicating and deleting / 複製と削除

`複製` copies the selection. Map objects are copied under the same parent, named
`<name> (複製N)`; `複製解除` removes such a copy (and copies made from it). Studio items, folders,
lights and characters are copied with Studio's own copy function, under the same parent; a name
given in this editor is copied too.

`複製` は選んだものを写します。マップの物は同じ親の下に `元の名前 (複製N)` として写し、
`複製解除` でその写しを消します（写しから作った写しも一緒に）。スタジオのアイテム・フォルダ・
ライト・キャラは、スタジオ自身の複製で同じ親の下に写します（SME で付けた名前も写ります）。

`削除` deletes Studio items, folders, lights and characters, with everything inside them, in one
press, and it can be undone. Studio's own delete (the Delete key and the workspace's delete
button) is made undoable the same way. Only a delete that cannot be undone (a route or a camera
is inside) asks for a second press within 3 seconds. Map objects cannot be deleted; hide them
instead.

`削除` はスタジオのアイテム・フォルダ・ライト・キャラを、中に入っているものごと1回押しで消し、
取り消せます。スタジオ自身の削除（Delete キーとワークスペースの削除ボタン）も、同じように取り消せる
削除にしています。取り消せない削除（ルートかカメラが入っている）のときだけ、3 秒以内にもう一度
押したときに消します。マップの物は削除できません。非表示にしてください。

### Undo / 取り消し

| | |
|---|---|
| Studio / スタジオ | Z / Shift+Z (Ctrl+Z / Ctrl+Shift+Z also work) — goes into Studio's own undo history, in order with other Studio operations / スタジオ自身の履歴に入り、ほかの操作と順番どおりに戻る |
| Main game / 本編 | Ctrl+Z / Ctrl+Shift+Z, or `取り消し` / `やり直し` in the panel. Plain Z is the game's camera key and is left alone / またはパネルのボタン。Z 単独は本編のカメラの切り替えなので使わない |

Everything done in the panel can be undone: moving, rotating and scaling, showing and hiding,
duplicating and `複製解除`, deleting, renaming, changing parents, new folders, studio folder
operations, the H motion values, the baked-lighting switch and switching map lights.

パネルの操作は全部取り消せます。移動・回転・拡縮、表示・非表示、複製と `複製解除`、削除、名前の変更、
親子の変更、新しいフォルダ、studioフォルダの操作、H モーションの補助値、焼き込み照明の切り替え、
マップのライトの点け消しです。

A deleted object is kept hidden while its delete can still be undone. It is not in the workspace
and is not saved with the scene. Once the delete drops out of the history — for example when Studio
clears the history after you add an item — it is deleted for real.

削除したものは、取り消せるあいだは隠しておきます。ワークスペースには出ず、シーンにも保存されません。
削除が履歴から落ちると（アイテムを足したときにスタジオが履歴を消す、など）、本当に消します。

Undo does not react while you are typing in a text field. The Delete key and the workspace's
delete button go through SME's undoable delete. While you are typing in one of SME's text
fields, the Delete key only edits the text. Other operations done in Studio's own workspace
(copy and parent drag) are Studio's and behave as in Studio.

文字を入力している間は取り消しは効きません。Delete キーとワークスペースの削除ボタンは、SME の
取り消せる削除を通ります。SME の文字の欄に入力している間は、Delete キーは文字を消すだけです。
ワークスペースでのほかの操作（複製・親子のドラッグ）はスタジオのものなので、スタジオの振る舞いのままです。

### Saving / 保存

| | |
|---|---|
| Studio / スタジオ | Saved inside the scene PNG when you save the scene: map edits, studio folders, folder scales, item and character names. Positions of Studio items and the H motion values are Studio's own data / シーンを保存すると、シーン PNG の中に入る（マップの編集・studioフォルダ・フォルダの拡縮・アイテムとキャラの名前）。スタジオアイテムの位置と H モーションの補助値はスタジオ自身のデータ |
| Main game / 本編 | Map edits are saved in a CMD configuration when you save it in CMD / マップの編集は、CMD で設定を保存するとその設定に入る |

Loading a CMD configuration replaces the current edits with the configuration's.

CMD の設定を読み込むと、今の編集は設定の中身で置き換わります。

### Static batches and baked lighting / 静的バッチと焼き込み照明

Objects shown as `[静的]` in the tree were merged into a shared mesh when the map was built. The
first time you open such a map, the editor prepares the original map file in the background (a few
seconds; the panel shows the progress). After that they move like anything else.

ツリーで `[静的]` と出る物は、マップを作るときに1つのメッシュにまとめられたものです。
そのマップを初めて開くと、エディタが元のマップのファイルを裏で準備します（数秒。パネルに進み具合が
出ます）。準備が済めば、ほかの物と同じように動かせます。

On maps with baked lighting, a moved object's shadow stays where it was. `マップの焼き込み照明を外す`
removes the baked lighting for the whole map; light it with Studio lights instead.

焼き込み照明のマップでは、動かした物の影が元の位置に残ります。`マップの焼き込み照明を外す` で
マップ全体の焼き込み照明を外せます。その場合はスタジオのライトで照明を組んでください。

### The map's own lights / マップのライト

Lights built into a map mod often decide how the scene looks — a shadow that is too strong, for
example. Their strength, color and shadow cannot be edited, but each one can be switched off, and
the lighting can then be designed with Studio lights.

マップ MOD に入っているライトは、強すぎる影など、シーンの見た目を左右することがよくあります。
強さ・色・影は編集できませんが、ライトごとに消せるので、消したうえでスタジオのライトで照明を組めます。

`マップのライト` (under the baked-lighting switch) lists every light in the map, with its kind and
whether it casts a shadow. Lights have no shape, so they cannot be picked in the view; this list is
the way in.

`マップのライト`（焼き込み照明の切り替えの下）に、マップの中のライトが全部、種類と影の有無つきで
並びます。ライトには形が無く画面のクリックでは選べないので、ここが入口です。

| | |
|---|---|
| Check box / チェック | Switches the light only (`Light.enabled`). The object it sits on — a lamp, say — stays visible / ライトだけを点け消しする（`Light.enabled`）。ライトが付いている物（ランプなど）の形は残る |
| Name / 名前 | Selects the light in the tree. Its direction can then be changed with the rotation controls / ツリーでそのライトを選ぶ。回転で向きを変えられる |
| `影あり` | The light casts shadows / 影を落とすライト |
| `焼き込み専用` | The light only feeds baked lighting. Switching it off changes nothing on screen; its light is in the baked lighting / 焼き込みにしか効かないライト。消しても画面は変わらない（明るさは焼き込み照明に入っている） |

In the tree, rows with a light are marked `[ライト]`, or `[ライト消]` when it is switched off.
The switch is saved with the scene, and CMD switches the same lights off in the main game.

ツリーでは、ライトの付いた行に `[ライト]`（消していれば `[ライト消]`）と出ます。
点け消しはシーンに保存され、本編でも CMD が同じライトを消します。

To replace the map's lighting:

1. Switch the map's lights off in `マップのライト`.
2. Light the scene with Studio lights. In the main game, CMD recreates their direction, position,
   color, intensity, range, spot angle, on/off, shadow and target. Lights from mods are not recreated.
3. Set how dark the shadows are with `影` in CMD's brightness correction. It is saved with each CMD
   configuration.

On maps with baked lighting, the baked brightness and shadows stay after the lights are off.
Use `マップの焼き込み照明を外す` as well.

マップの照明を組み直す手順:

1. `マップのライト` でマップのライトを消します。
2. スタジオのライトで照明を組みます。向き・位置・色・強さ・範囲・スポットの角度・オン/オフ・影・
   照らす対象は、本編でも CMD が再現します。MOD のライトは再現されません。
3. 影の濃さは、CMD の明るさ補正の `影` で決めます。CMD の設定ごとに保存されます。

焼き込み照明のマップでは、ライトを消しても焼き込まれた明るさと影が残ります。
`マップの焼き込み照明を外す` も一緒に使ってください。

---

## Configuration / 設定項目

| Section | Key | Default | |
|---|---|---|---|
| 1. General | `Language` | `Japanese` | Language of the panel and of the settings screen. Radio buttons `日本語` / `English` / パネルと設定画面の表示の言語。ラジオボタンで `日本語` / `English` |
| 1. General | `Panel Hotkey` | *(none / なし)* | Opens and closes the panel / パネルの開閉 |
| 1. General | `Panel Scale` | `1` | Panel scale, 0.5–3 / パネルの拡大率 |
| 1. General | `Panel Position` | `(-1, -1)` | Remembered panel position; negative = bottom right / パネルの位置。負なら右下 |
| 1. General | `Panel Size` | `(460, 860)` | Remembered panel size; drag the bottom-right corner to change it / パネルの大きさ。右下の角のドラッグで変わる |
| 2. Mouse Sensitivity | `1 Move Min` / `2 Move Max` | `0.002` / `0.1` | Move, m per pixel, at the pad center / edge (wedge left / right) / 移動。パッドの中心・外側（くさびの左端・右端）での 1px あたりの m |
| 2. Mouse Sensitivity | `3 Rotate Min` / `4 Rotate Max` | `0.02` / `1.0` | Rotate, degrees per pixel / 回転。1px あたりの度 |
| 2. Mouse Sensitivity | `5 Scale Min` / `6 Scale Max` | `0.0002` / `0.01` | Scale, ratio per pixel / 拡縮。1px あたりの比率 |
| 9. Debug | `Pick Diagnosis Log` | `false` | Logs what Ctrl+click picking saw / Ctrl+クリックの判定の中身をログに出す |

`1. General / Show Help` (default `true`) keeps the state of `説明文表示` in the panel. It is not shown in
ConfigurationManager. / `1. General / Show Help`（既定 `true`）はパネルの `説明文表示` の状態を覚える項目で、
ConfigurationManager には出しません。

The Key column is the name in the config file, and it stays the same in both languages.
ConfigurationManager shows each setting under a name in the chosen language instead
(for example `Panel Hotkey` is shown as `パネルのホットキー` in Japanese and `Panel hotkey` in English).
The panel switches as soon as you change `Language`; ConfigurationManager shows the new names
the next time you open it. Logs stay in Japanese. The labels quoted in this document are the Japanese ones.

Key の列は設定ファイルの中の名前で、どちらの言語でも変わりません。ConfigurationManager では、
選んだ言語の名前で出ます（たとえば `Panel Hotkey` は日本語では `パネルのホットキー`、英語では `Panel hotkey`）。
`Language` を変えるとパネルはすぐ切り替わります。ConfigurationManager は次に開いたときに新しい名前になります。
ログは日本語のままです。この文書に引いている画面の文言は、日本語の表示のものです。

---

## Known limitations / 既知の制限

- **Thin objects such as pipes can be hard to pick.** Sometimes a larger object behind is chosen.
  Use `奥 ▶` or the tree.
  **パイプのような細い物は選びにくいことがあります。** 後ろの大きな物が選ばれる場合があります。
  `奥 ▶` かツリーを使ってください。
- **Transparent parts count as hits.** Cut-out leaves or wire mesh are picked even where you can see
  through them.
  **透けている部分も当たりになります。** 葉や金網の抜けた部分を押しても選ばれます。
- **H points do not move with furniture.** They are separate objects in the map and cannot be
  edited here.
  **H ポイントは家具と一緒には動きません。** マップの中の独立した物で、ここでは編集できません。
- **In the main game, only the H scene's own map can be edited.** Anything brought in by CMD
  is excluded. **On `[CMD] Blank Stage` the editor is not available at all** — the panel only says
  so; edit custom map scenes in Studio. Outside H scenes the panel cannot be opened.
  **本編で編集できるのは、H シーンのマップそのものだけです。** CMD が持ち込んだものは対象外です。
  **`[CMD] Blank Stage` の上ではエディタは使えません**（パネルにはその知らせだけが出ます）。
  カスタムマップのシーンはスタジオで編集してください。H シーンの外ではパネルを開けません。
- **Studio folders are saved only in Studio scenes.** They can be made in the main game too, but
  are not stored in CMD configurations.
  **studioフォルダはスタジオのシーンにだけ保存されます。** 本編でも作れますが、CMD の設定には
  入りません。
- **Scaling a folder along one axis is approximate for objects placed at an angle.** A transform
  cannot be skewed. Uniform scaling, and objects aligned with the folder's axes, are exact.
  **フォルダを一方向だけ拡縮すると、斜めに置いた物は近似になります。** Transform は歪みを
  表せないためです。同じ比率での拡縮と、フォルダの軸に揃った物は正確です。
- **A delete that includes a route or a camera cannot be undone.** Such a selection is deleted
  with Studio's own delete, and Studio's undo history is cleared.
  **ルートかカメラが入っているものの削除は取り消せません。** その選択はスタジオ自身の削除で消し、
  スタジオの取り消し履歴も消えます。
- **In two-female H motions, a character's own height cannot be matched.** Studio has only one
  height slot (`補助1`), which those motions use for the partner's height.
  **女2人の体位では、本人の身長はそろえられません。** スタジオの身長の欄は `補助1` の1つだけで、
  その体位では相手の身長に使われるためです。
- **Animated items overwrite moved bones.** A warning is shown. Items with FK cannot have their
  rotation edited (`[FK]`), and parts switched by item options cannot be shown or hidden here
  (`[オプション]`).
  **アニメーション付きのアイテムは、動かした骨をアニメが上書きします。** 警告が出ます。
  FK のアイテムは回転を編集できず（`[FK]`）、オプションで切り替わる部品は表示を変えられません
  （`[オプション]`）。
- **Some maps are split into objects in a way that makes editing impractical.** That is how the
  map was built, not a static-batch problem.
  **物の分け方の都合で、編集が現実的でないマップもあります。** マップの作りによるもので、
  静的バッチの問題ではありません。
- **Edits are tied to the map.** Switching the map in Studio discards the edits for the old map.
  Studio folders made on another map are kept but cannot be used; the panel offers to discard them.
  **編集はマップに結び付いています。** スタジオでマップを切り替えると、前のマップの編集は捨てます。
  別のマップで作った studioフォルダは残りますが使えません（パネルから捨てられます）。

---

## For developers / 開発者向け仕様解説

This section is for people (and AI assistants) reading the source. It describes the current
design and why it is that way, not the development history.

ソースを読む人（と AI）向けの章です。今の設計と、そうした理由を書きます。開発の経緯は書きません。

### Architecture / 構成

```
Plugin.Update
  ├ hotkey / toolbar button → EditorPanel.Visible
  ├ Studio: SceneController.ProcessPending   apply edits once the map has finished loading
  │ Game:   GameBridge.Update                apply edits received from CMD once the map is ready
  ├ Studio: StudioUndo.Update                delete for real what can no longer be undone
  ├ Studio: HideVanillaGuide                 hide the selected objects' gizmo while the panel is open
  └ Unbatcher.Update                         prepare the original bundle, unbatch on demand, baked lighting
EditorPanel.OnGUI
  ├ tree: MapTarget (map) / StudioTarget (Studio items) / ItemTarget (inside an item)
  ├ MapLayout         studio folders (list-only grouping of map objects)
  ├ StudioOrganize    rename, parent, duplicate, selection sync
  ├ StudioUndo        undo steps for organizing: delete (hide), duplicate, folders, parents, names, studio folders
  ├ HAnimeParams      characters' H motion values (補助1 / 補助2)
  ├ Picker            Ctrl+click → GPU picking
  └ TransformPad      pad / wedges / numeric fields → EditState
                      folders: StudioGroup (Studio folders) / MapLayout origins (studio folders)
EditState            original values, edits, clones, undo commands (+ studio folder origins)
LightGuide           light range lines while dragging
```

The editor runs in both processes. `Plugin.InStudio` decides which side is active: scene saving,
Studio items and Studio's undo only in Studio; `GameBridge` and its own undo history only in the
main game.

エディタは両方のプロセスで動きます。`Plugin.InStudio` でどちら側かを分けます。シーンへの保存・
スタジオアイテム・スタジオの取り消しはスタジオだけ、`GameBridge` と自前の取り消しの履歴は本編だけです。

### Source map / ソースの地図

| File | |
|---|---|
| `Plugin.cs` | Entry point, config, toolbar button, hiding Studio's gizmo, per-frame dispatch / 入口・設定・ツールバーのボタン・バニラのギズモを隠す・毎フレームの振り分け |
| `Targets.cs` | `EditTarget` — the map, an item's inside, or Studio bodies, behind one interface. `StudioBody` reads and writes Studio's `ChangeAmount` / マップ・アイテムの中・スタジオの本体を同じ UI で扱うための抽象。`StudioBody` がバニラの `ChangeAmount` を読み書きする |
| `EditState.cs` | Edits, original values, clones, undo / redo commands / 編集・元の値・複製・取り消しの命令 |
| `EditorPanel.cs` | The IMGUI panel and the tree / IMGUI のパネルとツリー |
| `TransformPad.cs` | Pad, wedges, numeric fields, axis overlay, group transforms for studio folders / パッド・くさび・数値欄・軸の表示・studioフォルダの変形 |
| `StudioGroup.cs` | Studio folders as groups: folder scale values, scaling the contents, origin-only moves / スタジオのフォルダをグループとして扱う。拡縮の値・中身の拡縮・原点だけ動かす |
| `StudioOrganize.cs` | Rename, parent, duplicate, delete, selection sync with the workspace / 名前・親子・複製・削除・ワークスペースとの選択の同期 |
| `StudioUndo.cs` | Undo / redo for organizing: delete by hiding, duplicate, new folder, parents, names, studio folders, baked lighting / 整理の取り消し。隠す削除・複製・新しいフォルダ・親子・名前・studioフォルダ・焼き込み照明 |
| `HAnimeParams.cs` | Characters' H motion values: in-game values and writing them / キャラの H モーションの補助値。本編の値の決め方と書き換え |
| `MapLayout.cs` | Studio folders: members by path, origin / axes / scale, save / load / studioフォルダ。道筋で覚える中身・原点・軸・拡縮・保存と読込 |
| `LightGuide.cs` | Draws the selected lights' range lines during a drag / ドラッグ中に、選んだライトの範囲の線を描く |
| `Picker.cs` | GPU picking and the selection outline / GPU ピッキングと選択の枠線 |
| `Unbatcher.cs` | Static-batch handling and the baked-lighting switch for the current map / 今のマップの静的バッチと焼き込み照明 |
| `SceneController.cs` | Studio scene save / load / copy through HS2API / スタジオのシーンの保存・読込・コピー（HS2API 経由） |
| `GameBridge.cs` | The public entry point CMD calls in the main game / 本編で CMD が呼ぶ窓口 |
| `UiAssets.cs`, `Assets/` | Pad images and the toolbar icon, embedded in the DLL. Cut out by `../tools/make_ui_assets.py` / パッドの絵とツールバーの絵。DLL に埋め込み |
| `Lang.xml` | The English text for the panel and the settings, embedded in the DLL. Each entry maps the Japanese source text to English / パネルと設定の英語の文。DLL に埋め込む。日本語の原文から英語への対応表 |
| `../Shared/` | Save format, static-batch code and Japanese / English display (`UiText.cs`), **shared with CMD** / 保存形式・静的バッチの処理・日英の表示（`UiText.cs`）。**CMD と共有** |

### Data formats / 保存形式

Edits are stored in **ExtensibleSaveFormat** scene data under the ID
`com.isimodaman.hs2.studiomapeditor` (the plugin GUID; **must not change after release**).
`PluginData.version` is the **format** version, currently `1`. In the main game, CMD stores the
map-edit part of the same structure in its configuration as `mapEdit`.

編集は **ExtensibleSaveFormat** のシーンデータに、ID `com.isimodaman.hs2.studiomapeditor`
（プラグイン GUID。**配布後は変えない**）で保存します。`PluginData.version` は**形式**の版数で、
今は `1` です。本編では CMD が、同じ構造のうちマップの編集の部分を設定の `mapEdit` に入れます。

Only plain types are used (dictionaries, arrays, numbers, booleans, strings), so a reader does not
need any shared type. Readers accept any numeric width and ignore unknown keys; fields are added
without raising the version.

素の型（辞書・配列・数値・真偽・文字列）だけを使うので、読む側は型を共有しなくても読めます。
読む側は数値の幅の揺れを許し、知らないキーを無視します。項目を足すだけなら版数は上げません。

**Map edits / マップの編集**

| Key | |
|---|---|
| `map` | `no`, `guid`, `name`, `bundle`, `asset`, `noLightmap`. Matching uses `bundle` + `asset`; older data falls back to `guid`, then `no` / 照合は `bundle` + `asset`。古いデータは `guid`、それも無ければ `no` |
| `entries[]` | `item` (optional; item key, absent = the map), `names[]`, `dups[]`, `flags`, `active`, `pos[3]`, `rot[4]` (quaternion), `scl[3]`, `light` |
| `clones[]` | `names[]`, `dups[]` (the source), `name` (the copy). Omitted when empty / 元のパスと写しの名前。無ければ書かない |

- **Paths are arrays of names**, with `dups[i]` = "the n-th sibling with this name". Names may
  contain `/` or `[`, so nothing is joined into a string.
  **パスは名前の配列**で、`dups[i]` は「同じ名前の兄弟の中で何番目か」。名前に `/` や `[` が
  入りうるので文字列に連結しません。
- **Only changed fields are written** (`flags`: 1 = active, 2 = position, 4 = rotation, 8 = scale,
  16 = light on/off),
  and only those are applied. Values are **absolute local values**, never deltas.
  **変えた項目だけを書き**（`flags`）、読む側もそれだけを当てます。値は**ローカルの絶対値**で、
  差分では持ちません。
- **Clones are created before entries are applied**, in stored order. A clone's own position is an
  ordinary entry whose path contains the clone's name.
  **複製は、編集を当てる前に保存順に作ります。** 複製の位置は、パスに複製の名前を含む通常の
  エントリです。
- A reader that sees a newer format version than it knows skips everything and warns.
  自分の知らない新しい版を見た読む側は、全件を飛ばして警告します。

**Studio only / スタジオだけのもの** — keys are Studio's `dicKey` at save time; on load they are
mapped to the new objects through HS2API's `loadedItems`, and copied in `OnObjectsCopied`.

**スタジオだけのもの** — キーは保存時のスタジオの `dicKey`。読込では HS2API の `loadedItems` で
新しい物に対応させ、コピーでは `OnObjectsCopied` で値を写します。

| Key | |
|---|---|
| `itemNameKeys` / `itemNames` | Item and character names (Studio does not save them; a character's card name is not changed) / アイテム・キャラの名前（スタジオは保存しない。キャラカードの名前は変えない） |
| `folderScaleKeys` / `folderScales` | Studio folder scale values, xyz flattened. Values of 1 are not written / スタジオのフォルダの拡縮の値（xyz を並べる）。1 のものは書かない |
| `mapFolderIds`, `mapFolderNames`, `mapFolderParents` | Studio folders and their nesting / studioフォルダと入れ子 |
| `mapFolderHasOrigin`, `mapFolderXforms` | Origin, axes and scale per folder (pos 3 + rot 4 + scale 3) / フォルダごとの原点・軸・拡縮（位置3＋回転4＋拡縮3） |
| `mapMemberFolders`, `mapMemberLens`, `mapMemberNames`, `mapMemberDups` | Members by path, in order / 中身を道筋で、並び順に |
| `mapLayoutBundle`, `mapLayoutAsset`, `mapLayoutGuid`, `mapLayoutNo` | The map the studio folders belong to. They are used only on that map and not read on import / studioフォルダを作ったマップ。そのマップのときだけ使い、取り込みでは読まない |

Studio folders never change the map: moving one writes ordinary per-object edits (`entries[]`),
so CMD reproduces the result without knowing about studio folders.

studioフォルダはマップを変えません。動かした結果は物ごとの通常の編集（`entries[]`）として書くので、
CMD は studioフォルダを知らなくても結果を再現します。

The full specification is `../documents/StudioMapEditor 保存形式 v1（案）.md`; the Studio item
integration is described in `../documents/SME スタジオアイテム統合 仕様.md`.

詳しい仕様は `../documents/StudioMapEditor 保存形式 v1（案）.md` に、スタジオアイテムの統合は
`../documents/SME スタジオアイテム統合 仕様.md` にあります。

### Interfaces / 外部との接点

**`HS2StudioMapEditor.GameBridge`** — called by CMD by type name, without a reference.
**The type name and method signatures must not change after release.**

**`HS2StudioMapEditor.GameBridge`** — CMD が参照なしで型名から呼びます。
**型名とメソッドの形は配布後に変えません。**

| Method | |
|---|---|
| `int MapEditCount()` | Number of edits on the current map (nodes + clones + baked-lighting switch). Enables CMD's save button / 今のマップの編集の数。CMD の保存ボタンの判定に使う |
| `Dictionary<string, object> ExportMapEdit()` | The edits in the save format, or `null` when there are none / 保存形式の辞書。無ければ `null` |
| `void ImportMapEdit(int version, IDictionary data)` | Replace the current edits with `data`; `null` means "no edits". Applied once the map is ready / 今の編集を `data` で置き換える。`null` は編集なし。マップが揃ってから当てる |

**Also used / ほかに使っているもの**

| | |
|---|---|
| HS2API `StudioSaveLoadApi` / `SceneCustomFunctionController` | Scene save / load / copy; old-key → new-object map on import / シーンの保存・読込・コピー。取り込み時のキーの対応表 |
| HS2API `SimpleToolbarToggle` | The left-toolbar button / 左ツールバーのボタン |
| Studio `ChangeAmount`, `TreeNodeCtrl.SetParent`, `AddObjectFolder` | Studio items are written through Studio's own data, so Studio saves them / スタジオアイテムはバニラのデータに書くので、保存はバニラのまま |
| Studio `UndoRedoManager` | Edits and organizing steps are pushed as `ICommand`s / 編集と整理の手を `ICommand` で積む |
| Studio `dicObjectCtrl`, `dicInfo`, `sceneInfo.dicObject`, `ManipulatePanelCtrl.OnDelete` | Hiding a deleted object from Studio's lists and closing the manipulate panels / 削除したものをスタジオの一覧から外して隠す・右の操作パネルを閉じる |
| Studio `LightLine.DrawLine` | Light range lines during a drag / ドラッグ中のライトの範囲の線 |
| Reflection: `TreeNodeCtrl.AddSelectNode`, `GuideObject.roots` (non-public) | Adding to the workspace selection; hiding the selected objects' gizmo / ワークスペースの複数選択、選んだ物のギズモを隠す |
| Reflection: `TreeNodeCtrl.m_TreeNodeObject`, `UndoRedoManager.undo` / `redo` (non-public) | The workspace's top-level order; finding deletes that dropped out of the history / ワークスペースの最上段の並び。履歴から落ちた削除を見つける |
| `Camera.onPostRender` | Draws the selection outline / 選択の枠線を描く |
| Win32 `GetAsyncKeyState`, `SetCursorPos` | Mouse buttons during a drag, and keeping the cursor from hitting the screen edge / ドラッグ中のボタン判定と、カーソルを画面の端で止めないため |
| `Renderer.SetStaticBatchInfo` (internal), Sideloader's table | See CMD's README / CMD の README を参照 |

Two Harmony patches, Studio only:

- A prefix on `Studio.InitScene` hands hidden (deleted but undoable) objects back to Studio's
  lists before a scene load or reset, so Studio cleans them up.
- A prefix on `WorkspaceCtrl.OnClickDelete` (the Delete key and the workspace's delete button)
  runs SME's undoable delete instead. A selection that cannot be hidden (a route or a camera) is
  left to Studio's delete. The Delete key does nothing while one of SME's text fields has focus.

Harmony パッチはスタジオだけで2つです。

- `Studio.InitScene` の前置きで、隠している（削除したが取り消せる）物をスタジオの一覧へ戻し、
  シーンの読み直し・初期化でスタジオに片付けさせます。
- `WorkspaceCtrl.OnClickDelete`（Delete キーとワークスペースの削除ボタン）の前置きで、SME の
  取り消せる削除に差し替えます。隠せない選択（ルート・カメラ入り）はスタジオの削除に任せます。
  SME の文字の欄にフォーカスがある間の Delete キーでは何もしません。

### Design decisions / 設計上の判断

- **The translation table is embedded in the DLL, keyed by the Japanese source text.** A separate
  file next to the DLL would silently fall back to Japanese if it were left out of a package.
  A missing entry shows the Japanese text and logs `[LANG]` once. Config file keys are never
  translated: renaming a key makes it a different setting and resets its value.
  **訳の表は DLL に埋め込み、日本語の原文を見出しにします。** DLL の隣の別ファイルにすると、
  配布物に入れ忘れたとき黙って日本語に戻ります。表に無い文は日本語のまま出て、`[LANG]` を1回ログに出します。
  設定ファイルの項目名は訳しません。名前を変えると別の項目になり、値が既定へ戻るためです。
- **Picking is done on the GPU, not with colliders.** Map meshes rarely have colliders and are
  often unreadable from the CPU. On click, the candidate renderers are redrawn in flat unique
  colors into a 1×1 target (the projection is zoomed so that the cursor's pixel fills it). Depth
  is resolved by the GPU, so the result matches what is on screen, including static batches and
  skinned meshes. If the flat-color shader is missing, bounds-vs-ray is used instead.
  **選択はコライダーではなく GPU で判定します。** マップのメッシュにはコライダーがほとんど無く、
  CPU から読めないことも多いためです。クリックした瞬間だけ、候補の Renderer を物ごとに違う単色で
  1×1 の画像に描き直します（カーソルの1画素が画像全体に写るよう投影を拡大）。前後は GPU の深度が
  決めるので、静的バッチや骨で変形するメッシュでも画面の見た目どおりになります。単色のシェーダーが
  無ければ、外接箱とレイの当たりで代用します。
- **One press decides both the element and the sensitivity.** The game's own character controls
  keep sensitivity on a separate slider, which breaks the rhythm. The pad and wedges remove it.
  **1回の押下で、動かす要素と感度をまとめて決めます。** 本編のキャラの操作は感度が別のスライダーで、
  テンポが悪くなります。パッドとくさびはそれを無くすための形です。
- **One set of controls, separate storage.** Map objects and parts inside items are written to
  their transforms and saved in this editor's format; Studio items and folders are written to
  Studio's `ChangeAmount` and saved by Studio. Only what Studio cannot hold (item and character
  names, folder scales, studio folders) is saved by this editor.
  **操作の窓口はひとつ、書き込み先は別。** マップの物とアイテムの中の部品は Transform に書いて
  SME の形式で保存し、スタジオのアイテム・フォルダはバニラの `ChangeAmount` に書いてバニラが保存
  します。SME が保存するのは、バニラが持てないもの（アイテム・キャラの名前・フォルダの拡縮・
  studioフォルダ）だけです。
- **A map light is switched by its component, not its object.** Map mods sometimes put the light
  on the same object as a lamp's mesh; hiding the object would take the lamp with it. The switch
  covers only the lights on that object itself, so a light deeper down is its own entry.
  **マップのライトは、物ではなく部品で点け消しします。** MOD によってはランプの形とライトが同じ物に
  付いていて、物ごと隠すとランプまで消えるためです。対象はその物自身に付いたライトだけで、
  下の物のライトはその物のエントリで扱います。
- **Folders are groups with a fixed origin.** Studio folders cannot be scaled and children cancel
  their parent's scale, so folder scaling is done by the editor: every member's world position and
  size is computed first, then written parent first. The origin and axes are fixed, not
  recomputed from the selection each time, because the real use is "a table and what is on it".
  **フォルダは原点が決まったグループです。** スタジオのフォルダは拡縮できず、子は親の拡縮を
  打ち消すので、フォルダの拡縮は SME が行います。先に中身全部のワールドの位置と大きさを決めてから、
  親から順に書きます。原点と軸は選ぶたびに計算し直さず固定です。使い方の実態が「テーブルとその上の物」
  だからです。
- **Delete hides instead of destroying.** The object is detached to the top level the way Studio
  does it (world position kept), deactivated, and removed from Studio's lists and the workspace,
  so it is neither shown nor saved. Undo puts the same instance back under its old parent at its
  old place in the list. Rebuilding it from saved data instead would lose other plugins' data
  (MaterialEditor and the like) and break earlier history entries that point to the object.
  Undoing a duplicate or a new folder hides the new objects the same way.
  **削除は壊さずに隠します。** スタジオと同じやり方で最上段へ外し（ワールドの位置は保つ）、止めて、
  スタジオの一覧とワークスペースから外すので、画面にも保存にも出ません。取り消しは同じ物を元の親の
  元の並びへ戻します。保存データから作り直す方式だと、ほかのプラグインのデータ（MaterialEditor など）
  と、それより前の履歴が指す物が失われるためです。複製・新しいフォルダの取り消しも、同じように作った
  ものを隠します。
- **Parent changes are undo steps.** Each step records the old and new parent and the place in the
  list, and the transform values on both sides. Because undo always restores the parent before any
  older value, the history no longer has to be cleared.
  **親子の変更も取り消しの手にします。** 1手ごとに前と後の親・並びの位置・位置の値を控えます。
  取り消しは必ず親を戻してから前の値を戻す順になるので、履歴を消さなくて済みます。
- **Studio folders are list-only.** Map objects are matched by path, so actually re-parenting them
  would break matching. A studio folder remembers its members by path and only changes how the
  list is drawn and what a selection contains.
  **studioフォルダはリストの上だけのものです。** マップの物は道筋で照合するので、実際に親を
  付け替えると照合が壊れます。studioフォルダは中身を道筋で覚え、リストの見せ方と選ぶ範囲だけを変えます。
- **Studio's gizmo is hidden per object, not per layer.** Light models share the gizmo's layer,
  so hiding the layer would also hide the light arrows.
  **バニラのギズモは層ではなく物ごとに隠します。** ライトのモデルがギズモと同じ層にいるので、
  層ごと隠すとライトの矢印まで消えるためです。
- **Static batches are undone per object, at run time.** See CMD's README.
  **静的バッチは実行時に、物ごとに外します。** CMD の README を参照。
- **Mouse buttons are read with `GetAsyncKeyState` during a drag.** KKAPI swallows
  `Input.GetMouseButton` while the cursor is over a plugin window.
  **ドラッグ中のマウスのボタンは `GetAsyncKeyState` で読みます。** カーソルがプラグインの窓の上にある
  間、KKAPI が `Input.GetMouseButton` を潰すためです。

### Pitfalls / 落とし穴

- **Studio and the main game have different `Assembly-CSharp.dll` files.** The editor only uses
  types present in both; check new ones against the game's assembly too.
  **スタジオと本編の `Assembly-CSharp.dll` は別物です。** エディタは両方にある型だけを使います。
  新しく使う型は本編のアセンブリでも確かめること。
- **Studio's map finishes loading after the scene does** (`Studio.Map.isLoading`). Edits are kept
  pending until the map is there.
  **スタジオのマップは、シーン本体より遅れて読み終わります**（`Studio.Map.isLoading`）。
  編集はマップが揃うまで保留します。
- **`Object.Destroy` is deferred to the end of the frame.** When clones are rebuilt with the same
  names in the same frame, the old ones must be detached first.
  **`Object.Destroy` はフレームの終わりまで遅れます。** 同じフレームで同じ名前の複製を作り直すときは、
  古いものを先に切り離すこと。
- **Plain Z is a camera key in H scenes.** Only Ctrl+Z / Ctrl+Shift+Z are used in the main game.
  **H シーンでは Z 単独がカメラのキーです。** 本編では Ctrl+Z / Ctrl+Shift+Z だけを使います。
- **A Studio body's `ChangeAmount.scale` is a world scale** (`calcScale` divides by the parent's
  scale). Local scales must be multiplied by the parent's scale before writing.
  **スタジオの本体の `ChangeAmount.scale` はワールドの拡縮です**（`calcScale` が親の拡縮で割る）。
  ローカルの拡縮は、親の拡縮を掛けてから書くこと。
- **Studio's undo history holds parent-relative values.** Every parent change made by this editor
  must go into the history as a step (`StudioUndo`); otherwise undoing an older move sends the
  object to the wrong place.
  **スタジオの取り消し履歴は親を基準にした値です。** SME が親子を変えるときは必ず手として履歴に
  積むこと（`StudioUndo`）。積まないと、古い移動を戻したときに別の場所へ飛びます。
- **Hidden objects are outside Studio's lists.** `Studio.InitScene` destroys only what is in
  `dicInfo` and the top-level node list, so hidden objects must be put back first, and a delete
  that drops out of the history must be finished with Studio's own delete. A hidden object keeps
  its `dicKey`, so no new object takes it.
  **隠した物はスタジオの一覧の外にあります。** `Studio.InitScene` は `dicInfo` と最上段の並びに
  あるものしか消さないので、先に戻すこと。履歴から落ちた削除は、スタジオ自身の削除で片付けること。
  隠した物は `dicKey` を持ったままなので、新しい物に同じキーは使われません。
- **KKAPI toolbar icons must be 32×32.** A larger image is cropped to its bottom-left 32×32.
  **KKAPI のツールバーの絵は 32×32 でなければなりません。** 大きい絵は左下の 32×32 だけが使われます。

---

## Building from source / ソースからのビルド

Game and BepInEx assemblies are **not redistributed**. Copy the DLLs listed in
`StudioMapEditor.csproj` into `lib\` first (including `UniRx.dll` and `Cinemachine.dll` from the
game's `Managed` folder). **Use Studio's `Assembly-CSharp.dll`** (`StudioNEOV2_Data\Managed\`); the
build also succeeds against the main game's one, but the shipped DLL is built against Studio's.
`AssetsTools.NET.dll` 3.0 and its `netstandard.dll` also go in `lib\`.

ゲーム本体と BepInEx のアセンブリは**同梱していません**。`StudioMapEditor.csproj` に並ぶ DLL を
`lib\` へコピーしてください（ゲームの `Managed` にある `UniRx.dll` と `Cinemachine.dll` も）。
**`Assembly-CSharp.dll` はスタジオのもの**（`StudioNEOV2_Data\Managed\`）を使います。本編のもの
でもビルドは通りますが、配布物はスタジオのものでビルドしています。`AssetsTools.NET.dll` 3.0 と、
その `netstandard.dll` も `lib\` に置きます。

```bash
dotnet build -c Release
```

Target framework is .NET Framework 4.6, C# 7.3. The output is `bin\Release\HS2StudioMapEditor.dll`.

ターゲットは .NET Framework 4.6 / C# 7.3。出力は `bin\Release\HS2StudioMapEditor.dll` です。

---

## Credits / クレジット

- Design, specification, UI/UX, pad artwork — **isimodaman**
  企画・仕様策定・UI/UX設計・パッドの絵 — **いしもだマン**
- Implementation — **Claude (Anthropic)**
  コーディング・実装 — **Claude (Anthropic)**
- Testing — **isimodaman**
  動作確認・テスト — **いしもだマン**

The idea comes from **Map Controller** by mikke. This editor is a separate implementation; HS2
Custom Map Director can convert scenes made with Map Controller.

発想の元は mikke 氏の **Map Controller** です。本エディタは別の実装で、Map Controller で作った
シーンは HS2 Custom Map Director で変換できます。

---

## License / ライセンス

MIT License — see [LICENSE](LICENSE).

Note that this licence covers **this plugin's source code only**. Game assemblies referenced
at build time remain the property of their respective owners and are not covered.

このライセンスが及ぶのは**本プラグインのソースコードのみ**です。
ビルド時に参照するゲーム側アセンブリは各権利者に帰属し、対象外です。

### Bundled files / 同梱物

| File | License |
|---|---|
| `AssetsTools.NET.dll` | [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET) — MIT |
| `netstandard.dll` | .NET Standard facade — MIT |
