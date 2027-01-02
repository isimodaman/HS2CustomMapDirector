using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HS2MapEdit;
using static HS2MapEdit.UiText;   // v0.21.0.0: 画面の文字の訳（L・F。Shared/UiText.cs）
using KKAPI.Studio;
using KKAPI.Utilities;
using Studio;
using UnityEngine;
using UnityEngine.EventSystems;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// IMGUI のパネル。対象（マップ／アイテム）の中身をツリーで出し、選んだノードを編集する。
    /// 作法は reference_documents の「IMGUIパネル実装のノウハウ」に従う
    /// （不透明な背景、GUI.matrix で拡縮、GUIStyle の使い回し、数値はキー入力も可）。
    ///
    /// 選択（v0.3.0.0、作者 の指定。v0.19.0.0 で一般的な GUI の作法に揃えた。2026-11-29 作者）:
    ///   画面で Ctrl + クリック              … その位置の一番手前を選ぶ。同じ場所でもう一度なら1枚奥
    ///   画面で Ctrl + Alt + クリック        … 一番手前を選択に足す／外す（トグル）
    ///   ツリーの行をクリック・Ctrl + クリック … その行だけを選ぶ（それまでの選択は外す）
    ///   ツリーの行を Ctrl + Alt + クリック  … 選択に足す／外す（トグル）
    ///   ツリーの行を Ctrl + Shift + クリック … 始点と終点を交互に指定。終点で、始点からの同じ親の行をまとめて足す
    /// 画面では修飾キーなしのクリックでは何も選ばない（不意に別のオブジェクトが選ばれるのを防ぐ）。画面の Shift+Ctrl+クリックも何もしない。
    ///
    /// 複数選択の編集は「主の選択（最後に選んだもの）の値を出し、変えた分だけを全部に足す」。拡縮は比率で掛ける。
    ///
    /// v0.10.0.0（2026-11-02 作者 の方針）: スタジオに置いたアイテム・フォルダの本体も、マップの物と同じ窓口で扱う。
    /// ツリーは「マップ」「スタジオアイテム」の2つの節。画面のクリックは既定でアイテム本体を選ぶ（部品を選ぶ切り替えあり）。
    /// 本体の選択はスタジオのワークスペースの選択と両方向に合わせる（バニラのギズモ・数値欄と同じ物を指す）
    /// </summary>
    internal class EditorPanel
    {
        private const int WindowId = 0x534D4531;   // "SME1"
        // v0.12.0.0: パネルの大きさは右下の角のドラッグで変える。高さは 1080 と画面の高さまで（2026-11-03 作者）。
        // 中身が入りきらないときは中をスクロールする。ツリーの高さは、パネルの高さに合わせて伸び縮みさせる
        private const float MinWidth = 440f, MinHeight = 320f, MaxHeight = 1080f;
        private const float GripSize = 16f;
        private const float MinTreeHeight = 120f;
        private const float FitSlack = 4f, FitBand = 12f;   // v0.12.1.0: ツリーの高さを合わせるときの余り（下の Repaint の注記）
        private const float SectionGap = 12f;   // v0.6.13.0: 下の部分の区切りの間隔
        private const int MaxListRows = 300;
        private const float ClickSlop = 6f;         // これ以上動いたらドラッグ（カメラ操作）とみなす

        public bool Visible;

        private Rect rect = new Rect(-1, -1, 460, 860);
        private bool positioned;
        private bool shownLast;   // v0.22.2.0: 前の OnGUI で出していたか（開き直しを見分ける）
        private float scale = 1f;
        private Vector2 treeScroll;
        private float treeHeight = 330f;   // v0.12.0.0: 前の Repaint で測った余り・はみ出しの分だけ伸び縮みさせる
        private Vector2 bodyScroll;
        private bool bodyBar, lastTreeShown;   // v0.13.1.0: 全体のスクロールバーを出すか（自分で決める。下の Repaint の注記）
        private bool resizing;
        private Rect area;   // v0.22.1.0: モニターに見えている範囲（GUI の座標。scale で割った値）。パネルはこの中に収める
        private Vector2 resizeStartMouse, resizeStartSize;
        private float deleteArmedUntil;   // 取り消せない削除（ルート・カメラ入り）だけ2回押し。v0.19.1.0 から取り消せる削除は1回押し

        // v0.19.1.0: パネルが描かれていて、文字の欄にフォーカスがある（入力中の）最後のフレーム。
        // 入力中の Delete キーでワークスペースの削除が走らないように、StudioUndo の前置きが見る
        private static int textFocusFrame = -10;
        internal static bool TextFocused { get { return Time.frameCount - textFocusFrame <= 1; } }

        // v0.10.0.0: ツリーの節（マップ／スタジオアイテム）の開閉。ノードの開閉は expanded（本体・部品・マップの Transform は別物なので混ざらない）
        private bool mapOpen = true, studioOpen = true;
        private readonly HashSet<Transform> expanded = new HashSet<Transform>();
        private bool scrollToPrimary;
        private string search = "";
        private bool editedOnly;

        private class Sel
        {
            public EditTarget target;
            public Transform t;
        }

        /// <summary>選択。最後の要素が主の選択（数値欄に出すもの）</summary>
        private readonly List<Sel> selection = new List<Sel>();
        private Sel Primary { get { return selection.Count > 0 ? selection[selection.Count - 1] : null; } }

        // v0.10.0.0: スタジオの選択（アイテム・フォルダだけ）と両方向に合わせる。
        // スタジオで選び直されたときだけ取り込む（クリックで選んだマップのノードを上書きしないため）。
        // こちらで選んだ本体はスタジオへ流し、流した結果を「最後に見たスタジオの選択」にして取り込み直さない
        private List<ObjectCtrlInfo> lastStudioSet = new List<ObjectCtrlInfo>();
        private bool pushToStudio;

        /// <summary>画面のクリックでアイテムの中の部品を選ぶ（オフならアイテム本体。2026-11-02 作者: 既定は本体）</summary>
        private bool pickParts;

        // 画面のクリックで選ぶ（Ctrl + クリック）。同じ場所を続けて押すと奥へ剥がしていく
        private bool mouseDownArmed;
        private Vector2 mouseDownPos;
        private readonly List<Picker.Candidate> peel = new List<Picker.Candidate>();   // この場所で手前から選んだもの
        private int peelIndex;
        private bool noDeeper;
        private Vector2 lastPickPos = new Vector2(-999, -999);
        private string pickMessage = "";
        private string cloneMessage = "";   // 複製できなかった理由（v0.7.0.0）

        // v0.11.0.0: 整理（名前・親子・フォルダ）。名前の欄は選び直したら入れ直す
        private string renameText = "";
        private ObjectCtrlInfo renameFor;
        private string organizeMessage = "";

        // v0.11.0.0: ツリーの本体の行をドラッグして、別の本体の上で離すとその下へ入れる（節の行の上なら最上段へ）。
        // 行の位置は Repaint で集め、次のフレームのマウスの判定に使う（スクロールビューの中の座標）
        // v0.14.0.0: マップの物の行（map）と仮のフォルダの行（folder、1 から）も同じ仕組みでドラッグする
        private struct RowHit { public Rect rect; public ObjectCtrlInfo body; public Transform map; public int folder; }
        private readonly List<RowHit> rowHits = new List<RowHit>();
        private readonly List<RowHit> rowHitsBuilding = new List<RowHit>();

        // v0.19.0.0: ツリー（検索の一覧も）に出ている行の並び（前の Repaint で描いた順）。Ctrl+Shift+クリックの範囲に使う
        private readonly List<KeyValuePair<EditTarget, Transform>> rowOrder = new List<KeyValuePair<EditTarget, Transform>>();
        private readonly List<KeyValuePair<EditTarget, Transform>> rowOrderBuilding = new List<KeyValuePair<EditTarget, Transform>>();
        // 範囲の始点と、始点を決めた直後の選択。選択がそこから変わっていたら（ほかの選ぶ操作が挟まったら）始点は忘れる
        private Sel rangeStart;
        private List<Sel> rangeSnapshot;
        private string rangeNote = "";
        private Rect studioCategoryRect, mapCategoryRect;
        private RowHit? dragFrom;
        private Vector2 dragStart;
        private bool dragging;
        private string dropHint = "";

        // v0.14.0.0: マップの物の仮のフォルダ（MapLayout）。開いているフォルダと、行をクリックして選んだフォルダ
        private readonly HashSet<int> expandedFolders = new HashSet<int>();
        private int vSel;   // 0 なら無し
        private string vRenameText = "";
        private int vRenameFor;

        /// <summary>座標操作の UI（v0.5.0.0）</summary>
        private readonly TransformPad pad = new TransformPad();

        private GUIStyle toggleStyle;
        private GUIStyle rowStyle, rowSelStyle, rowPrimaryStyle, rowEditStyle, rowOffStyle, headStyle, warnStyle, alertStyle, fieldStyle, axisStyle;
        private GUIStyle gripStyle, dangerButtonStyle, folderStyle;
        private GUIStyle helpOnStyle, helpOffStyle;   // v0.22.0.0: 「説明文表示」（ラジオボタン風の文字のボタン）

        /// <summary>
        /// v0.22.0.0: 説明文（操作の説明）を出すか（2027-01-01 作者）。パネルの上の「説明文表示」で切り替える。
        /// 隠すのは灰色の操作の説明だけ。選んだ物への注意（橙色）・操作の結果の知らせ・範囲の始点・削除の確かめは隠さない。
        /// 値は1回の描画の間は変えない（IMGUI は Layout と同じ並びで描かないと崩れる）。押したら次の Layout で切り替える
        /// </summary>
        internal static bool HelpShown = true;
        private bool helpToggled;
        private bool stylesReady;

        // ==================== 毎フレーム ====================

        public void Update()
        {
            pad.Update();
            // 取り消した複製も外す。v0.18.0.0: 削除して隠しているもの（取り消し待ち）も
            selection.RemoveAll(s => s.t == null || !s.target.Alive || EditState.IsRemoved(s.t) || StudioUndo.IsHidden(s.t));
            if (!Visible) { Picker.SetHighlights(null); LightGuide.Set(null); return; }

            // v0.14.1.0: studioフォルダを選んでいるあいだは、その原点・軸・拡縮で座標操作する（ドラッグ中は変えない）
            if (!pad.Dragging)
            {
                MapTarget gmap = EditState.CurrentMap();
                MapLayout.Folder g = vSel > 0 && gmap != null && MapLayout.Usable(gmap) ? MapLayout.Get(vSel) : null;
                if (g != null) MapLayout.EnsureOrigin(gmap, g.id);
                pad.group = g;
            }

            if (Plugin.InStudio)
            {
                if (pushToStudio) { pushToStudio = false; PushSelectionToStudio(); }
                else if (!pad.Dragging) PullSelectionFromStudio();
            }
            else if (Ctrl && Input.GetKeyDown(KeyCode.Z) && GUIUtility.keyboardControl == 0)
            {
                // v0.8.0.0: 本編の取り消し・やり直し（スタジオではスタジオの ShortcutKeyCtrl が受け持つ）
                if (Shift) EditState.GameRedo(); else EditState.GameUndo();
            }

            UpdatePicking();
            // v0.13.4.0: ドラッグ中は選んでいるライトの範囲の線を SME が描く（バニラの線が消えるので）
            List<OCILight> selLights = Plugin.InStudio ? selection.Select(s => StudioBody.Of(s.t) as OCILight).Where(o => o != null).ToList() : null;
            LightGuide.Set(pad.Dragging ? selLights : null);
            Picker.SetHighlights(selection.Select(s => new Picker.Highlighted { t = s.t, target = s.target, primary = s == Primary }).ToList());
        }

        // ==================== スタジオの選択との同期（v0.10.0.0） ====================

        private static bool SameSet(List<ObjectCtrlInfo> a, List<ObjectCtrlInfo> b)
        {
            return a.Count == b.Count && a.All(b.Contains);
        }

        /// <summary>スタジオで選び直されたら、そのアイテム・フォルダの本体を選ぶ。スタジオで何も選んでいなければ触らない</summary>
        private void PullSelectionFromStudio()
        {
            List<ObjectCtrlInfo> sel = StudioAPI.GetSelectedObjects().Where(StudioBody.IsBodyKind)
                                                .Where(o => o.guideObject != null && o.guideObject.transformTarget != null).ToList();
            if (SameSet(sel, lastStudioSet)) return;
            lastStudioSet = sel;
            if (sel.Count == 0) return;
            vSel = 0;
            selection.Clear();
            foreach (ObjectCtrlInfo o in sel) selection.Add(new Sel { target = StudioTarget.Instance, t = o.guideObject.transformTarget });
            Reveal(StudioTarget.Instance, selection[selection.Count - 1].t);
        }

        /// <summary>
        /// こちらで選んだ本体をスタジオでも選ぶ。主の選択をスタジオの1件目にする（バニラの数値欄が指すもの）。
        /// 本体を選んでいなければ（マップの物・部品だけ）スタジオの選択は変えない
        /// </summary>
        private void PushSelectionToStudio()
        {
            List<ObjectCtrlInfo> bodies = selection.Where(s => s.target is StudioTarget).Reverse()
                                                   .Select(s => StudioBody.Of(s.t)).Where(o => o != null && o.treeNodeObject != null)
                                                   .Distinct().ToList();
            if (bodies.Count == 0 || SameSet(bodies, lastStudioSet)) return;
            StudioOrganize.SelectInStudio(bodies);
            lastStudioSet = bodies;
        }

        private bool IsSelected(EditTarget tg, Transform t)
        {
            return selection.Any(s => s.t == t && s.target == tg);
        }

        private void SelectOnly(EditTarget tg, Transform t)
        {
            vSel = 0;
            selection.Clear();
            if (t != null) selection.Add(new Sel { target = tg, t = t });
            Reveal(tg, t);
            pushToStudio = true;
        }

        private void AddToSelection(EditTarget tg, Transform t)
        {
            vSel = 0;
            selection.RemoveAll(s => s.t == t && s.target == tg);
            selection.Add(new Sel { target = tg, t = t });   // 主の選択になる
            Reveal(tg, t);
            pushToStudio = true;
        }

        private void ToggleSelection(EditTarget tg, Transform t)
        {
            if (IsSelected(tg, t)) selection.RemoveAll(s => s.t == t && s.target == tg);
            else selection.Add(new Sel { target = tg, t = t });
            pushToStudio = true;
        }

        /// <summary>ノードをツリーに出し、そこまで開いてスクロールさせる。検索中なら解除する</summary>
        private void Reveal(EditTarget tg, Transform t)
        {
            if (tg == null || t == null) return;
            search = "";
            editedOnly = false;
            if (tg is MapTarget)
            {
                mapOpen = true;
                IList<Transform> tops = tg.TopNodes;
                for (Transform p = t.parent; p != null; p = p.parent)
                {
                    expanded.Add(p);
                    if (tops.Contains(p)) break;
                }
                // v0.14.0.0: 自分か先祖が仮のフォルダに入っていれば、そのフォルダまで開く
                for (Transform p = t; p != null; p = p.parent)
                {
                    int f = MapLayout.FolderOf((MapTarget)tg, p);
                    if (f > 0) { foreach (int id in MapLayout.Chain(f)) expandedFolders.Add(id); break; }
                    if (tops.Contains(p)) break;
                }
            }
            else
            {
                studioOpen = true;
                ObjectCtrlInfo body = StudioBody.Of(t);
                ItemTarget it = tg as ItemTarget;
                if (it != null)
                {
                    // 部品: アイテムの本体まで開く
                    for (Transform p = t.parent; p != null; p = p.parent)
                    {
                        expanded.Add(p);
                        if (p == it.Root) break;
                    }
                    body = it.oci;
                }
                for (ObjectCtrlInfo p = StudioBody.Parent(body); p != null; p = StudioBody.Parent(p))
                    expanded.Add(p.guideObject.transformTarget);
            }
            scrollToPrimary = true;
        }

        // ==================== ツリーのノード（v0.10.0.0） ====================

        /// <summary>
        /// ノードの子。本体ならワークスペースの子の本体と、アイテムなら中の部品（ItemTarget の最上段）。
        /// マップの物・部品なら Transform の子（ほかのスタジオオブジェクトを除く）
        /// </summary>
        private static IEnumerable<KeyValuePair<EditTarget, Transform>> ChildNodes(EditTarget tg, Transform t)
        {
            if (tg is StudioTarget)
            {
                ObjectCtrlInfo o = StudioBody.Of(t);
                if (o == null) yield break;
                foreach (ObjectCtrlInfo c in StudioBody.Children(o))
                    yield return new KeyValuePair<EditTarget, Transform>(StudioTarget.Instance, c.guideObject.transformTarget);
                OCIItem item = o as OCIItem;
                if (item != null && item.objectItem != null)
                {
                    ItemTarget it = EditState.TargetOf(item);
                    foreach (Transform p in it.TopNodes) yield return new KeyValuePair<EditTarget, Transform>(it, p);
                }
                yield break;
            }
            foreach (Transform c in EditState.ChildrenOf(t)) yield return new KeyValuePair<EditTarget, Transform>(tg, c);
        }

        /// <summary>ツリーに出す全ノード（開閉に関係なく）。検索と「変更済みだけ」の一覧に使う</summary>
        private static IEnumerable<KeyValuePair<EditTarget, Transform>> AllNodes()
        {
            var stack = new Stack<KeyValuePair<EditTarget, Transform>>();
            var tops = new List<KeyValuePair<EditTarget, Transform>>();
            MapTarget map = EditState.CurrentMap();
            if (map != null) tops.AddRange(map.TopNodes.Select(t => new KeyValuePair<EditTarget, Transform>(map, t)));
            if (StudioTarget.Instance.Alive)
                tops.AddRange(StudioTarget.Instance.TopNodes.Select(t => new KeyValuePair<EditTarget, Transform>(StudioTarget.Instance, t)));
            for (int i = tops.Count - 1; i >= 0; i--) stack.Push(tops[i]);
            while (stack.Count > 0)
            {
                KeyValuePair<EditTarget, Transform> n = stack.Pop();
                if (n.Value == null) continue;
                yield return n;
                foreach (KeyValuePair<EditTarget, Transform> c in ChildNodes(n.Key, n.Value).Reverse()) stack.Push(c);
            }
        }

        /// <summary>ツリーの行の名前。本体はワークスペースの名前</summary>
        private static string NodeLabel(EditTarget tg, Transform t)
        {
            ObjectCtrlInfo o = tg is StudioTarget ? StudioBody.Of(t) : null;
            if (o == null) return t.name;
            return StudioBody.Name(o) + (o is OCIFolder ? "  " + L("[フォルダ]") : o is OCILight ? "  " + L("[ライト]") : o is OCIChar ? "  " + L("[キャラ]") : "");
        }

        /// <summary>一覧・見出しに出すパス。部品はアイテムの名前から</summary>
        private static string FullPath(EditTarget tg, Transform t)
        {
            ItemTarget it = tg as ItemTarget;
            return it != null ? $"{StudioBody.Name(it.oci)} / {tg.PathText(t)}" : tg.PathText(t);
        }

        /// <summary>選んだものの種類の表示</summary>
        private static string KindLabel(EditTarget tg, Transform t)
        {
            if (tg is MapTarget) return L("マップ");
            if (tg is ItemTarget) return L("アイテムの部品");
            ObjectCtrlInfo o = StudioBody.Of(t);
            return o is OCIFolder ? L("フォルダ") : o is OCILight ? L("ライト") : o is OCIChar ? L("キャラ") : L("アイテム");
        }

        /// <summary>v0.16.0.0: そのキャラ自身の Renderer（体・髪・服・アクセサリ。ほかのスタジオオブジェクトのものは除く）</summary>
        private static List<Renderer> CharRenderers(OCIChar ch)
        {
            Transform root = ch.guideObject.transformTarget;
            return root.GetComponentsInChildren<Renderer>(false).Where(r => StudioBody.Owner(r.transform) == ch).ToList();
        }

        /// <summary>そのアイテム自身の Renderer（ぶら下げた別のアイテムのものは除く）</summary>
        private static List<Renderer> ItemRenderers(OCIItem item)
        {
            Transform root = item.guideObject.transformTarget;
            return root.GetComponentsInChildren<Renderer>(false).Where(r => StudioBody.OwnerItem(r.transform) == item).ToList();
        }

        // ==================== 画面のクリックで選ぶ ====================

        private static bool Ctrl { get { return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl); } }
        private static bool Shift { get { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); } }
        private static bool Alt { get { return Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt); } }

        private void UpdatePicking()
        {
            Vector2 mouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                // Ctrl が要る。パネルの上とスタジオの UI の上は除く
                mouseDownArmed = Ctrl && !OverPanel(mouse)
                              && !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
                mouseDownPos = mouse;
            }
            if (Input.GetMouseButtonUp(0) && mouseDownArmed)
            {
                mouseDownArmed = false;
                if ((mouse - mouseDownPos).magnitude > ClickSlop || !Ctrl) return;   // ドラッグ、または途中で Ctrl を離した
                // v0.19.0.0: 足す・外すは Ctrl+Alt（ツリーと同じ）。Shift+Ctrl は範囲の指定でツリーだけのものなので、画面では何もしない
                if (Shift) return;
                if (Alt) PickToggle(mouse); else PickReplace(mouse);
            }
        }

        private bool OverPanel(Vector2 mouse)
        {
            // Input の座標は左下原点、GUI は左上原点
            var r = new Rect(rect.x * scale, rect.y * scale, rect.width * scale, rect.height * scale);
            return r.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
        }

        private bool SameSpot(Vector2 mouse) { return (mouse - lastPickPos).magnitude <= ClickSlop; }

        /// <summary>Ctrl + クリック。一番手前を選ぶ。同じ場所でもう一度なら1枚奥へ</summary>
        private void PickReplace(Vector2 mouse)
        {
            if (SameSpot(mouse) && peel.Count > 0) { Deeper(); return; }

            lastPickPos = mouse;
            peel.Clear();
            noDeeper = false;
            peelIndex = 0;
            if (Plugin.CfgPickDiagnosis.Value) Picker.LogDiagnosis(mouse);
            Picker.Candidate c = Front(mouse, null);
            if (c == null) { pickMessage = L("そこには何も無い"); selection.Clear(); return; }
            peel.Add(c);
            pickMessage = "";
            SelectOnly(c.target, c.t);
        }

        /// <summary>
        /// v0.19.0.0: Ctrl + Alt + クリック。一番手前を選択に足す、選んでいれば外す（トグル。2026-11-29 作者）。
        /// v0.3.0.0〜v0.18 の Shift + Ctrl + クリックは「まだ選んでいない一番手前を足す」（続けると奥を順に足す）だった。
        /// トグルにしたので、選んだ物の奥に隠れた物はツリーから足す
        /// </summary>
        private void PickToggle(Vector2 mouse)
        {
            lastPickPos = mouse;
            peel.Clear();
            noDeeper = false;
            peelIndex = 0;
            Picker.Candidate c = Front(mouse, null);
            if (c == null) { pickMessage = L("そこには何も無い"); return; }
            pickMessage = "";
            if (IsSelected(c.target, c.t)) { vSel = 0; ToggleSelection(c.target, c.t); }
            else AddToSelection(c.target, c.t);
        }

        /// <summary>1枚奥へ（その場所で選んだものを除いて描き直す）。奥がもう無ければ一番手前へ戻る</summary>
        private void Deeper()
        {
            if (peel.Count == 0) return;
            if (peelIndex + 1 < peel.Count)
            {
                peelIndex++;
            }
            else if (!noDeeper)
            {
                var exclude = new HashSet<Renderer>(peel.SelectMany(c => c.group ?? new List<Renderer> { c.renderer }).Where(r => r != null));
                Picker.Candidate next = Front(lastPickPos, exclude);
                if (next != null) { peel.Add(next); peelIndex++; }
                else { noDeeper = true; peelIndex = 0; }
            }
            else
            {
                peelIndex = 0;
            }
            Picker.Candidate cur = peel[peelIndex];
            if (cur.t != null && cur.target.Alive) SelectOnly(cur.target, cur.t);
        }

        private void Shallower()
        {
            if (peelIndex <= 0) return;
            peelIndex--;
            Picker.Candidate cur = peel[peelIndex];
            if (cur.t != null && cur.target.Alive) SelectOnly(cur.target, cur.t);
        }

        /// <summary>一番手前。GPU が使えなければ箱の方式の先頭</summary>
        private Picker.Candidate Front(Vector2 mouse, ICollection<Renderer> exclude)
        {
            if (Picker.GpuAvailable) return Choose(Picker.PickFront(mouse, exclude));
            return Choose(Picker.PickByBounds(mouse).FirstOrDefault(c => exclude == null || !exclude.Contains(c.renderer)));
        }

        /// <summary>
        /// v0.10.0.0: スタジオのアイテムに当たったら、選ぶのはアイテムの本体（既定）か、当たった部品か。
        /// 本体を選ぶときは「奥へ」でそのアイテムの Renderer を全部除く（同じアイテムの別の部品で止まらないように）
        /// </summary>
        private Picker.Candidate Choose(Picker.Candidate c)
        {
            if (c == null || !(c.target is StudioTarget)) return c;
            // v0.16.0.0: キャラに当たったらキャラの本体を選ぶ。「奥へ」ではそのキャラの Renderer を全部除く
            OCIChar ch = StudioBody.Owner(c.t) as OCIChar;
            if (ch != null)
            {
                c.t = ch.guideObject.transformTarget;
                c.group = CharRenderers(ch);
                return c;
            }
            OCIItem item = StudioBody.OwnerItem(c.t);
            if (item == null) return null;
            if (pickParts)
            {
                ItemTarget it = EditState.TargetOf(item);
                if (it.Contains(c.t)) { c.target = it; return c; }   // 本体に直接付いた Renderer は部品が無いので本体を選ぶ
            }
            c.target = StudioTarget.Instance;
            c.t = item.guideObject.transformTarget;
            c.group = ItemRenderers(item);
            return c;
        }

        // ==================== 描画 ====================

        public void OnGUI()
        {
            if (!Visible) { shownLast = false; return; }
            // v0.22.2.0: フェイルセーフ（2027-01-02 作者「一旦閉じてから再表示させた時に、画面外までUIパネル領域がはみ出さないように」）。
            // 開き直したら、見えている範囲をその場で取り直し（窓も探し直す）、保存した大きさと位置から置き直す。
            // 下端が隠れて角をつまめなくなっても、上の × かホットキーで閉じて開けば戻る
            if (!shownLast)
            {
                shownLast = true;
                ScreenArea.Refresh();
                positioned = false;
            }
            EnsureStyles();
            if (GUIUtility.keyboardControl != 0) textFocusFrame = Time.frameCount;

            // 座標操作のドラッグ（窓の外でも続く）と、選んだ物の上の軸の表示。GUI.matrix を掛ける前に
            pad.HandleDragEvents();
            if (Primary != null) pad.DrawOverlay(new TransformPad.Item { target = Primary.target, t = Primary.t });

            Matrix4x4 m = GUI.matrix;
            scale = Mathf.Clamp(Plugin.CfgScale.Value, 0.5f, 3f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            Rect vis = ScreenArea.Visible();
            area = new Rect(vis.x / scale, vis.y / scale, vis.width / scale, vis.height / scale);
            try
            {
                // 初期位置。保存値が負なら右下。v0.12.0.0 から大きさは設定で決まるので、最初に置ける
                if (!positioned)
                {
                    rect.size = Plugin.CfgWindowSize.Value;
                    ClampSize();
                    Vector2 saved = Plugin.CfgWindowPosition.Value;
                    if (saved.x < 0 || saved.y < 0)
                    {
                        rect.x = Mathf.Max(area.xMax - 24f / scale - rect.width, area.xMin);
                        rect.y = Mathf.Max(area.yMax - 24f / scale - rect.height, area.yMin);
                    }
                    else rect.position = saved;
                    positioned = true;
                }
                if (resizing && Event.current.rawType == EventType.MouseUp) EndResize();

                GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0,
                                new Color(0.08f, 0.08f, 0.1f, 0.96f), 0, 6);
                // v0.6.12.0: **文言は折り返す**（作者 のルール、2026-10-26）。文字を出すスタイルは全部 wordWrap（EnsureStyles）。
                // v0.12.0.0: GUILayout.Window（中身に合わせて広がる）をやめ、大きさを決めた GUI.Window にした。
                // 幅・高さは右下の角のドラッグで変える（DrawGrip）
                Rect r = GUI.Window(WindowId, rect, DrawWindow, $"{Plugin.PluginName} v{Plugin.Version}");
                rect.position = r.position;
                if (resizing) UpdateResize();
                ClampSize();
                rect.x = Mathf.Clamp(rect.x, area.xMin, Mathf.Max(area.xMin, area.xMax - rect.width));
                rect.y = Mathf.Clamp(rect.y, area.yMin, Mathf.Max(area.yMin, area.yMax - rect.height));
                if (Event.current.type == EventType.Repaint && GUIUtility.hotControl == 0 && !resizing
                    && rect.position != Plugin.CfgWindowPosition.Value)
                    Plugin.CfgWindowPosition.Value = rect.position;

                // パネルの上ではスタジオのカメラなどに入力を渡さない
                IMGUIUtils.EatInputInRect(new Rect(rect.x * scale, rect.y * scale, rect.width * scale, rect.height * scale));
            }
            finally
            {
                GUI.matrix = m;
            }
        }

        /// <summary>
        /// 幅は最小 MinWidth、高さは MaxHeight と、モニターに見えている範囲まで。
        /// v0.22.1.0: 範囲を Screen（ゲームの描画の大きさ）から、実際に見えている範囲（ScreenArea）に変えた（2027-01-01 作者。
        /// ウィンドウ表示で下端がタイトルバーの分だけ画面の外へ出て、角をつまめなくなった）。
        /// 角のドラッグ中は、上と左の端を動かさず、下と右の端が見えている範囲で止まる（前は窓ごと上へ押し上げていた）。
        /// ドラッグしていないときは保存した大きさから毎回収め直す（見えている範囲が狭まっても、広がれば元の大きさに戻る）
        /// </summary>
        private void ClampSize()
        {
            if (!resizing) rect.size = Plugin.CfgWindowSize.Value;
            float maxW = area.width, maxH = Mathf.Min(MaxHeight, area.height);
            if (resizing)
            {
                maxW = Mathf.Min(maxW, area.xMax - rect.x);
                maxH = Mathf.Min(maxH, area.yMax - rect.y);
            }
            rect.width = Mathf.Clamp(rect.width, MinWidth, Mathf.Max(MinWidth, maxW));
            rect.height = Mathf.Clamp(rect.height, Mathf.Min(MinHeight, maxH), Mathf.Max(Mathf.Min(MinHeight, maxH), maxH));
        }

        /// <summary>
        /// 右下の角のつまみ。押したら、離すまでマウスの移動量（画面の px）を大きさに足す。
        /// 窓の外に出ても続くよう、移動量は Input.mousePosition で測る（OnGUI の UpdateResize）
        /// </summary>
        private void DrawGrip()
        {
            Rect grip = new Rect(rect.width - GripSize, rect.height - GripSize, GripSize, GripSize);
            GUI.Label(grip, "◢", gripStyle);
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && grip.Contains(e.mousePosition))
            {
                resizing = true;
                resizeStartMouse = Input.mousePosition;
                resizeStartSize = rect.size;
                e.Use();
            }
        }

        private void UpdateResize()
        {
            Vector2 d = ((Vector2)Input.mousePosition - resizeStartMouse) / scale;
            rect.width = resizeStartSize.x + d.x;
            rect.height = resizeStartSize.y - d.y;   // Input は左下原点
        }

        private void EndResize()
        {
            resizing = false;
            Plugin.CfgWindowSize.Value = rect.size;
        }

        private void DrawWindow(int id)
        {
            // v0.11.0.0 で、複製を解除した同じフレームの別のイベントで、消えた物を描こうとして落ちた（GetActive の NullReference）。
            // Update を待たずにここでも外す
            selection.RemoveAll(s => s.t == null || !s.target.Alive || EditState.IsRemoved(s.t) || StudioUndo.IsHidden(s.t));

            if (Event.current.type == EventType.Layout && helpToggled)
            {
                helpToggled = false;
                Plugin.CfgShowHelp.Value = !Plugin.CfgShowHelp.Value;
            }
            HelpShown = Plugin.CfgShowHelp.Value;
            bool blank = MapTarget.OnBlankStage();

            // 対象
            GUILayout.BeginHorizontal();
            GUILayout.Label(Plugin.InStudio ? L("マップとスタジオアイテム") : L("H シーンのマップ"), headStyle);
            GUILayout.FlexibleSpace();
            // v0.22.0.0: 閉じるボタンの左に「説明文表示」（2027-01-01 作者。● が出している、○ が隠している）
            if (!blank && GUILayout.Button((HelpShown ? "● " : "○ ") + L("説明文表示"), HelpShown ? helpOnStyle : helpOffStyle, GUILayout.ExpandWidth(false)))
                helpToggled = true;
            if (GUILayout.Button("×", GUILayout.Width(24))) Visible = false;
            GUILayout.EndHorizontal();

            // v0.9.1.0: Blank Stage では使わせない。知らせだけ出して、ほかは何も描かない
            if (blank)
            {
                GUILayout.Label(L("Blank Stage 上では Studio Map Editor は使えません。") + "\n" +
                                L("カスタムマップシーンの編集はスタジオで行ってください。"), alertStyle);
                DrawGrip();
                GUI.DragWindow();
                return;
            }

            // v0.12.0.0: 中身はスクロールの中。ツリーの高さを、前の Repaint で測った余り・はみ出しの分だけ変える
            // v0.13.1.0: ツリーを出しているときは、スクロールバーを出すかを自分で決める（出さないときは幅を取らない GUIStyle.none）
            bool manualBar = lastTreeShown;
            bodyScroll = GUILayout.BeginScrollView(bodyScroll, false, manualBar && bodyBar, GUIStyle.none,
                                                   !manualBar || bodyBar ? GUI.skin.verticalScrollbar : GUIStyle.none, GUILayout.ExpandHeight(true));
            GUILayout.BeginVertical();
            bool treeShown = DrawBody();
            GUILayout.EndVertical();
            float contentH = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();
            if (Event.current.type == EventType.Repaint && treeShown)
            {
                // v0.12.1.0: 中身をスクロールの高さぴったりに合わせていたので、端数でスクロールバーが出たり消えたりし、
                // 出ると幅が縮んで折り返しが増え（高くなる）→ ツリーを縮める → 消える → … を毎フレーム繰り返した（2026-11-04 作者）。
                // 少し余らせて合わせ、余りが FitBand に収まっている間は動かさない。スクロールバーはツリーが最小でも入らないときだけ出る
                // v0.13.1.0: それでも再発した（2026-11-06 作者。v0.13 で足した折り返す説明の行で、幅が縮んだときの増え方が大きい）。
                // スクロールバーの出し入れを Unity の自動に任せず、**ツリーが最小まで縮んでも入らないときだけ出す。**
                // ツリーが最小より大きければ出さない（幅が変わらないので、折り返しも変わらない）。出したあとは、
                // ツリーが最小より伸びられるだけの余りができたら消す（狭い幅で入るなら、広い幅でも必ず入る）
                float view = GUILayoutUtility.GetLastRect().height;
                float d = view - contentH - FitSlack;
                if (d < 0f || d > FitBand) treeHeight = Mathf.Max(MinTreeHeight, treeHeight + d);
                bool atMin = treeHeight <= MinTreeHeight + 0.01f;
                if (!bodyBar && atMin && contentH > view + 0.5f) bodyBar = true;
                else if (bodyBar && !atMin) bodyBar = false;
            }
            if (Event.current.type == EventType.Repaint)
            {
                if (!treeShown) bodyBar = false;
                lastTreeShown = treeShown;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(F("シーン全体の編集: {0} 件", EditState.CountAll()), rowOffStyle);
            GUILayout.Space(GripSize);
            GUILayout.EndHorizontal();
            DrawGrip();
            GUI.DragWindow();
        }

        /// <summary>スクロールの中身。ツリーを出したら true</summary>
        private bool DrawBody()
        {
            bool treeShown = false;

            MapTarget map = EditState.CurrentMap();
            if (!Plugin.InStudio)
            {
                // v0.8.0.0: 本編。対象は H シーンの元のマップだけ。CMD が出したものはツリーに出さない
                if (map == null) GUILayout.Label(L("本編では H シーンの中で、そのマップの中の物を編集できる"), rowOffStyle);
                GUILayout.BeginHorizontal();
                GUI.enabled = EditState.CanGameUndo;
                if (GUILayout.Button(L("取り消し"), GUILayout.ExpandWidth(false))) EditState.GameUndo();
                GUI.enabled = EditState.CanGameRedo;
                if (GUILayout.Button(L("やり直し"), GUILayout.ExpandWidth(false))) EditState.GameRedo();
                GUI.enabled = true;
                if (HelpShown) GUILayout.Label("Ctrl+Z / Ctrl+Shift+Z", rowOffStyle);
                GUILayout.EndHorizontal();
            }

            // v0.4.0.0: マップの焼き込み照明（マップ全体の設定。シーンに保存される）
            if (map != null)
            {
                // v0.6.7.0: 説明を折り返さない長い文にしていたので、パネルがその長さ（約 700px）まで広がっていた
                bool nl = GUILayout.Toggle(map.info.noLightmap, " " + L("マップの焼き込み照明を外す"), toggleStyle);
                if (nl != map.info.noLightmap) StudioUndo.SetNoLightmap(map, nl);   // Unbatcher.Update が実際に外す・戻す。v0.18.0.0: 取り消せる
                if (nl && HelpShown) GUILayout.Label(L("動かした家具の影が元の位置に残るときに。照明はスタジオのライトで付ける"), rowOffStyle);
                string st = Unbatcher.StatusText;
                if (st.Length > 0) GUILayout.Label(st, rowOffStyle);
                DrawMapLights(map);   // v0.20.0.0
            }

            // 画面のクリックで選ぶ
            if (HelpShown) GUILayout.Label(L("画面で Ctrl+クリック：選ぶ（同じ場所でもう一度で奥へ）／ Ctrl+Alt+クリック：足す・外す"), rowOffStyle);
            if (Plugin.InStudio)
            {
                // v0.11.0.0: 「オンにすると選べる」と読めたので、選ぶものの2択にした（2026-11-03 作者）
                GUILayout.BeginHorizontal();
                GUILayout.Label(L("クリックでアイテムの"), GUILayout.ExpandWidth(false));
                pickParts = GUILayout.Toolbar(pickParts ? 1 : 0, new[] { L("本体を選ぶ"), L("中の部品を選ぶ") }, GUILayout.ExpandWidth(false)) == 1;
                GUILayout.EndHorizontal();
            }
            if (peel.Count > 0 || pickMessage.Length > 0)
            {
                GUILayout.BeginHorizontal();
                if (peel.Count > 0)
                {
                    GUI.enabled = peelIndex > 0;
                    if (GUILayout.Button(L("◀ 手前"), GUILayout.ExpandWidth(false))) Shallower();
                    GUI.enabled = true;
                    GUILayout.Label(F("手前から {0} 枚目", peelIndex + 1) + (noDeeper && peelIndex + 1 == peel.Count ? L("（これより奥は無い）") : ""),
                                    GUILayout.ExpandWidth(false));
                    if (GUILayout.Button(L("奥 ▶"), GUILayout.ExpandWidth(false))) Deeper();
                }
                if (pickMessage.Length > 0) GUILayout.Label(pickMessage, rowOffStyle);
                GUILayout.EndHorizontal();
            }

            bool studio = StudioTarget.Instance.Alive;
            if (map != null || studio)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(L("検索"), GUILayout.ExpandWidth(false));
                search = GUILayout.TextField(search ?? "", GUILayout.ExpandWidth(true));
                editedOnly = GUILayout.Toggle(editedOnly, L("変更済みだけ"), GUILayout.ExpandWidth(false));
                GUILayout.EndHorizontal();

                treeShown = true;
                // v0.19.0.0: ツリーの選び方の説明（範囲の始点を決めたあとは始点を出す）。行を押したイベントで文が変わっても
                // 並びが崩れないよう、ツリーを描く前に決めておく（IMGUI は Layout と同じ並びでないと崩れる）
                string treeHint = RangeHint();
                bool showTreeHint = HelpShown || RangePending();   // v0.22.0.0: 範囲の始点は説明を隠しても出す
                treeScroll = GUILayout.BeginScrollView(treeScroll, GUILayout.Height(treeHeight));
                HandleTreeDrag();
                if (Event.current.type == EventType.Repaint) { rowHitsBuilding.Clear(); rowOrderBuilding.Clear(); }
                if (!string.IsNullOrEmpty(search) || editedOnly) DrawFlatList();
                else
                {
                    // v0.10.0.0: マップの物とスタジオアイテムを、それぞれ節（フォルダの形）に分けて出す
                    if (map != null)
                    {
                        CategoryRow(ref mapOpen, F("マップ: {0}（編集 {1} 件）", map.info.name, EditState.CountEdits(map)));
                        if (Event.current.type == EventType.Repaint) mapCategoryRect = GUILayoutUtility.GetLastRect();
                        if (mapOpen)
                        {
                            // v0.14.0.0: 仮のフォルダを先に、そのあと仮のフォルダに入っていない物を本来の並びで
                            if (MapLayout.Usable(map)) foreach (MapLayout.Folder f in MapLayout.ChildFolders(-1).ToList()) DrawVFolder(map, f, 1);
                            foreach (Transform t in map.TopNodes) if (!MapLayout.IsAssigned(map, t)) DrawNode(map, t, 1);
                        }
                    }
                    if (studio)
                    {
                        IList<Transform> roots = StudioTarget.Instance.TopNodes;
                        CategoryRow(ref studioOpen, F("スタジオアイテム（最上段 {0} 個）", roots.Count));
                        if (Event.current.type == EventType.Repaint) studioCategoryRect = GUILayoutUtility.GetLastRect();
                        if (studioOpen)
                        {
                            foreach (Transform t in roots) DrawNode(StudioTarget.Instance, t, 1);
                            if (roots.Count == 0) GUILayout.Label("    " + L("アイテムもフォルダも無い"), rowOffStyle);
                        }
                    }
                }
                if (Event.current.type == EventType.Repaint)
                {
                    rowHits.Clear(); rowHits.AddRange(rowHitsBuilding);
                    rowOrder.Clear(); rowOrder.AddRange(rowOrderBuilding);
                }
                GUILayout.EndScrollView();
                if (showTreeHint) GUILayout.Label(treeHint, rowOffStyle);
                bool mapMode = map != null && (vSel > 0 || selection.Any(x => x.target is MapTarget));
                if (dragging) GUILayout.Label(dropHint, warnStyle);
                else if (mapMode) DrawMapFolders(map);
                else if (studio)
                {
                    // v0.12.0.0: フォルダはツリーのすぐ下で作る。何も選んでいなければ空のフォルダ（2026-11-03 作者）
                    List<ObjectCtrlInfo> bodies = SelectedBodies();
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(bodies.Count > 0 ? L("新しいフォルダにまとめる") : L("新しいフォルダ"), GUILayout.ExpandWidth(false))) NewFolder(bodies);
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    if (HelpShown) GUILayout.Label(L("行はドラッグして別の行の上で離すとその下へ入る（「スタジオアイテム」の行の上なら最上段へ）。キャラはフォルダの下か最上段にだけ入る"), rowOffStyle);
                    if (organizeMessage.Length > 0) GUILayout.Label(organizeMessage, rowOffStyle);
                    DrawOrganize();
                }
            }

            DrawHAnimeParams();
            DrawSelectionEditor();
            return treeShown;
        }

        // ==================== キャラの H モーションの補助1・補助2（v0.15.0.0） ====================

        private string hanimeMessage = "";
        private List<OCIChar> hanimeLastChars = new List<OCIChar>();

        /// <summary>
        /// スタジオでキャラを選んでいるときだけ出す。補助1・補助2 の今の値と本編の値を並べ、本編の値にそろえるボタンを置く
        /// （2026-11-16 作者。仕組みと本編の値の決め方は HAnimeParams）
        /// </summary>
        private void DrawHAnimeParams()
        {
            List<OCIChar> chars = HAnimeParams.Selected();
            if (!chars.SequenceEqual(hanimeLastChars)) { hanimeLastChars = chars; hanimeMessage = ""; }
            if (chars.Count == 0) return;
            List<HAnimeParams.Row> rows = HAnimeParams.Rows(chars);

            GUILayout.Space(4);
            GUILayout.Label(L("キャラの H モーション（補助1 = 身長、補助2 = 胸のサイズ）"), headStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("", rowOffStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(L("補助1"), rowOffStyle, GUILayout.Width(HAnimeColumn));
            GUILayout.Label(L("補助2"), rowOffStyle, GUILayout.Width(HAnimeColumn));
            GUILayout.EndHorizontal();
            foreach (HAnimeParams.Row r in rows)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(F("{0}（{1}）", r.name, r.female ? L("女") : L("男")), rowStyle, GUILayout.ExpandWidth(true));
                if (!r.hAnime)
                    GUILayout.Label(L("H モーションではない"), rowOffStyle, GUILayout.Width(HAnimeColumn * 2 + 4));
                else
                {
                    HAnimeCell(r.has1, r.cur1, r.want1, r.Differs1);
                    HAnimeCell(r.has2, r.cur2, r.want2, r.Differs2);
                }
                GUILayout.EndHorizontal();
            }

            // 押したイベントで行を増やさないよう、知らせは押す前の値で出す（IMGUI は Layout と同じ並びでないと崩れる）
            string message = hanimeMessage;
            bool any = rows.Any(r => r.Differs1 || r.Differs2);
            GUILayout.BeginHorizontal();
            GUI.enabled = any;
            if (GUILayout.Button(L("本編の値にする"), GUILayout.ExpandWidth(false)))
            {
                int n = HAnimeParams.Apply(rows);
                hanimeMessage = F("{0} 人の補助1・補助2 を本編の値にした（Ctrl+Z で戻せる）", n);
            }
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (message.Length > 0) GUILayout.Label(message, rowOffStyle);

            // 決められない値・スタジオでそろえられない値の説明。当てはまるときだけ
            if (rows.Any(r => r.hAnime && !r.female && (r.has1 && !r.want1.HasValue || r.has2 && !r.want2.HasValue)))
                GUILayout.Label(L("男キャラの値は相手の女キャラから取る。女キャラも一緒に選ぶ（? の欄）"), warnStyle);
            if (rows.Any(r => r.hAnime && r.female && r.partnerHeight && !r.want1.HasValue))
                GUILayout.Label(L("女2人の体位の補助1 は相手の女キャラの身長。相手も一緒に選ぶ（? の欄）"), warnStyle);
            if (HelpShown && rows.Any(r => r.hAnime && r.partnerHeight))
                GUILayout.Label(L("女2人の体位では、補助1 は相手の身長になる。本人の身長はスタジオでは変えられない。" +
                                "胸は最初に選んだ女キャラの値"), rowOffStyle);
            if (HelpShown && rows.Any(r => r.hAnime && !r.female))
                GUILayout.Label(L("男キャラには最初に選んだ女キャラの値が入る（本編と同じ）。組ごとに選んで押す"), rowOffStyle);
            GUILayout.Space(SectionGap);
        }

        private const float HAnimeColumn = 96f;

        /// <summary>補助1・補助2 の1マス。本編の値と違えば「今 → 本編」、同じなら値だけ</summary>
        private void HAnimeCell(bool has, float cur, float? want, bool differs)
        {
            string text = !has ? "-"
                        : !want.HasValue ? $"{cur:0.00} → ?"
                        : differs ? $"{cur:0.00} → {want.Value:0.00}"
                        : $"{cur:0.00}";
            GUILayout.Label(text, differs || has && !want.HasValue ? warnStyle : rowStyle, GUILayout.Width(HAnimeColumn));
        }

        // ==================== マップのライト（v0.20.0.0） ====================
        // 2026-12-25 作者: マップ MOD に入っているライトを無視したい場面は必ず出る（強すぎる影など）。
        // ライトは形が無くて画面のクリックで選べず、ツリーの奥にあって探しにくいので、マップの中のライトを一覧にする。
        // チェックはライトの部品（Light.enabled）だけを点け消しする。GameObject は止めないので、ランプの形とライトが
        // 同じ物に付いていても形は残る。保存は EditFlags.Light、本編では CMD が同じように当てる

        private bool mapLightsOpen;
        private readonly List<Transform> mapLights = new List<Transform>();
        private MapTarget mapLightsFor;
        private float mapLightsNextScan;

        /// <summary>
        /// マップの中のライトの物を集め直す。Layout のときだけ（IMGUI は Layout と同じ並びでないと崩れる）。
        /// マップ全体を辿るので1秒おき。複製したライトも入る
        /// </summary>
        private void ScanMapLights(MapTarget map)
        {
            if (Event.current.type != EventType.Layout) return;
            if (mapLightsFor == map && Time.realtimeSinceStartup < mapLightsNextScan) return;
            mapLightsFor = map;
            mapLightsNextScan = Time.realtimeSinceStartup + 1f;
            mapLights.Clear();
            var seen = new HashSet<Transform>();
            foreach (Transform top in map.TopNodes)
            {
                if (top == null) continue;
                foreach (Light l in top.GetComponentsInChildren<Light>(true))
                {
                    Transform t = l != null ? l.transform : null;
                    if (t == null || !seen.Add(t) || EditState.IsRemoved(t)) continue;
                    string[] names;
                    int[] dups;
                    if (!map.TryBuildPath(t, out names, out dups)) continue;   // ほかのスタジオオブジェクト・CMD が出したものの中
                    mapLights.Add(t);
                }
            }
        }

        private void DrawMapLights(MapTarget map)
        {
            ScanMapLights(map);
            List<Transform> ls = mapLights.Where(t => t != null && MapEditFormat.HasLight(t)).ToList();
            if (ls.Count == 0)
            {
                GUILayout.Label(L("マップのライト: 無い"), rowOffStyle);
                return;
            }
            int off = ls.Count(t => !EditState.GetLightOn(t));
            CategoryRow(ref mapLightsOpen, off > 0 ? F("マップのライト（{0} 個、消している {1} 個）", ls.Count, off) : F("マップのライト（{0} 個）", ls.Count));
            if (!mapLightsOpen) return;

            bool anyBaked = false;
            foreach (Transform t in ls)
            {
                Light l = t.GetComponent<Light>();
                bool baked = IsBakedOnly(l);
                anyBaked |= baked;
                GUILayout.BeginHorizontal();
                GUILayout.Space(14f);
                bool on = EditState.GetLightOn(t);
                bool v = GUILayout.Toggle(on, "", GUILayout.Width(18));
                if (v != on)
                {
                    EditState.Change ch = EditState.Begin(new[] { new KeyValuePair<EditTarget, Transform>(map, t) });
                    EditState.SetLightOn(map, t, v);
                    ch.End();
                }
                NodeEdit e = EditState.Get(map, t);
                bool edited = e != null && (e.flags & EditFlags.Light) != 0;
                bool primary = Primary != null && Primary.t == t && Primary.target == map;
                GUIStyle st = primary ? rowPrimaryStyle
                            : IsSelected(map, t) ? rowSelStyle
                            : edited ? rowEditStyle
                            : !on || !t.gameObject.activeInHierarchy ? rowOffStyle
                            : rowStyle;
                if (GUILayout.Button((edited ? "● " : "") + MapLightLabel(l, on, baked), st, GUILayout.ExpandWidth(true))) SelectOnly(map, t);
                GUILayout.EndHorizontal();
            }
            if (HelpShown) GUILayout.Label(L("チェックはライトだけを点け消しする（形は残る）。名前を押すとツリーで選ぶ（向きは回転で変えられる）"), rowOffStyle);
            if (HelpShown && anyBaked) GUILayout.Label(L("焼き込み専用のライトは、消しても見た目が変わらない（明るさは焼き込み照明に入っている）"), rowOffStyle);
        }

        private static string MapLightLabel(Light l, bool on, bool baked)
        {
            if (l == null) return "?";
            string kind = l.type == LightType.Directional ? L("平行光源")
                        : l.type == LightType.Point ? L("ポイント")
                        : l.type == LightType.Spot ? L("スポット")
                        : L("エリア");
            var parts = new List<string> { kind };
            if (l.shadows != LightShadows.None) parts.Add(L("影あり"));
            if (baked) parts.Add(L("焼き込み専用"));
            return l.name + "  " + F("（{0}）", string.Join(L("・"), parts.ToArray()))
                 + (on ? "" : "  " + L("消している"))
                 + (l.gameObject.activeInHierarchy ? "" : "  " + L("[物ごと非表示]"));
        }

        /// <summary>焼き込みにしか効かないライト（エリアライトと、Baked のライト）。消しても実行中の見た目は変わらない</summary>
        private static bool IsBakedOnly(Light l)
        {
            if (l == null) return false;
            if (l.type == LightType.Area) return true;
            try
            {
                LightBakingOutput b = l.bakingOutput;
                return b.isBaked && b.lightmapBakeType == LightmapBakeType.Baked;
            }
            catch { return false; }
        }

        /// <summary>ツリーの節（マップ／スタジオアイテム）の行。選べない、開閉だけ</summary>
        private void CategoryRow(ref bool open, string label)
        {
            if (GUILayout.Button((open ? "▼ " : "▶ ") + label, headStyle, GUILayout.ExpandWidth(true))) open = !open;
        }

        private void DrawNode(EditTarget tg, Transform t, int depth)
        {
            if (t == null) return;
            bool hasChildren = TreeChildren(tg, t).Any();
            bool open = expanded.Contains(t);

            GUILayout.BeginHorizontal();
            GUILayout.Space(depth * 14f);
            if (hasChildren)
            {
                if (GUILayout.Button(open ? "▼" : "▶", rowStyle, GUILayout.Width(18)))
                {
                    if (open) expanded.Remove(t); else expanded.Add(t);
                }
            }
            else GUILayout.Space(22f);
            DrawRowBody(tg, t, NodeLabel(tg, t));
            GUILayout.EndHorizontal();

            if (open)
                foreach (KeyValuePair<EditTarget, Transform> c in TreeChildren(tg, t).ToList()) DrawNode(c.Key, c.Value, depth + 1);
        }

        /// <summary>v0.14.0.0: ツリーに出す子。マップの物は、仮のフォルダに入れた物を本来の親の下に出さない</summary>
        private static IEnumerable<KeyValuePair<EditTarget, Transform>> TreeChildren(EditTarget tg, Transform t)
        {
            MapTarget map = tg as MapTarget;
            return map == null ? ChildNodes(tg, t) : ChildNodes(tg, t).Where(c => !MapLayout.IsAssigned(map, c.Value));
        }

        /// <summary>v0.14.0.0: 仮のフォルダの行と、その中身（子のフォルダ → 物）</summary>
        private void DrawVFolder(MapTarget map, MapLayout.Folder f, int depth)
        {
            List<MapLayout.Folder> subs = MapLayout.ChildFolders(f.id).ToList();
            List<Transform> items = MapLayout.Members(map, f.id).ToList();
            int missing = MapLayout.MissingCount(f.id);
            bool open = expandedFolders.Contains(f.id);

            GUILayout.BeginHorizontal();
            GUILayout.Space(depth * 14f);
            if (subs.Count > 0 || items.Count > 0)
            {
                if (GUILayout.Button(open ? "▼" : "▶", rowStyle, GUILayout.Width(18)))
                {
                    if (open) expandedFolders.Remove(f.id); else expandedFolders.Add(f.id);
                }
            }
            else GUILayout.Space(22f);
            // v0.14.0.1: 仮のフォルダにも表示のトグル（2026-11-09 作者。ほかの行と形を揃える）。
            // 中身（下の仮のフォルダの分も）がひとつでも表示されていればオン。押すと中身を全部そろえる（オプションが決める部品は除く）
            List<Transform> inside = MapLayout.AllMembers(map, f.id).Where(t => !EditState.IsOptionObject(map, t)).ToList();
            bool anyShown = inside.Any(t => EditState.GetActive(map, t));
            GUI.enabled = inside.Count > 0;
            bool vis = GUILayout.Toggle(anyShown, "", GUILayout.Width(18));
            GUI.enabled = true;
            if (vis != anyShown)
            {
                EditState.Change ch = EditState.Begin(inside.Select(t => new KeyValuePair<EditTarget, Transform>(map, t)));
                foreach (Transform t in inside) EditState.SetActive(map, t, vis);
                ch.End();
            }
            string label = f.name + "  " + L("[studioフォルダ]") + (missing > 0 ? "  " + F("（見つからない物 {0} 個）", missing) : "");
            GUIStyle st = vSel == f.id ? rowPrimaryStyle : folderStyle;
            if (GUILayout.Button(label, st, GUILayout.ExpandWidth(true)))
            {
                // 中身をまとめて選ぶ。フォルダ自体は「選んだ仮のフォルダ」として名前の変更などに使う。
                // v0.19.0.0: 足す・外すは Ctrl+Alt（ほかの行と同じトグル。中身が全部選ばれていれば外す）。範囲の端にはならない
                Event ev = Event.current;
                bool toggle = ev.control && ev.alt && !ev.shift;
                // 先祖も入っている物は飛ばす（先祖と一緒に動くので、選ぶと二重に動く）
                List<Transform> all = MapLayout.AllMembers(map, f.id);
                List<Transform> tops = all.Where(t => !all.Any(a => a != t && t.IsChildOf(a))).ToList();
                if (toggle && tops.Count > 0 && tops.All(t => IsSelected(map, t)))
                {
                    selection.RemoveAll(x => x.target == map && tops.Contains(x.t));
                    if (vSel == f.id) vSel = 0;
                }
                else
                {
                    if (!toggle) selection.Clear();
                    foreach (Transform t in tops)
                    {
                        selection.RemoveAll(x => x.t == t && x.target == map);
                        selection.Add(new Sel { target = map, t = t });
                    }
                    vSel = f.id;
                }
                pushToStudio = true;
            }
            if (Event.current.type == EventType.Repaint)
                rowHitsBuilding.Add(new RowHit { rect = GUILayoutUtility.GetLastRect(), folder = f.id });
            GUILayout.EndHorizontal();

            if (!open) return;
            foreach (MapLayout.Folder c in subs) DrawVFolder(map, c, depth + 1);
            foreach (Transform t in items) DrawNode(map, t, depth + 1);
        }

        /// <summary>検索や「変更済みだけ」のときは、ツリーではなくパス付きの一覧にする</summary>
        private void DrawFlatList()
        {
            IEnumerable<KeyValuePair<EditTarget, Transform>> src = AllNodes();
            if (editedOnly) src = src.Where(n => EditState.IsEdited(n.Key, n.Value));
            if (!string.IsNullOrEmpty(search))
                src = src.Where(n => NodeLabel(n.Key, n.Value).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

            int count = 0;
            foreach (KeyValuePair<EditTarget, Transform> n in src)
            {
                if (count++ >= MaxListRows) { GUILayout.Label(F("…ほかにもある（先頭 {0} 件まで）", MaxListRows), rowOffStyle); break; }
                GUILayout.BeginHorizontal();
                DrawRowBody(n.Key, n.Value, FullPath(n.Key, n.Value));
                GUILayout.EndHorizontal();
            }
            if (count == 0) GUILayout.Label(L("該当なし"), rowOffStyle);
        }

        private void DrawRowBody(EditTarget tg, Transform t, string label)
        {
            bool optionLocked = EditState.IsOptionObject(tg, t);
            bool active = EditState.GetActive(tg, t);
            GUI.enabled = !optionLocked;
            bool v = GUILayout.Toggle(active, "", GUILayout.Width(18));
            GUI.enabled = true;
            if (v != active)
            {
                EditState.Change ch = EditState.Begin(new[] { new KeyValuePair<EditTarget, Transform>(tg, t) });
                EditState.SetActive(tg, t, v);
                ch.End();
            }

            bool edited = EditState.IsEdited(tg, t);
            bool isPrimary = Primary != null && Primary.t == t && Primary.target == tg;
            bool shown = tg is StudioTarget ? active : t.gameObject.activeInHierarchy;
            GUIStyle s = isPrimary ? rowPrimaryStyle
                       : IsSelected(tg, t) ? rowSelStyle
                       : edited ? rowEditStyle
                       : !shown ? rowOffStyle
                       : rowStyle;
            string mark = (edited ? "● " : "") + label
                        + (optionLocked ? "  " + L("[オプション]") : "")
                        + (EditState.IsFKBone(tg, t) ? "  [FK]" : "")
                        + (EditState.IsStaticBatched(t) ? "  " + L("[静的]") : "")
                        + (tg is MapTarget && MapEditFormat.HasLight(t) ? "  " + (EditState.GetLightOn(t) ? L("[ライト]") : L("[ライト消]")) : "");   // v0.20.0.0
            if (GUILayout.Button(mark, s, GUILayout.ExpandWidth(true)))
            {
                // v0.19.0.0: 一般的な GUI の作法に揃えた（2026-11-29 作者）。
                // クリック・Ctrl+クリックはその行だけ、Ctrl+Alt+クリックは足す／外す、Ctrl+Shift+クリックは範囲の始点・終点
                vSel = 0;
                Event ev = Event.current;
                if (ev.control && ev.shift) RangeClick(tg, t);
                else if (ev.control && ev.alt) ToggleSelection(tg, t);
                else { selection.Clear(); selection.Add(new Sel { target = tg, t = t }); pushToStudio = true; }
            }
            if (Event.current.type == EventType.Repaint) rowOrderBuilding.Add(new KeyValuePair<EditTarget, Transform>(tg, t));

            if (tg is StudioTarget && Event.current.type == EventType.Repaint)
            {
                ObjectCtrlInfo body = StudioBody.Of(t);
                // v0.16.1.0: キャラの行もドラッグできる（フォルダへ入れる・出す）。入れ先にはならない（Drop で外す）
                if (body != null) rowHitsBuilding.Add(new RowHit { rect = GUILayoutUtility.GetLastRect(), body = body });
            }
            // v0.14.0.0: マップの物の行も（仮のフォルダへのドラッグ）。検索の一覧の行は入れない
            if (tg is MapTarget && Event.current.type == EventType.Repaint && string.IsNullOrEmpty(search) && !editedOnly)
                rowHitsBuilding.Add(new RowHit { rect = GUILayoutUtility.GetLastRect(), map = t });

            // 主の選択の行までスクロールする。行の位置が分かるのは Repaint のときだけ（ノウハウ §5）
            if (isPrimary && scrollToPrimary && Event.current.type == EventType.Repaint)
            {
                Rect r = GUILayoutUtility.GetLastRect();
                treeScroll.y = Mathf.Max(0, r.y - treeHeight * 0.4f);
                scrollToPrimary = false;
            }
        }

        // ==================== 範囲の選択（v0.19.0.0） ====================
        // Ctrl+Shift+クリックで始点と終点を交互に指定する（2026-11-29 作者）。
        // - 始点の行は選択に足す。終点で、始点から終点までの間（ツリー・一覧に出ている並び）のうち、同じ親の行をまとめて足す
        // - 終点が始点と親の違う行なら、前の始点は忘れて、その行を新しい始点にする
        // - 足すだけ（間にすでに選んでいる行があっても外さない）。主の選択は終点
        // - 始点を決めたあとに選択がほかの操作で変わったら、始点は忘れる（選択を始点の直後の写しと比べる）
        // - 親は「ツリーに出ている親」。中身（子）は範囲に入れない（親と一緒に動くので、両方選ぶと二重に動く）。
        //   フォルダごと足したいときは、フォルダの行を Ctrl+Alt+クリックで足す

        /// <summary>
        /// ツリーに出ている親を表すキー。studioフォルダに入れたマップの物はそのstudioフォルダ、マップ・スタジオアイテムの最上段はそれぞれ同じキー。
        /// 検索・「変更済みだけ」の一覧でも同じキーで比べる
        /// </summary>
        private static object ParentKeyOf(EditTarget tg, Transform t)
        {
            MapTarget map = tg as MapTarget;
            if (map != null)
            {
                int vf = MapLayout.FolderOf(map, t);
                if (vf > 0) return "studioFolder:" + vf;
                if (map.TopNodes.Contains(t)) return "mapTop";
                return t.parent;
            }
            ItemTarget it = tg as ItemTarget;
            if (it != null)
            {
                if (it.TopNodes.Contains(t) && it.oci != null && it.oci.guideObject != null) return it.oci.guideObject.transformTarget;   // ツリーではアイテムの本体の下に出る
                return t.parent;
            }
            ObjectCtrlInfo parent = StudioBody.Parent(StudioBody.Of(t));
            return parent != null ? (object)parent.guideObject.transformTarget : "studioTop";
        }

        /// <summary>範囲の始点が生きているか（始点を決めたあと、選択がほかの操作で変わっていない）</summary>
        private bool RangePending()
        {
            if (rangeStart == null || rangeStart.t == null || rangeSnapshot == null) return false;
            if (rangeSnapshot.Count != selection.Count) return false;
            for (int i = 0; i < selection.Count; i++)
                if (selection[i].t != rangeSnapshot[i].t || selection[i].target != rangeSnapshot[i].target) return false;
            return true;
        }

        private string RangeHint()
        {
            if (!RangePending())
                return L("ツリーの行: クリックで選ぶ／ Ctrl+Alt+クリック：足す・外す／ Ctrl+Shift+クリック：始点と終点で範囲（同じ親の行）");
            return (rangeNote.Length > 0 ? rangeNote + L("。") : "") + F("範囲の始点: {0}（同じ親の行を Ctrl+Shift+クリックで終点）", NodeLabel(rangeStart.target, rangeStart.t));
        }

        /// <summary>行を選択に足す（選んでいれば最後に並べ直す＝主の選択にする）</summary>
        private void AddRow(EditTarget tg, Transform t)
        {
            selection.RemoveAll(s => s.t == t && s.target == tg);
            selection.Add(new Sel { target = tg, t = t });
        }

        private void RangeClick(EditTarget tg, Transform t)
        {
            pushToStudio = true;
            rangeNote = "";
            if (RangePending())
            {
                object key = ParentKeyOf(tg, t);
                int a = rowOrder.FindIndex(r => r.Key == rangeStart.target && r.Value == rangeStart.t);
                int b = rowOrder.FindIndex(r => r.Key == tg && r.Value == t);
                if (a >= 0 && b >= 0 && Equals(ParentKeyOf(rangeStart.target, rangeStart.t), key))
                {
                    int lo = Math.Min(a, b), hi = Math.Max(a, b);
                    List<KeyValuePair<EditTarget, Transform>> rows = rowOrder.GetRange(lo, hi - lo + 1)
                        .Where(r => r.Value != null && Equals(ParentKeyOf(r.Key, r.Value), key)).ToList();
                    foreach (KeyValuePair<EditTarget, Transform> r in rows)
                        if (!(r.Key == tg && r.Value == t)) AddRow(r.Key, r.Value);
                    AddRow(tg, t);   // 主の選択は終点
                    rangeStart = null;
                    rangeSnapshot = null;
                    organizeMessage = F("範囲で {0} 個を選んだ", rows.Count);
                    return;
                }
                rangeNote = L("前の始点と親が違うので、ここを新しい始点にした");
            }
            AddRow(tg, t);
            rangeStart = new Sel { target = tg, t = t };
            rangeSnapshot = selection.ToList();
        }

        // ==================== 選んだノードの編集 ====================

        private void DrawSelectionEditor()
        {
            GUILayout.Space(4);
            Sel p = Primary;
            if (p == null)
            {
                if (HelpShown) GUILayout.Label(L("ツリーでノードを選ぶか、画面で Ctrl+クリックすると、ここで編集できる"), rowOffStyle);
                return;
            }

            bool allOption = selection.All(s => EditState.IsOptionObject(s.target, s.t));
            GUILayout.BeginHorizontal();
            // v0.13.2.0: 表示のトグルをこの行に（2026-11-06 作者）。最小の幅に収めるため、複数選択の文字は短く
            //（「数値は主の選択」は座標操作の上へ）。オプションが表示を決める部品は押せなくし、理由は下の注意書きに
            GUILayout.Label(selection.Count > 1 ? F("{0} 個を選択中", selection.Count) : L("選択中"), rowOffStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(8);
            GUI.enabled = !allOption;
            bool primaryShown = EditState.GetActive(p.target, p.t);
            bool act = GUILayout.Toggle(primaryShown, " " + L("表示"), toggleStyle, GUILayout.ExpandWidth(false));
            GUI.enabled = true;
            if (act != primaryShown)
            {
                EditState.Change ch = EditState.Begin(SelNodes());
                foreach (Sel s in selection)
                    if (!EditState.IsOptionObject(s.target, s.t)) EditState.SetActive(s.target, s.t, act);
                ch.End();
            }
            GUILayout.FlexibleSpace();
            // v0.7.0.0: マップの中の物の複製（2026-10-27 作者 の要望。置き場所は「選択を解除」の左）。
            // v0.12.0.0: スタジオのアイテム・フォルダ・ライトも（バニラの複製）。削除も足した（スタジオのものだけ）。v0.17.0.0: キャラも。
            // 押したら横並びを閉じてから実行する（途中で抜けると、スクロールの中の並びが崩れる）
            int action = 0;
            List<ObjectCtrlInfo> bodiesNow = SelectedBodies();
            bool hasBodies = bodiesNow.Count > 0;
            GUI.enabled = hasBodies || selection.Any(s => s.target is MapTarget);
            if (GUILayout.Button(L("複製"), GUILayout.ExpandWidth(false))) action = 1;
            // v0.7.1.0: 複製の解除。複製そのものを選んでいるときだけ押せる
            GUI.enabled = selection.Any(s => EditState.IsClone(s.t));
            if (GUILayout.Button(L("複製解除"), GUILayout.ExpandWidth(false))) action = 2;
            GUI.enabled = hasBodies;
            // v0.19.1.0: 取り消せる削除は1回押しで消す（2026-11-30 作者「取り消せるなら警告抜きで削除でいい」）。
            // ルート・カメラが入っていて取り消せない削除（バニラの削除で履歴も消える）だけ、今までどおり3秒以内の2回押し
            bool undoableDelete = hasBodies && StudioUndo.CanUndoDelete(bodiesNow);
            bool armed = !undoableDelete && Time.unscaledTime < deleteArmedUntil;
            if (GUILayout.Button(armed ? L("本当に削除") : L("削除"), armed ? dangerButtonStyle : GUI.skin.button, GUILayout.ExpandWidth(false)))
                action = undoableDelete || armed ? 3 : 4;
            GUI.enabled = true;
            if (GUILayout.Button(L("選択を解除"), GUILayout.ExpandWidth(false))) action = 5;
            GUILayout.EndHorizontal();
            switch (action)
            {
                case 1: DuplicateSelection(); return;
                case 2:
                    int n = EditState.RemoveClones(selection.Select(s => s.t).ToList());
                    cloneMessage = "";
                    Plugin.Logger.LogInfo($"[SME] 複製を {n} 個解除した");
                    return;   // 解除したものは次の Update で選択から外れる
                case 3: deleteArmedUntil = 0f; DeleteSelection(); return;
                case 4: deleteArmedUntil = Time.unscaledTime + 3f; break;
                case 5: selection.Clear(); vSel = 0; cloneMessage = ""; return;
            }
            if (armed) GUILayout.Label(L("ルート・カメラが入っているので、この削除は取り消せない（取り消しの履歴も消える）。中に入っているものも消える。3 秒以内にもう一度押すと消す"), warnStyle);
            if (cloneMessage.Length > 0) GUILayout.Label(cloneMessage, warnStyle);
            GUILayout.Label($"{KindLabel(p.target, p.t)}: {FullPath(p.target, p.t)}", headStyle);
            if (EditState.IsAnimated(p.target))
                GUILayout.Label(L("このアイテムはアニメーション付き。動かした値がアニメに上書きされることがある"), warnStyle);
            // v0.13.0.0: フォルダは中身をフォルダの原点から拡縮する（StudioGroup）。拡縮しないのはライトと拡縮できないアイテムだけ
            if (pad.mode == TransformPad.Mode.Scale
                && selection.Any(s => EditState.YawOnly(s.target, s.t) || (!EditState.CanScale(s.target, s.t) && StudioGroup.FolderOf(s.target, s.t) == null)))
                GUILayout.Label(L("キャラ・ライトと、拡縮できないアイテムは拡縮しない"), warnStyle);
            // v0.16.0.0: キャラは縦軸の回転だけ（2026-11-22 作者）
            if (pad.mode == TransformPad.Mode.Rotate && selection.Any(s => EditState.YawOnly(s.target, s.t)))
                GUILayout.Label(L("キャラは縦軸（Y）の回転だけ（上の輪・Y のくさび・Y の欄）"), warnStyle);
            // v0.17.0.0: キャラの入ったフォルダはアイテムと同じに回し・拡縮する。中のキャラは位置と縦軸の向きだけが変わる（2026-11-23 作者）
            if (HelpShown && pad.mode != TransformPad.Mode.Move && selection.Any(s => StudioGroup.HasChar(StudioGroup.FolderOf(s.target, s.t))))
                GUILayout.Label(pad.mode == TransformPad.Mode.Rotate ? L("フォルダの中のキャラは傾かない（位置と縦軸の向きだけが変わる）")
                                                                     : L("フォルダの中のキャラは大きさが変わらない（位置だけ動く）"), rowOffStyle);
            if (pad.group != null)
                GUILayout.Label(F("studioフォルダ: {0}（数値は studioフォルダの原点・軸・拡縮）", pad.group.name), headStyle);
            if (pad.group != null || selection.Any(s => StudioGroup.FolderOf(s.target, s.t) != null))
            {
                // v0.13.0.0: 中心だけ動かす（3D ツールのピボット編集）。v0.13.2.0: 文言を「座標原点だけを動かす」に（作者）
                pad.originOnly = GUILayout.Toggle(pad.originOnly, " " + L("座標原点だけを動かす"), toggleStyle);
                // v0.22.0.0: 説明を隠しても、拡縮モードで拡縮が効かない知らせだけは出す
                if (HelpShown || (pad.originOnly && pad.mode == TransformPad.Mode.Scale))
                    GUILayout.Label(pad.originOnly
                        ? (pad.mode == TransformPad.Mode.Scale ? L("座標原点だけを動かすあいだは拡縮しない")
                           : pad.group != null ? L("studioフォルダの原点だけを動かす・回す。中身は動かさない（Reset で原点を中身の足元の中央に戻す）")
                           : L("フォルダの原点だけを動かす・回す。中身とフォルダ以外は動かさない"))
                        : L("フォルダは原点とフォルダの軸を基準に、中身ごと動かす・回す・拡縮する"), rowOffStyle);
            }

            NodeEdit e = EditState.Get(p.target, p.t);
            EditFlags f = e != null ? e.flags : EditFlags.None;
            bool allFK = selection.All(s => EditState.IsFKBone(s.target, s.t));
            if (allOption)
                GUILayout.Label(L("表示はアイテムのオプションが決める（オプションで切り替える）"), warnStyle);
            if (selection.Any(s => EditState.IsStaticBatched(s.t)))
                GUILayout.Label(Unbatcher.Ready
                    ? L("[静的] のものは、位置・回転・拡縮を変えるとそれだけ静的バッチから外して動かせるようにする")
                    : L("[静的] のものは、準備ができるまで位置・回転・拡縮を変えても見た目が動かない（準備が終わると反映される）"), warnStyle);

            // v0.6.13.0: 区切りが分かるよう、見出し・表示・座標操作・ボタンの間に間隔を取る（作者 の調整案）
            GUILayout.Space(SectionGap);

            // v0.13.1.0: 表示の Reset は外した。v0.13.2.0: 表示のトグルは「選択中」の行へ移した（2026-11-06 作者）
            if (HelpShown && selection.Count > 1 && pad.group == null) GUILayout.Label(L("数値は主の選択（最後に選んだもの）の値"), rowOffStyle);

            // v0.5.0.0: 位置・回転・拡縮は座標操作の UI（TransformPad）で。仕様は documents/MapController 座標操作UI 仕様（案）.md
            pad.Draw(selection.Select(x => new TransformPad.Item { target = x.target, t = x.t }).ToList(),
                     new TransformPad.Item { target = p.target, t = p.t }, rowOffStyle);
            GUILayout.Space(SectionGap);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(selection.Count > 1 ? L("選んだものを元に戻す") : L("このノードを元に戻す")))
            {
                EditState.Change ch = EditState.Begin(StudioGroup.Expand(SelNodes()));
                // v0.17.0.0: フォルダの向きを戻しても中のキャラは傾けない（選んでいるキャラは自分の元の向きに戻す）
                StudioGroup.Upright up = StudioGroup.KeepUpright(selection.Select(s => StudioGroup.FolderOf(s.target, s.t)).Where(fo => fo != null),
                                                                 new HashSet<Transform>(selection.Select(s => s.t)));
                foreach (Sel s in selection.ToList())
                {
                    StudioGroup.ResetScale(StudioGroup.FolderOf(s.target, s.t));   // v0.13.0.0: フォルダの拡縮も 1 に
                    EditState.Reset(s.target, s.t, EditFlags.All);
                }
                StudioGroup.ApplyUpright(up);
                ch.End();
            }
            // v0.10.0.0: スタジオの本体はバニラが保存する値なので、まとめて戻すボタンは出さない（選んだものの「元に戻す」だけ）
            if (!(p.target is StudioTarget)
                && GUILayout.Button(p.target is MapTarget ? L("マップの編集を全部元に戻す") : L("このアイテムの部品の編集を全部元に戻す")))
            {
                EditState.Change ch = EditState.Begin(EditState.EditedNodes(p.target).Select(t => new KeyValuePair<EditTarget, Transform>(p.target, t)).ToList());
                EditState.ResetTarget(p.target);
                ch.End();
            }
            GUILayout.EndHorizontal();
        }

        // ==================== 整理（v0.11.0.0） ====================

        /// <summary>
        /// 整理（名前・フォルダ・親子・複製・削除）の対象の本体。
        /// v0.16.0.0 はキャラを外し、v0.16.1.0 でフォルダに入れる・出すだけ入れた。
        /// v0.17.0.0: キャラも複製・削除・名前の変更をアイテムと同じに扱う（2026-11-23 作者。キャラが特別なのは座標操作だけ）
        /// </summary>
        private List<ObjectCtrlInfo> SelectedBodies()
        {
            return selection.Where(s => s.target is StudioTarget).Select(s => StudioBody.Of(s.t)).Where(o => o != null).Distinct().ToList();
        }

        /// <summary>v0.16.1.0: parent の下へ入れられるか。キャラはフォルダの下か最上段だけ（アイテム・ライトの下には入れない）</summary>
        private static bool CanGoUnder(ObjectCtrlInfo child, ObjectCtrlInfo parent)
        {
            return !(child is OCIChar) || parent == null || parent is OCIFolder;
        }

        private RowHit? RowAt(Vector2 pos)
        {
            foreach (RowHit h in rowHits) if (h.rect.Contains(pos)) return h;
            return null;
        }

        /// <summary>
        /// ツリーの行のドラッグ。ボタンより先に見る（ボタンが MouseDown を使ってしまうため、ここでは使わない）。
        /// ドラッグになったら hotControl を外して、離したときに行のボタンのクリックにならないようにする
        /// </summary>
        private void HandleTreeDrag()
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && !e.control && !e.shift)
            {
                dragFrom = RowAt(e.mousePosition);
                dragStart = e.mousePosition;
                dragging = false;
            }
            else if (e.type == EventType.MouseDrag && dragFrom != null)
            {
                if (!dragging && (e.mousePosition - dragStart).magnitude > ClickSlop)
                {
                    dragging = true;
                    GUIUtility.hotControl = 0;
                }
                if (dragging)
                {
                    dropHint = Drop(RowAt(e.mousePosition), e.mousePosition, false);
                    e.Use();
                }
            }
            else if (e.type == EventType.MouseUp && e.button == 0)
            {
                if (dragging)
                {
                    Drop(RowAt(e.mousePosition), e.mousePosition, true);
                    e.Use();
                }
                dragFrom = null;
                dragging = false;
            }
        }

        /// <summary>
        /// 離した先で何をするか。run が false なら説明だけを返す。
        /// スタジオの本体は本体の行へ（v0.11.0.0）。v0.14.0.0: マップの物は仮のフォルダへ、仮のフォルダは別の仮のフォルダへ。
        /// マップとスタジオの間は行き来できない
        /// </summary>
        private string Drop(RowHit? over, Vector2 pos, bool run)
        {
            RowHit from = dragFrom.Value;
            if (from.body != null)
            {
                List<ObjectCtrlInfo> moving = DragSet();
                ObjectCtrlInfo target = over != null ? over.Value.body : null;
                string what = moving.Count > 1 ? F("{0} 個", moving.Count) : "'" + StudioBody.Name(moving[0]) + "'";
                // v0.16.1.0: キャラの下には入れない。キャラはフォルダの下か最上段だけ
                if (target is OCIChar) return F("{0} を移動中。キャラの下には入れられない", what);
                if (target != null && !moving.Any(o => CanGoUnder(o, target))) return F("{0} を移動中。キャラはフォルダの下か最上段にだけ入れられる", what);
                if (target != null)
                {
                    if (run) DoParent(moving, target);
                    return moving.All(o => CanGoUnder(o, target)) ? F("{0} → '{1}' の下へ（離すと入れる）", what, StudioBody.Name(target))
                                                                  : F("{0} → '{1}' の下へ（離すと入れる。キャラは入れない）", what, StudioBody.Name(target));
                }
                if (studioCategoryRect.Contains(pos)) { if (run) DoParent(moving, null); return F("{0} → 最上段へ（離すと親から外す）", what); }
                return F("{0} を移動中。入れ先の行の上で離す", what);
            }

            MapTarget map = EditState.CurrentMap();
            if (map == null || !MapLayout.Usable(map)) return "";
            int intoFolder = 0;            // 入れ先の仮のフォルダ（-1 は「出す」）
            Transform before = null;       // その物の前に並べる
            string where = null;
            if (over != null && over.Value.folder > 0)
            {
                intoFolder = over.Value.folder;
                where = F("studioフォルダ '{0}' へ", MapLayout.Get(intoFolder).name);
            }
            else if (over != null && over.Value.map != null && MapLayout.FolderOf(map, over.Value.map) > 0)
            {
                intoFolder = MapLayout.FolderOf(map, over.Value.map);
                before = over.Value.map;
                where = F("studioフォルダ '{0}' の、'{1}' の前へ", MapLayout.Get(intoFolder).name, before.name);
            }
            else if (mapCategoryRect.Contains(pos))
            {
                intoFolder = -1;
            }

            if (from.folder > 0)
            {
                MapLayout.Folder f = MapLayout.Get(from.folder);
                if (f == null) return "";
                string what = F("studioフォルダ '{0}'", f.name);
                if (intoFolder == 0) return F("{0} を移動中。入れ先のstudioフォルダの行か、「マップ」の行（最上段へ）の上で離す", what);
                if (intoFolder == f.id || (intoFolder > 0 && MapLayout.IsInside(intoFolder, f.id))) return F("{0} は自分の中へは入れられない", what);
                if (intoFolder == -1) where = L("最上段へ");
                if (run)
                {
                    MapLayout.State lb = StudioUndo.BeginLayout();
                    bool ok = MapLayout.SetParent(f.id, intoFolder);
                    StudioUndo.EndLayout(lb);
                    if (ok && intoFolder > 0) expandedFolders.Add(intoFolder);
                    organizeMessage = ok ? F("{0} を{1}移した", what, where) : F("{0} は今と同じ場所", what);
                }
                return F("{0} → {1}（離すと移す）", what, where);
            }

            if (from.map != null)
            {
                List<Transform> moving = selection.Any(x => x.target == map && x.t == from.map)
                    ? selection.Where(x => x.target == map).Select(x => x.t).ToList()
                    : new List<Transform> { from.map };
                string what = moving.Count > 1 ? F("{0} 個", moving.Count) : "'" + moving[0].name + "'";
                if (intoFolder == 0) return F("{0} を移動中。studioフォルダの行、studioフォルダの中の行（その前へ）、「マップ」の行（studioフォルダから出す）の上で離す", what);
                if (before != null && moving.Contains(before)) return F("{0} を移動中（自分の前には並べられない）", what);
                if (intoFolder == -1) where = L("studioフォルダから出して本来の場所へ");
                if (run)
                {
                    MapLayout.State lb = StudioUndo.BeginLayout();
                    int n = MapLayout.Assign(map, moving, intoFolder, before);
                    StudioUndo.EndLayout(lb);
                    if (intoFolder > 0) foreach (int id in MapLayout.Chain(intoFolder)) expandedFolders.Add(id);
                    organizeMessage = intoFolder == -1 ? F("{0} 個を{1}戻した（リストの見かけだけ。マップの実際の親子は変えない）", n, where)
                                                      : F("{0} 個を{1}入れた（リストの見かけだけ。マップの実際の親子は変えない）", n, where);
                    Plugin.Logger.LogInfo($"[SME] {organizeMessage}");
                }
                return F("{0} → {1}（離すと入れる）", what, where);
            }
            return "";
        }

        /// <summary>ドラッグで動かすもの。選んでいる行をつかんだら選んだ本体全部、そうでなければその行だけ</summary>
        private List<ObjectCtrlInfo> DragSet()
        {
            ObjectCtrlInfo from = dragFrom.Value.body;
            List<ObjectCtrlInfo> sel = SelectedBodies();
            return sel.Contains(from) ? sel : new List<ObjectCtrlInfo> { from };
        }

        // ==================== 仮のフォルダ（v0.14.0.0） ====================

        /// <summary>ツリーの下。マップの物を選んでいるか、仮のフォルダを選んだときに出す</summary>
        private void DrawMapFolders(MapTarget map)
        {
            if (!MapLayout.Usable(map))
            {
                GUILayout.Label(F("studioフォルダ {0} 個は、別のマップで作ったもの（このマップでは使えない）", MapLayout.FolderCount), warnStyle);
                if (GUILayout.Button(L("そのstudioフォルダを捨てる"), GUILayout.ExpandWidth(false)))
                {
                    MapLayout.State lb = StudioUndo.BeginLayout();   // v0.18.0.0: studioフォルダの操作は取り消せる
                    MapLayout.Clear();
                    StudioUndo.EndLayout(lb);
                    vSel = 0;
                }
                return;
            }
            List<Transform> picked = selection.Where(x => x.target == map).Select(x => x.t).ToList();
            MapLayout.Folder cur = vSel > 0 ? MapLayout.Get(vSel) : null;
            if (cur == null) vSel = 0;

            GUILayout.BeginHorizontal();
            string make = cur != null ? L("この中にstudioフォルダを作る") : picked.Count > 0 ? L("新しいstudioフォルダにまとめる") : L("新しいstudioフォルダ");
            if (GUILayout.Button(make, GUILayout.ExpandWidth(false)))
            {
                // 仮のフォルダを選んでいるときは、その中に空のフォルダを作る
                MapLayout.State lb = StudioUndo.BeginLayout();
                MapLayout.Folder f = MapLayout.Create(map, L("studioフォルダ"), cur != null ? cur.id : -1, cur != null ? null : picked);   // v0.21.0.0: 最初の名前も選んだ言語で
                StudioUndo.EndLayout(lb);
                if (f != null)
                {
                    foreach (int id in MapLayout.Chain(f.id)) expandedFolders.Add(id);
                    organizeMessage = (cur == null && picked.Count > 0 ? F("新しいstudioフォルダを作り、{0} 個を入れた。", picked.Count) : L("新しいstudioフォルダを作った。")) + L("名前は下の欄で変えられる");
                    Plugin.Logger.LogInfo($"[SME] {organizeMessage}");
                    vSel = f.id;
                    vRenameFor = 0;
                    cur = f;
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (HelpShown) GUILayout.Label(L("マップの行は、studioフォルダの行の上で離すとその中へ、studioフォルダの中の行の上ならその前へ並ぶ（「マップ」の行の上ならstudioフォルダから出す）。" +
                            "リストの見かけだけで、マップの実際の親子は変えない"), rowOffStyle);
            if (organizeMessage.Length > 0) GUILayout.Label(organizeMessage, rowOffStyle);

            if (cur == null) return;
            GUILayout.Space(4);
            if (vRenameFor != cur.id) { vRenameFor = cur.id; vRenameText = cur.name; }
            GUILayout.BeginHorizontal();
            GUILayout.Label(L("名前"), GUILayout.ExpandWidth(false));
            vRenameText = GUILayout.TextField(vRenameText ?? "", GUILayout.ExpandWidth(true));
            if (GUILayout.Button(L("名前を変える"), GUILayout.ExpandWidth(false)))
            {
                MapLayout.State lb = StudioUndo.BeginLayout();
                MapLayout.Rename(cur.id, vRenameText);
                StudioUndo.EndLayout(lb);
                vRenameText = cur.name;
                organizeMessage = F("studioフォルダの名前を '{0}' にした", cur.name);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            // v0.15.1.0: 空のときは「消す」と出す（2026-11-17 作者: 空にしたあと消すボタンが「解く」で、消せると読めなかった）。
            // することは同じ Dissolve（中身が無ければフォルダが無くなるだけ）
            bool empty = MapLayout.IsEmptyFolder(cur.id);
            if (GUILayout.Button(empty ? L("空のstudioフォルダを消す") : L("studioフォルダを解く"), GUILayout.ExpandWidth(false)))
            {
                string name = cur.name;
                MapLayout.State lb = StudioUndo.BeginLayout();
                MapLayout.Dissolve(cur.id);
                StudioUndo.EndLayout(lb);
                vSel = 0;
                organizeMessage = empty ? F("空のstudioフォルダ '{0}' を消した", name) : F("studioフォルダ '{0}' を解いた（中身はひとつ上へ出した）", name);
                Plugin.Logger.LogInfo($"[SME] {organizeMessage}");
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DoParent(List<ObjectCtrlInfo> moving, ObjectCtrlInfo parent)
        {
            int n = StudioUndo.SetParentAll(moving.Where(o => o != parent && CanGoUnder(o, parent)), parent);   // v0.16.1.0。v0.18.0.0: 取り消せる
            if (parent != null && n > 0) expanded.Add(parent.guideObject.transformTarget);
            AfterOrganize(n == 0 ? L("入れられなかった（自分の子の下や、今と同じ親の下には入れられない）")
                                 : parent != null ? F("{0} 個を '{1}' の下へ入れた", n, StudioBody.Name(parent)) : F("{0} 個を最上段へ出した", n));
        }

        /// <summary>
        /// 整理のあとの知らせ。v0.18.0.0 までは親子を変えたらスタジオの取り消しの履歴を消していた（履歴の値は前の親から見た位置なので、
        /// 戻すと別の場所へ飛ぶ）。今は親子の変更も履歴に積むので、取り消しは必ず親子を戻してから前の値を戻す順になり、消さなくてよい
        /// </summary>
        private void AfterOrganize(string message)
        {
            organizeMessage = message;
            Plugin.Logger.LogInfo($"[SME] {message}");
            Sel p = Primary;
            if (p != null) Reveal(p.target, p.t);
        }

        /// <summary>選んだ本体の整理（名前・フォルダ・親子）。スタジオで本体を選んでいるときだけ出す</summary>
        private void DrawOrganize()
        {
            List<ObjectCtrlInfo> bodies = SelectedBodies();
            if (bodies.Count == 0) return;
            Sel p = Primary;
            ObjectCtrlInfo primary = p != null && p.target is StudioTarget ? StudioBody.Of(p.t) : null;

            GUILayout.Space(4);

            // 名前を変えられるのはフォルダ・アイテム・キャラ（ライトの名前はバニラが決める）。v0.17.0.0: キャラも
            if (primary is OCIFolder || primary is OCIItem || primary is OCIChar)
            {
                if (renameFor != primary) { renameFor = primary; renameText = StudioBody.Name(primary); }
                GUILayout.BeginHorizontal();
                GUILayout.Label(L("名前"), GUILayout.ExpandWidth(false));
                renameText = GUILayout.TextField(renameText ?? "", GUILayout.ExpandWidth(true));
                if (GUILayout.Button(L("名前を変える"), GUILayout.ExpandWidth(false)))
                {
                    StudioUndo.Rename(primary, renameText);   // v0.18.0.0: 取り消せる
                    renameText = StudioBody.Name(primary);
                    organizeMessage = F("名前を '{0}' にした", renameText);
                }
                GUI.enabled = StudioOrganize.IsRenamed(primary);
                if (GUILayout.Button(L("元の名前"), GUILayout.ExpandWidth(false)))
                {
                    StudioUndo.Rename(primary, "");
                    renameText = StudioBody.Name(primary);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                if (HelpShown && primary is OCIItem)
                    GUILayout.Label(L("アイテムの名前は SME がシーンに保存する（バニラはアイテムの名前を保存しないため）"), rowOffStyle);
                else if (HelpShown && primary is OCIChar)
                    GUILayout.Label(L("キャラの名前は SME がシーンに保存する。変わるのはワークスペースの表示だけで、キャラカードの名前は変わらない"), rowOffStyle);
            }

            ObjectCtrlInfo under = primary is OCIChar ? null : primary;   // v0.16.0.0: キャラの下には入れない
            GUILayout.BeginHorizontal();
            GUI.enabled = under != null && bodies.Any(o => o != under && CanGoUnder(o, under));
            if (GUILayout.Button(L("主の選択の下に入れる"), GUILayout.ExpandWidth(false)))
                DoParent(bodies.Where(o => o != under).ToList(), under);
            GUI.enabled = bodies.Any(o => StudioBody.Parent(o) != null);
            if (GUILayout.Button(L("親から外す"), GUILayout.ExpandWidth(false)))
                DoParent(bodies.Where(o => StudioBody.Parent(o) != null).ToList(), null);
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        /// <summary>新しいフォルダ。本体を選んでいればまとめて入れ、いなければ空で作る。できたフォルダを選ぶ</summary>
        private void NewFolder(List<ObjectCtrlInfo> bodies)
        {
            int count = StudioOrganize.TopMost(bodies).Count;
            OCIFolder f = count > 0 ? StudioUndo.MakeFolder(bodies, "フォルダー") : StudioUndo.NewFolder();   // v0.18.0.0: 取り消せる
            if (f == null) return;
            selection.Clear();
            selection.Add(new Sel { target = StudioTarget.Instance, t = f.guideObject.transformTarget });
            expanded.Add(f.guideObject.transformTarget);
            pushToStudio = true;
            renameFor = null;   // 名前の欄を新しいフォルダの名前にする
            AfterOrganize((count > 0 ? F("新しいフォルダを作り、{0} 個を入れた。", count) : L("新しいフォルダを作った。")) + L("名前は下の欄で変えられる"));
        }

        /// <summary>
        /// 選んだスタジオのアイテム・フォルダ・ライト・キャラを消す。v0.18.0.0: 消さずに隠して取り消せるようにした（StudioUndo）。
        /// 中にルート・カメラが入っているものを含むときだけ、今までどおりバニラの削除（取り消せない。取り消しの履歴も消す）
        /// </summary>
        private void DeleteSelection()
        {
            bool undoable;
            int n = StudioUndo.Delete(SelectedBodies(), out undoable);
            selection.RemoveAll(s => s.target is StudioTarget);   // 部品は次の Update で外れる（隠したもの・消えたもの）
            lastStudioSet = new List<ObjectCtrlInfo>();
            AfterOrganize(undoable ? F("{0} 個を削除した（Z で取り消せる）", n)
                                   : F("{0} 個を削除した（ルート・カメラが入っていたので取り消せない削除にした）", n));
        }


        /// <summary>選んだマップの中の物・スタジオの本体を複製し、できた写しを選び直す（主の選択は最後の写し）</summary>
        private void DuplicateSelection()
        {
            var errors = new List<string>();
            List<KeyValuePair<EditTarget, Transform>> made = EditState.Clone(SelNodes().Where(n => !(n.Key is StudioTarget)).ToList(), errors);
            // v0.12.0.0: スタジオの本体はバニラの複製で
            List<ObjectCtrlInfo> dup = StudioOrganize.Duplicate(SelectedBodies());
            StudioUndo.Created(dup);   // v0.18.0.0: 取り消すと写しを隠す
            made.AddRange(dup.Select(o => new KeyValuePair<EditTarget, Transform>(StudioTarget.Instance, o.guideObject.transformTarget)));
            if (dup.Count > 0)
            {
                organizeMessage = F("{0} 個を複製した（元と同じ位置・同じ親の下）", dup.Count);
                Plugin.Logger.LogInfo($"[SME] {organizeMessage}");
            }
            if (made.Count > 0)
            {
                selection.Clear();
                foreach (KeyValuePair<EditTarget, Transform> kv in made) selection.Add(new Sel { target = kv.Key, t = kv.Value });
                Reveal(made[made.Count - 1].Key, made[made.Count - 1].Value);
                pushToStudio = true;
            }
            cloneMessage = errors.Count == 0 ? "" : L("複製できなかったもの: ") + string.Join(L(" ／ "), errors.Take(3).ToArray())
                                                    + (errors.Count > 3 ? F(" ほか {0} 件", errors.Count - 3) : "");
        }

        private List<KeyValuePair<EditTarget, Transform>> SelNodes()
        {
            return selection.Where(s => s.t != null).Select(s => new KeyValuePair<EditTarget, Transform>(s.target, s.t)).ToList();
        }

        // ==================== スタイル ====================

        private void EnsureStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            var pad = new RectOffset(2, 2, 1, 1);
            // 文字を出すスタイルは全部折り返す（パネルの幅は固定。上の Window の注記を参照）
            rowStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, padding = pad, margin = pad, wordWrap = true };
            rowPrimaryStyle = new GUIStyle(rowStyle) { fontStyle = FontStyle.Bold };
            rowPrimaryStyle.normal.textColor = new Color(0.45f, 0.85f, 1f);
            rowSelStyle = new GUIStyle(rowStyle);
            rowSelStyle.normal.textColor = new Color(0.45f, 0.85f, 1f);
            rowEditStyle = new GUIStyle(rowStyle);
            rowEditStyle.normal.textColor = new Color(1f, 0.85f, 0.35f);
            rowOffStyle = new GUIStyle(rowStyle) { wordWrap = true };
            folderStyle = new GUIStyle(rowStyle);
            folderStyle.normal.textColor = new Color(0.75f, 0.9f, 0.65f);   // v0.14.0.0: 仮のフォルダの行
            rowOffStyle.normal.textColor = new Color(0.6f, 0.6f, 0.6f);
            headStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = true };
            warnStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            warnStyle.normal.textColor = new Color(1f, 0.6f, 0.4f);
            alertStyle = new GUIStyle(warnStyle) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(8, 8, 12, 12) };
            fieldStyle = new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleCenter };
            axisStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold, padding = pad };
            axisStyle.normal.textColor = new Color(0.75f, 0.75f, 0.85f);
            toggleStyle = new GUIStyle(GUI.skin.toggle) { wordWrap = true };
            gripStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerRight, padding = new RectOffset(0, 1, 0, 1), fontSize = 12 };
            gripStyle.normal.textColor = new Color(0.6f, 0.6f, 0.65f);
            dangerButtonStyle = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
            dangerButtonStyle.normal.textColor = dangerButtonStyle.hover.textColor = new Color(1f, 0.45f, 0.35f);
            // v0.22.0.0: 「説明文表示」。枠の無い文字のボタン。出しているときは白、隠しているときは灰色
            helpOnStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false, padding = new RectOffset(4, 6, 2, 2) };
            helpOnStyle.normal.textColor = new Color(0.95f, 0.95f, 0.95f);
            helpOffStyle = new GUIStyle(helpOnStyle);
            helpOffStyle.normal.textColor = new Color(0.6f, 0.6f, 0.6f);
        }
    }
}
