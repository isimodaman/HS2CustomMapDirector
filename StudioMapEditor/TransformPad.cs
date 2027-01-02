using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using HS2MapEdit;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// 座標操作の UI（v0.5.0.0）。仕様は documents/MapController 座標操作UI 仕様（案）.md。
    ///
    /// **ドラッグを始める1回の押下で「何を動かすか」と「感度」をまとめて決める。**
    ///   パッド（中央）  … 押した向きで要素（矢印3本・面3枚／輪3つ）、中心からの距離で感度。
    ///                     動きは見かけのベクトル（上 = 真上、右下・左下 = 画面の上でその向きに見える床と平行な向き）
    ///   くさび（右）    … 1行1軸。押した横位置で感度（左が細かく、右が大きく）。動きはワールドの軸に沿う
    ///   数値欄（右）    … 常にワールドの値（拡縮だけは物自身の軸の値。ワールドの拡縮は取れない）
    /// オブジェクトの上には、ワールドの3軸の向きを軸の色で重ねて表示する（見るだけ。拡縮のときは物自身の軸）。
    /// 保存は今までどおり親から見た値（EditState 経由）。
    /// </summary>
    internal class TransformPad
    {
        public enum Mode { Move, Rotate, Scale }

        public struct Item
        {
            public EditTarget target;
            public Transform t;
        }

        private enum Part { None, Up, Right, Left, FaceRight, FaceLeft, FaceBottom, WedgeX, WedgeY, WedgeZ }

        public Mode mode = Mode.Move;

        // 寸法（GUI の px。パネル全体の拡縮は GUI.matrix で掛かる）
        // v0.12.0.0: パネルの最小の幅を詰めるため、パッドの絵を 80% で描く（2026-11-03 作者）。間隔も同じ比率で詰めた。
        // v0.12.1.0: モードのアイコンも 80% に（2026-11-04 作者）
        public const float ImageScale = 0.8f;
        private const float PadSize = 168f * ImageScale;
        private const float IconSize = 70f * ImageScale;   // アイコンの素材（MapControler_UI_3mode_icon.png）は 70x69
        public const float RightColumnMargin = 5f;    // 右の操作部とパネルの右端の間（v0.12.1.0、作者 指定）
        private const float IconPadMargin = 16f;   // アイコンとパッドの間（v0.6.7.0 で 40px、v0.6.9.0 で 20px。v0.12.0.0 で 80%）
        private const float RightColumnWidth = 124f;   // 右の操作部の幅（v0.6.13.0 で 150px、v0.12.0.0 で詰めた。中身はこの中で右にそろえる）
        public const float ResetWidth = 96f, ResetHeight = 24f;   // Reset ボタン。v0.13.1.0: 何を戻すかを書くので 64px から広げた
        private const float LetterWidth = 18f;     // 右の操作部の X・Z・Y の文字
        private const float FieldWidth = 90f;      // 右の操作部の数値欄（v0.12.0.0 で 110px から詰めた）
        private const float WedgeHeight = 16f;
        private const float AxisRowGap = 9f;        // 右の操作部の X・Z・Y の行の間（v0.6.10.0 で 4px から +5px。作者 指定）
        private const float PadRightMargin = 12f;   // パッドと右の操作部の間（v0.6.6.0 で 20px、v0.6.9.0 で 0px、v0.6.11.0 で 15px。v0.12.0.0 で 80%）

        // 感度の幅は設定（Plugin.CfgSensMin / CfgSensMax、モードごと）。押した位置 0〜1 で、最小から最大へ指数で変える

        // 軸の色は標準（X 赤、Y 緑、Z 青）。並びは X → Z → Y（作者 の指定）
        public static readonly Color[] AxisColor = { new Color(0.95f, 0.25f, 0.22f), new Color(0.3f, 0.85f, 0.3f), new Color(0.25f, 0.5f, 1f) };
        private static readonly int[] AxisOrder = { 0, 2, 1 };
        private static readonly string[] AxisName = { "X", "Y", "Z" };
        private static readonly Vector3[] WorldAxis = { Vector3.right, Vector3.up, Vector3.forward };

        // パッドの矢印の向き（パッドの上、y が上）。右下・左下は斜め下 30°
        private static readonly Vector2 U2 = new Vector2(0f, 1f);
        private static readonly Vector2 R2 = new Vector2(0.8660254f, -0.5f);
        private static readonly Vector2 L2 = new Vector2(-0.8660254f, -0.5f);

        /// <summary>v0.16.0.0: 効かない要素に掛ける色（薄くする）</summary>
        private static readonly Color LockedTint = new Color(1f, 1f, 1f, 0.25f);

        // ドラッグの状態
        private bool dragging;
        private Part dragPart;
        private float dragSens;
        private Vector2 anchorUnity;   // 押した位置（Unity のスクリーン座標）。v0.22.3.0 からはずれの確かめ（CheckDrift）にだけ使う
        private POINT anchorDesk;      // 同じ位置（デスクトップの座標）。動かす量はこれとの差で測る
        private bool driftLogged;      // v0.22.3.0: ずれのログは1回のドラッグで1回だけ
        private int driftFrames;
        private Vector2 driftLast;
        private List<Item> dragItems = new List<Item>();
        private EditState.Change dragChange;   // 取り消しの単位（押してから離すまで）
        private StudioGroup.Upright dragUpright;   // v0.17.0.0: 回しているフォルダの中のキャラの控え（押したときの向き）

        /// <summary>取り消しの単位に入れるノード。v0.13.0.0: フォルダなら中身も（拡縮・中心だけ動かすで中身に書くため）</summary>
        private static List<KeyValuePair<EditTarget, Transform>> Nodes(IEnumerable<Item> items)
        {
            return StudioGroup.Expand(items.Where(i => i.t != null).Select(i => new KeyValuePair<EditTarget, Transform>(i.target, i.t)));
        }

        /// <summary>
        /// v0.13.0.0: 中心だけ動かす（フォルダの中身をその場に残して、フォルダの原点だけを動かす・回す）。
        /// 選んだものにフォルダがあるときだけ効き、そのあいだフォルダ以外は動かさない。拡縮はしない
        /// </summary>
        public bool originOnly;

        private static OCIFolder FolderOf(Item it) { return StudioGroup.FolderOf(it.target, it.t); }

        /// <summary>v0.16.0.0: 縦軸（ワールドの Y）の回転だけ許すもの（キャラ）。拡縮もしない</summary>
        private static bool YawOnly(Item it) { return it.t != null && EditState.YawOnly(it.target, it.t); }

        /// <summary>v0.16.0.0: 拡縮で大きさが変わるもの（フォルダは中身を拡縮する。v0.17.0.0: キャラの入ったフォルダも。中のキャラは位置だけ動く）</summary>
        private static bool Scalable(Item it) { return it.t != null && !YawOnly(it) && (FolderOf(it) != null || EditState.CanScale(it.target, it.t)); }

        /// <summary>
        /// v0.17.0.0: 回すと中のキャラを傾けないよう書き直すフォルダ。座標原点だけを動かすときは中身をその場に残すので要らない
        /// （Reset は座標原点だけを動かすときもフォルダの向きを戻して中身がついてくるので、reset では要る）
        /// </summary>
        private IEnumerable<OCIFolder> RotatedFolders(List<Item> items, bool reset = false)
        {
            if (mode != Mode.Rotate || group != null || (!reset && OriginOnlyFor(items))) return Enumerable.Empty<OCIFolder>();
            return items.Select(FolderOf).Where(f => f != null);
        }

        /// <summary>
        /// v0.16.0.0: その要素（パッドの矢印・面・輪、くさび、数値欄）を使っても、選んだものが何も動かないか。動かないものは薄く描いて押せなくする。
        /// 回転: キャラだけを選んでいると、縦軸（上の輪・Y のくさび・Y の欄）しか効かない。
        /// 拡縮: 拡縮できるもの（キャラ・ライト・拡縮できないアイテム以外）が無ければ全部
        /// </summary>
        private bool Locked(Part p, List<Item> items)
        {
            if (group != null || items.Count == 0) return false;
            if (mode == Mode.Rotate) return p != Part.Up && p != Part.WedgeY && items.All(YawOnly);
            if (mode == Mode.Scale) return !items.Any(Scalable);
            return false;
        }

        private static Part WedgeOf(int axis) { return axis == 0 ? Part.WedgeX : axis == 1 ? Part.WedgeY : Part.WedgeZ; }

        private bool OriginOnlyFor(List<Item> items) { return originOnly && (group != null || items.Any(it => FolderOf(it) != null)); }

        /// <summary>中心だけ動かすとき、動かさないもの（フォルダ以外）。拡縮のときはフォルダも。studioフォルダのときは物は全部</summary>
        private bool Skip(Item it, bool origin) { return origin && (group != null || FolderOf(it) == null || mode == Mode.Scale); }

        /// <summary>
        /// v0.14.1.0: マップの物の studioフォルダ（MapLayout）を選んでいるとき、その座標系（EditorPanel が毎フレーム置く）。
        /// 選んだ物は全部フォルダの原点を中心に回り、フォルダの軸で拡縮する。数値欄はフォルダの原点・軸・拡縮。
        /// 下の階層の studioフォルダの原点も一緒に動く（座標原点だけを動かすときは、このフォルダの原点だけ）
        /// </summary>
        public MapLayout.Folder group;

        private bool applyOrigin;   // Apply の間、座標原点だけを動かしているか

        private void GroupMove(Vector3 delta)
        {
            if (group == null) return;
            group.pos += delta;
            if (!applyOrigin) foreach (MapLayout.Folder c in MapLayout.DescendantFolders(group.id)) c.pos += delta;
        }

        private void GroupRotate(Quaternion q)
        {
            if (group == null) return;
            if (!applyOrigin)
                foreach (MapLayout.Folder c in MapLayout.DescendantFolders(group.id))
                {
                    c.pos = group.pos + q * (c.pos - group.pos);
                    c.rot = q * c.rot;
                }
            group.rot = q * group.rot;
        }

        /// <summary>
        /// studioフォルダを factor 倍する（フォルダの軸ごと）。物の位置は原点から伸ばし、大きさにも同じ比率を掛ける
        /// （StudioGroup.Scale と同じ計算。マップの物は親の拡縮が子に効くので、選んだ物の一番上だけに書く）
        /// </summary>
        private void GroupScale(List<Item> items, Vector3 factor)
        {
            if (group == null) return;
            Vector3 next = Vector3.Scale(group.scale, factor);
            for (int i = 0; i < 3; i++) if (Mathf.Abs(next[i]) < 1e-3f) return;   // 0 に潰すと戻せない
            Vector3 o = group.pos;
            Quaternion r = group.rot, ri = Quaternion.Inverse(r);
            var set = new HashSet<Transform>(items.Where(it => it.t != null).Select(it => it.t));
            var plan = new List<KeyValuePair<Item, Vector3[]>>();
            foreach (Item it in items)
            {
                Transform t = it.t;
                if (t == null) continue;
                bool nested = false;
                for (Transform a = t.parent; a != null && !nested; a = a.parent) nested = set.Contains(a);
                if (nested) continue;   // 親と一緒に伸びる
                Quaternion q = ri * t.rotation;
                Vector3 k = new Vector3(Stretch(factor, q * Vector3.right), Stretch(factor, q * Vector3.up), Stretch(factor, q * Vector3.forward));
                plan.Add(new KeyValuePair<Item, Vector3[]>(it, new[] { o + r * Vector3.Scale(factor, ri * (t.position - o)), k }));
            }
            foreach (KeyValuePair<Item, Vector3[]> p in plan)
            {
                Item it = p.Key;
                Vector3 w = p.Value[0];
                EditState.SetPosition(it.target, it.t, it.t.parent != null ? it.t.parent.InverseTransformPoint(w) : w);
                if (EditState.CanScale(it.target, it.t)) EditState.SetScale(it.target, it.t, Vector3.Scale(it.t.localScale, p.Value[1]));
            }
            foreach (MapLayout.Folder c in MapLayout.DescendantFolders(group.id))
            {
                Quaternion q = ri * c.rot;
                c.pos = o + r * Vector3.Scale(factor, ri * (c.pos - o));
                c.scale = Vector3.Scale(c.scale, new Vector3(Stretch(factor, q * Vector3.right), Stretch(factor, q * Vector3.up), Stretch(factor, q * Vector3.forward)));
            }
            group.scale = next;
        }

        private static float Stretch(Vector3 factor, Vector3 d) { return Vector3.Scale(factor, d).magnitude; }
        private Part hover;

        // 数値欄の入力中バッファ
        private string focusedField, focusedBuffer;

        // v0.18.1.0: 数値欄の1回の入力（欄に入ってから、ほかの操作が挟まるまで）。
        // 打ちかけでも読めた時点で当てるので、打鍵のたびに基準点を外接箱から計算し直すと、回転・拡縮の中心がずれていった。
        // 入力のあいだは、ドラッグと同じく最初の基準点を物の上の点として控えて使う（anchors）。取り消しの履歴もまとめて1件にする
        private int typingSession;                 // 欄に入るたび・入力が途切れるたびに増やす
        private int typingCmdSession = -1;
        private ICommand typingCmd;                // この入力で最後に積んだ履歴
        private List<Transform> typingItems = new List<Transform>();
        private StudioGroup.Upright typingUpright; // 回しているフォルダの中のキャラの控え（入力を始めたときの向き）
        private bool typingAnchored;               // anchors が数値欄の入力のものか（ドラッグのものでなく）
        private int lastDrawFrame = -999;

        private GUIStyle letterStyle, fieldStyle, headStyle;
        private static GUIStyle resetStyle;

        /// <summary>Reset ボタン（太字・少し大きい。v0.6.13.0、作者 の調整案）。パネルの「表示」の行でも使う</summary>
        public static GUIStyle ResetStyle
        {
            get
            {
                if (resetStyle == null) resetStyle = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 14 };
                return resetStyle;
            }
        }

        public bool Dragging { get { return dragging; } }

        // ==================== 毎フレーム ====================

        // v0.5.1.0: **カーソルの位置ではなく、マウスの移動量で動かす。** 位置の差で測っていたので、
        // カーソルが画面の端に着くとそこで止まった（作者 報告、2026-10-26）。
        // ドラッグ中は毎フレーム「押した位置からの差」を測り、測ったらカーソルを押した位置へ戻す（SetCursorPos）。
        // カーソルは隠し、離すと押した位置に戻る
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

        // v0.5.2.0: ボタンが押されているかは Windows に直接聞く。Input.GetMouseButton は、パネルの上で
        // KKAPI が入力を潰す（Input.ResetInputAxes）と次のフレームでも false になり、押した直後にドラッグが終わった
        private static bool LeftButtonDown { get { return (GetAsyncKeyState(0x01) & 0x8000) != 0; } }

        /// <summary>Plugin.Update から。ドラッグ中の移動と終了を拾う</summary>
        public void Update()
        {
            if (!dragging) return;
            if (!LeftButtonDown) { EndDrag(); return; }
            // v0.22.3.0: 動かす量は Windows のカーソルの位置で測る（戻す先と同じ物差し）。2027-01-02 作者「マウスボタンを押したまま
            // ドラッグを止めても、操作が続くことがある」。v0.22.2.0 までは Unity の Input.mousePosition（フレームの頭の値）で測り、
            // 押した位置を Unity と Windows で別々に読んでいたので、動かしながら押すと2つがずれ、カーソルを戻しても差が 0 にならず、
            // 止めても毎フレームその分だけ動き続けた（カーソルを戻したのが Unity に伝わらないときも同じ）
            POINT cur;
            Vector2 d = GetCursorPos(out cur) ? new Vector2(cur.x - anchorDesk.x, anchorDesk.y - cur.y) : Vector2.zero;   // デスクトップは y が下向き
            if (d.sqrMagnitude > 0f)
            {
                Apply(d);
                SetCursorPos(anchorDesk.x, anchorDesk.y);   // 押した位置へ戻す
                driftFrames = 0;
            }
            else CheckDrift();
            Input.ResetInputAxes();   // スタジオのカメラ等に渡さない
        }

        /// <summary>
        /// v0.22.3.0: 原因の確かめ用。マウスを止めているのに Unity の位置が押した位置からずれたままなら（4フレーム続けて同じずれ）、
        /// v0.22.2.0 までなら動き続けた分としてログに1行出す。動きには使わない
        /// </summary>
        private void CheckDrift()
        {
            if (driftLogged) return;
            Vector2 old = (Vector2)Input.mousePosition - anchorUnity;
            if (old.sqrMagnitude == 0f || old != driftLast) { driftLast = old; driftFrames = 0; return; }
            if (++driftFrames < 3) return;
            driftLogged = true;
            Plugin.Logger.LogInfo($"[SME-DRAG] マウスを止めているのに、Unity の位置が押した位置から ({old.x:F0}, {old.y:F0}) px ずれている。" +
                                  "v0.22.2.0 まではこの分だけ毎フレーム動き続けた（今は動かさない）");
        }

        /// <summary>パネルの OnGUI の先頭（窓の外）で呼ぶ。Update が離したのを取りこぼしたときの保険</summary>
        public void HandleDragEvents()
        {
            if (dragging && Event.current.rawType == EventType.MouseUp && Event.current.button == 0) EndDrag();
        }

        private void EndDrag()
        {
            dragging = false;
            Cursor.visible = true;
            if (dragChange != null) { dragChange.End(); dragChange = null; }
            dragUpright = null;
        }

        // ==================== 描画（窓の中） ====================

        public void Draw(List<Item> items, Item primary, GUIStyle offStyle)
        {
            EnsureStyles();
            // v0.18.1.0: 描かれないフレームがあった（選択が空・パネルを閉じた）なら、欄にフォーカスが残っていても入力は切れたとみなす
            if (Time.frameCount - lastDrawFrame > 1) focusedField = null;
            lastDrawFrame = Time.frameCount;
            GUILayout.BeginHorizontal();

            // 左: モード
            GUILayout.BeginVertical(GUILayout.Width(IconSize));
            ModeButton(Mode.Move, "icon_move", UiText.L("移動"));   // v0.21.0.0: 画面の文字は UiText で訳す
            ModeButton(Mode.Rotate, "icon_rotate", UiText.L("回転"));
            ModeButton(Mode.Scale, "icon_scale", UiText.L("拡縮"));
            GUILayout.EndVertical();
            GUILayout.Space(IconPadMargin);

            // 中央: パッド。v0.6.8.0: 絵は等倍で描く（v0.12.0.0 から ImageScale 倍）。
            // 枠は3つのモードの絵の最大で取り、モードを切り替えても右の操作部が動かないようにする
            Vector2 area = PadArea();
            Rect pr = GUILayoutUtility.GetRect(area.x, area.y, GUILayout.Width(area.x), GUILayout.Height(area.y));
            DrawPad(pr, items);
            GUILayout.Space(PadRightMargin);   // v0.6.6.0: パッドと右の操作部の間（作者 指定で +20px）

            // 右: 数値欄とくさび。v0.6.13.0: パネルの右端にそろえる。Reset は見出しの横から一番下の右端へ（作者 の調整案）
            GUILayout.FlexibleSpace();
            GUILayout.BeginVertical(GUILayout.Width(RightColumnWidth));
            GUILayout.Label(mode == Mode.Scale ? (FolderOf(primary) != null || group != null ? UiText.L("拡縮（フォルダの軸）") : UiText.L("拡縮（物の軸）")) : UiText.L("絶対座標"), headStyle);
            EditFlags flag = mode == Mode.Move ? EditFlags.Position : mode == Mode.Rotate ? EditFlags.Rotation : EditFlags.Scale;
            bool any = items.Any(it => { NodeEdit ne = EditState.Get(it.target, it.t); return ne != null && (ne.flags & flag) != 0; })
                    || (mode == Mode.Scale && items.Any(it => StudioGroup.IsScaled(FolderOf(it))))
                    || (group != null && (originOnly ? mode != Mode.Scale : mode == Mode.Scale && (group.scale - Vector3.one).sqrMagnitude > 1e-10f));

            Vector3 v = Value(primary);
            foreach (int axis in AxisOrder)
            {
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                Color c = GUI.color;
                GUI.color = AxisColor[axis];
                GUILayout.Label(AxisName[axis], letterStyle, GUILayout.Width(LetterWidth));
                GUI.color = c;
                float typed;
                bool wasEnabled = GUI.enabled;
                GUI.enabled = wasEnabled && !Locked(WedgeOf(axis), items);   // v0.16.0.0: キャラの横軸の回転・拡縮の欄は打てない
                if (FloatField($"{mode}{axis}", v[axis], out typed))
                {
                    BeginTypingStep(items);   // v0.18.1.0: 入力のあいだは基準点とキャラの向きの控えを最初のまま使う
                    EditState.Change ch = EditState.Begin(Nodes(items));
                    SetValue(items, primary, axis, typed);
                    StudioGroup.ApplyUpright(typingUpright);   // v0.17.0.0: 中のキャラを傾けない
                    ICommand cmd = ch.End();
                    if (cmd != null)
                    {
                        // v0.18.1.0: 同じ入力で続けて積んだものは1件にまとめる（Z 1回で入力の前に戻る）
                        if (typingCmd != null && typingCmdSession == typingSession) cmd = EditState.Coalesce(typingCmd, cmd);
                        typingCmd = cmd;
                        typingCmdSession = typingSession;
                    }
                }
                GUI.enabled = wasEnabled;
                GUILayout.EndHorizontal();
                // v0.6.11.0: くさびは上の行（文字＋数値欄）と同じ幅・同じ左端にそろえる（作者 指定）
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                float ww = LetterWidth + Mathf.Max(letterStyle.margin.right, fieldStyle.margin.left) + FieldWidth;
                Rect wr = GUILayoutUtility.GetRect(ww, WedgeHeight, GUILayout.Width(ww), GUILayout.Height(WedgeHeight));
                GUILayout.EndHorizontal();
                DrawWedge(wr, axis, items);
                GUILayout.Space(AxisRowGap);
            }
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            GUI.enabled = any;
            // v0.13.1.0: 何を戻すかをボタンに書く（今のモードの値だけを戻す。2026-11-06 作者）
            string resetLabel = mode == Mode.Move ? UiText.L("位置 Reset") : mode == Mode.Rotate ? UiText.L("回転 Reset") : UiText.L("拡縮 Reset");
            if (GUILayout.Button(resetLabel, ResetStyle, GUILayout.Width(ResetWidth), GUILayout.Height(ResetHeight)))
            {
                EditState.Change ch = EditState.Begin(Nodes(items));
                // v0.17.0.0: フォルダの向きを戻しても中のキャラは傾けない。キャラ自身も選んでいれば、キャラは自分の元の向きに戻す
                StudioGroup.Upright up = StudioGroup.KeepUpright(RotatedFolders(items, true), new HashSet<Transform>(items.Select(it => it.t)));
                if (group != null) ResetGroup(items, flag);
                else
                    foreach (Item it in items.ToList())
                    {
                        OCIFolder f = FolderOf(it);
                        if (f != null && mode == Mode.Scale) StudioGroup.ResetScale(f);   // v0.13.0.0: フォルダの拡縮を 1 に（中身も戻る）
                        else EditState.Reset(it.target, it.t, flag);
                    }
                StudioGroup.ApplyUpright(up);
                ch.End();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(RightColumnMargin);
            GUILayout.EndHorizontal();

            if (mode == Mode.Scale && EditorPanel.HelpShown)   // v0.22.0.0: 説明文
                GUILayout.Label(UiText.L("面は2軸を同じ比率で拡縮。非対称に変えるときは右の欄とくさびで"), offStyle);
        }

        /// <summary>
        /// v0.14.1.0: studioフォルダの Reset。拡縮は 1 に（中身も戻る）。移動・回転は物を元に戻し、原点を中身の足元の中央に
        /// （回転なら軸もワールドに）。座標原点だけを動かしているときは、原点だけを戻す
        /// </summary>
        private void ResetGroup(List<Item> items, EditFlags flag)
        {
            MapTarget map = items.Select(it => it.target).OfType<MapTarget>().FirstOrDefault() ?? EditState.CurrentMap();
            if (mode == Mode.Scale)
            {
                if (originOnly) return;
                Vector3 cur = group.scale;
                applyOrigin = false;
                GroupScale(items, new Vector3(1f / cur.x, 1f / cur.y, 1f / cur.z));
                group.scale = Vector3.one;
                return;
            }
            if (!originOnly) foreach (Item it in items.ToList()) EditState.Reset(it.target, it.t, flag);
            MapLayout.ResetOrigin(map, group.id, mode == Mode.Rotate);
        }

        private void ModeButton(Mode m, string icon, string tip)
        {
            Texture2D tex = UiAssets.Get(icon);
            bool click;
            if (tex != null)
            {
                // v0.6.8.0: 絵を枠に直接描き、その上に透明なボタンを重ねる（ボタンの中身として描かせると縮められることがある）。
                // v0.12.1.0 から ImageScale 倍
                float w = Mathf.Round(tex.width * ImageScale), h = Mathf.Round(tex.height * ImageScale);
                Rect r = GUILayoutUtility.GetRect(w, h, GUILayout.Width(w), GUILayout.Height(h));
                Color c = GUI.color;
                GUI.color = mode == m ? Color.white : new Color(1f, 1f, 1f, 0.45f);
                GUI.DrawTexture(r, tex, ScaleMode.StretchToFill);
                GUI.color = c;
                click = GUI.Button(r, new GUIContent("", tip), GUIStyle.none);
            }
            else click = GUILayout.Button(tip, GUILayout.Width(IconSize), GUILayout.Height(IconSize));
            if (click) mode = m;
            GUILayout.Space(4);
        }

        private string ModeName { get { return mode == Mode.Move ? "move" : mode == Mode.Rotate ? "rotate" : "scale"; } }

        private void DrawPad(Rect r, List<Item> items)
        {
            string m = ModeName;
            Texture2D any = UiAssets.Get($"pad_{m}_up");
            if (any == null) { GUI.Box(r, UiText.L("（絵が無い）")); return; }
            // ImageScale 倍。枠（3つのモードの最大）の中央に置く。位置は px 単位にそろえる
            float iw = Mathf.Round(any.width * ImageScale), ih = Mathf.Round(any.height * ImageScale);
            var img = new Rect(Mathf.Round(r.x + (r.width - iw) / 2f), Mathf.Round(r.y + (r.height - ih) / 2f), iw, ih);
            Vector2 center = new Vector2(img.x, img.y) + UiAssets.PadCenter(m) * (iw / any.width);
            float radius = Mathf.Max(img.width, img.height) * 0.5f;

            Event e = Event.current;
            if (e.type == EventType.Repaint || e.type == EventType.MouseMove)
            {
                hover = !dragging && r.Contains(e.mousePosition) ? PartAt(e.mousePosition, center) : (dragging ? hover : Part.None);
                if (!dragging && Locked(hover, items)) hover = Part.None;
            }

            foreach (Part p in PadParts())
            {
                Texture2D tex = UiAssets.Get($"pad_{m}_{PartName(p)}");
                if (tex == null) continue;
                Color c = GUI.color;
                bool active = (dragging && dragPart == p) || (!dragging && hover == p);
                bool locked = Locked(p, items);   // v0.16.0.0: 効かない要素は薄く
                Texture2D mask = UiAssets.Get($"pad_{m}_{PartName(p)}_mask");
                if (mask != null)
                {
                    // 色付きの素材（拡縮）: 色はそのまま。強調は白い形に黄色を薄く重ねる
                    GUI.color = locked ? LockedTint : Color.white;
                    GUI.DrawTexture(img, tex);
                    if (active && !locked) { GUI.color = new Color(1f, 0.92f, 0.35f, 0.5f); GUI.DrawTexture(img, mask); }
                }
                else
                {
                    GUI.color = locked ? PartColor(p, false) * LockedTint : PartColor(p, active);
                    GUI.DrawTexture(img, tex);
                }
                GUI.color = c;
            }

            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition) && items.Count > 0)
            {
                Part p = PartAt(e.mousePosition, center);
                if (p != Part.None && !Locked(p, items))
                {
                    float dist = Mathf.Clamp01((e.mousePosition - center).magnitude / radius);
                    BeginDrag(p, dist, items);
                    e.Use();
                }
            }
        }

        /// <summary>パッドの枠の大きさ（3つのモードの絵の最大、ImageScale 倍）</summary>
        private static Vector2 PadArea()
        {
            float w = PadSize, h = PadSize;
            bool any = false;
            foreach (string m in new[] { "move", "rotate", "scale" })
            {
                Texture2D t = UiAssets.Get($"pad_{m}_up");
                if (t == null) continue;
                if (!any) { w = h = 0f; any = true; }
                w = Mathf.Max(w, Mathf.Round(t.width * ImageScale));
                h = Mathf.Max(h, Mathf.Round(t.height * ImageScale));
            }
            return new Vector2(w, h);
        }

        private IEnumerable<Part> PadParts()
        {
            if (mode == Mode.Rotate) return new[] { Part.Up, Part.Right, Part.Left };
            return new[] { Part.FaceLeft, Part.FaceRight, Part.FaceBottom, Part.Up, Part.Right, Part.Left };
        }

        private static string PartName(Part p)
        {
            switch (p)
            {
                case Part.Up: return "up";
                case Part.Right: return "right";
                case Part.Left: return "left";
                case Part.FaceLeft: return "face_left";
                case Part.FaceRight: return "face_right";
                default: return "face_bottom";
            }
        }

        private static Color PartColor(Part p, bool active)
        {
            if (active) return new Color(1f, 0.92f, 0.35f);
            switch (p)
            {
                case Part.FaceLeft: return new Color(0.62f, 0.62f, 0.95f);
                case Part.FaceRight: return new Color(0.98f, 0.76f, 0.52f);
                case Part.FaceBottom: return new Color(0.66f, 0.95f, 0.52f);
                default: return new Color(0.95f, 0.95f, 0.95f);
            }
        }

        /// <summary>押した位置の向きで要素を決める（移動・拡縮は 60° ずつ6つ、回転は 120° ずつ3つ）</summary>
        private Part PartAt(Vector2 mouse, Vector2 center)
        {
            Vector2 v = mouse - center;
            if (v.magnitude < 3f) return Part.None;
            float ang = Mathf.Atan2(-v.y, v.x) * Mathf.Rad2Deg;   // GUI の y は下向き
            var sectors = mode == Mode.Rotate
                ? new[] { new KeyValuePair<Part, float>(Part.Up, 90f), new KeyValuePair<Part, float>(Part.Right, -30f), new KeyValuePair<Part, float>(Part.Left, -150f) }
                : new[]
                {
                    new KeyValuePair<Part, float>(Part.Up, 90f), new KeyValuePair<Part, float>(Part.FaceRight, 30f),
                    new KeyValuePair<Part, float>(Part.Right, -30f), new KeyValuePair<Part, float>(Part.FaceBottom, -90f),
                    new KeyValuePair<Part, float>(Part.Left, -150f), new KeyValuePair<Part, float>(Part.FaceLeft, 150f)
                };
            return sectors.OrderBy(s => Mathf.Abs(Mathf.DeltaAngle(ang, s.Value))).First().Key;
        }

        private void DrawWedge(Rect r, int axis, List<Item> items)
        {
            Part p = WedgeOf(axis);
            Event e = Event.current;
            bool locked = Locked(p, items);   // v0.16.0.0
            bool active = !locked && ((dragging && dragPart == p) || (!dragging && r.Contains(e.mousePosition)));
            Texture2D tex = UiAssets.Get("wedge");
            Color c = GUI.color;
            GUI.color = locked ? AxisColor[axis] * LockedTint : active ? Color.Lerp(AxisColor[axis], Color.white, 0.45f) : AxisColor[axis];
            if (tex != null) GUI.DrawTexture(r, tex); else GUI.Box(r, "");
            GUI.color = c;

            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition) && items.Count > 0 && !locked)
            {
                BeginDrag(p, Mathf.Clamp01((e.mousePosition.x - r.x) / r.width), items);
                e.Use();
            }
        }

        private void BeginDrag(Part p, float pos01, List<Item> items)
        {
            int mi = (int)mode;
            float lo = Mathf.Max(1e-7f, Plugin.CfgSensMin[mi].Value), hi = Mathf.Max(lo, Plugin.CfgSensMax[mi].Value);
            dragSens = lo * Mathf.Pow(hi / lo, pos01);
            dragPart = p;
            dragItems = items.ToList();
            dragChange = EditState.Begin(Nodes(dragItems));
            dragUpright = StudioGroup.KeepUpright(RotatedFolders(dragItems));   // v0.17.0.0: 押したときの向きから毎フレーム書き直す
            anchors.Clear();
            typingAnchored = false;   // v0.18.1.0: ここからの anchors はドラッグのもの
            typingSession++;          // ドラッグを挟んだら数値欄の入力は別の回
            foreach (Item it in dragItems) if (it.t != null) anchors[it.t] = it.t.InverseTransformPoint(BasePoint(it));
            dragging = true;
            anchorUnity = Input.mousePosition;
            GetCursorPos(out anchorDesk);
            driftLogged = false; driftFrames = 0; driftLast = Vector2.zero;
            Cursor.visible = false;
            focusedField = null;
            GUIUtility.keyboardControl = 0;
        }

        // ==================== 動かす ====================

        /// <summary>d はスクリーンの px（x 右、y 上）</summary>
        private void Apply(Vector2 d)
        {
            bool origin = OriginOnlyFor(dragItems);
            if (origin && mode == Mode.Scale) return;   // 座標原点だけを動かすあいだは拡縮しない
            StudioGroup.Kept kept = origin && mode != Mode.Scale ? StudioGroup.KeepChildren(dragItems.Select(FolderOf).Where(f => f != null)) : null;
            List<Item> all = dragItems;
            dragItems = dragItems.Where(it => !Skip(it, origin)).ToList();
            applyOrigin = origin;
            try { ApplyDrag(d); }
            finally { dragItems = all; applyOrigin = false; }
            StudioGroup.RestoreChildren(kept);
            StudioGroup.ApplyUpright(dragUpright);   // v0.17.0.0: 中のキャラを傾けない
        }

        private void ApplyDrag(Vector2 d)
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            // 見かけのベクトル: パッドの矢印と、画面の上で同じ向きに動く向き（ApparentAxes）
            Vector3 right, toward;
            if (dragItems.Count == 0 && group == null) return;
            bool hasMain = dragItems.Count > 0 && dragItems[dragItems.Count - 1].t != null;
            Item main = hasMain ? dragItems[dragItems.Count - 1] : default(Item);   // 主の選択（最後）
            // v0.21.1.0: 向きは**基準点**（軸を描く点・回転の中心と同じ）で求める。v0.21.0.0 までは Transform の原点で、
            // 原点がマップの原点にあるマップの物は別の場所の向き（原点がカメラの後ろならカメラの右と手前）で動いた（2027-01-01 作者）
            Vector3 pv = group != null ? group.pos : hasMain ? Pivot(main) : cam.transform.position + cam.transform.forward;
            ApparentAxes(cam, pv, out right, out toward);

            if (dragPart == Part.WedgeX || dragPart == Part.WedgeY || dragPart == Part.WedgeZ)
            {
                int axis = dragPart == Part.WedgeX ? 0 : dragPart == Part.WedgeY ? 1 : 2;
                float amount = d.x * dragSens;   // くさびは横の動き
                if (group != null && mode == Mode.Scale)
                {
                    Vector3 gf = Vector3.one;
                    gf[axis] = 1f + amount;
                    GroupScale(dragItems, gf);
                    return;
                }
                foreach (Item it in dragItems)
                {
                    if (it.t == null) continue;
                    if (mode == Mode.Move) MoveWorld(it, WorldAxis[axis] * amount);
                    else if (mode == Mode.Rotate) { if (axis == 1 || !YawOnly(it)) RotateWorld(it, WorldAxis[axis], amount); }   // v0.16.0.0: キャラは Y だけ
                    else ScaleLocal(it, axis, 1f + amount);
                }
                if (mode == Mode.Move) GroupMove(WorldAxis[axis] * amount);
                else if (mode == Mode.Rotate) GroupRotate(Quaternion.AngleAxis(amount, WorldAxis[axis]));
                return;
            }

            Vector2 a2, b2;
            Vector3 a3, b3;
            bool face = PartAxes(dragPart, right, toward, out a2, out b2, out a3, out b3);

            if (mode == Mode.Rotate)
            {
                // 輪: 矢印の向きと直交する方向の動きで回す（上の輪なら横の動き）
                Vector2 perp = new Vector2(a2.y, -a2.x);
                float deg = Vector2.Dot(d, perp) * dragSens;
                // v0.16.0.0: キャラは上の輪（縦軸）だけ
                foreach (Item it in dragItems)
                    if (it.t != null && !EditState.IsFKBone(it.target, it.t) && (dragPart == Part.Up || !YawOnly(it))) RotateWorld(it, a3, deg);
                GroupRotate(Quaternion.AngleAxis(deg, a3));
                return;
            }

            // v0.21.1.0: 床の面の移動は、マウスの動きを床へ映した向き（画面の上でマウスと同じ向きに動く）
            if (mode == Mode.Move && dragPart == Part.FaceBottom)
            {
                Vector3 fd = FloorDelta(cam, pv, d);
                foreach (Item it in dragItems) if (it.t != null) MoveWorld(it, fd);
                GroupMove(fd);
                return;
            }

            float s, t;
            if (face) Solve(d, a2, b2, out s, out t);
            else { s = Vector2.Dot(d, a2); t = 0f; }
            s *= dragSens;
            t *= dragSens;

            if (mode == Mode.Move)
            {
                Vector3 delta = a3 * s + (face ? b3 * t : Vector3.zero);
                foreach (Item it in dragItems) if (it.t != null) MoveWorld(it, delta);
                GroupMove(delta);
                return;
            }

            // 拡縮（v0.6.4.0）: パッドの位置で物のローカル軸が決まる（上 = Y、右下 = X、左下 = Z、面はその2軸）。
            // 面は2軸を同じ値で増減する（面の外側へ引くと拡大）。非対称な拡縮は右の数値欄とくさびで（作者、2026-10-26）
            int ax, bx;
            LocalAxesOf(dragPart, out ax, out bx);
            float scaleAmount = face ? Vector2.Dot(d, (a2 + b2).normalized) * dragSens : s;
            if (group != null)
            {
                Vector3 gf = Vector3.one;
                gf[ax] = 1f + scaleAmount;
                if (bx >= 0) gf[bx] = 1f + scaleAmount;
                GroupScale(dragItems, gf);
                return;
            }
            foreach (Item it in dragItems)
            {
                if (it.t == null) continue;
                ScaleLocal(it, ax, 1f + scaleAmount);
                if (bx >= 0) ScaleLocal(it, bx, 1f + scaleAmount);
            }
        }

        /// <summary>
        /// 拡縮モードで、パッドの要素が受け持つ物のローカル軸（0=X 1=Y 2=Z）。矢印なら b は -1。
        /// v0.6.5.0: 拡縮用の絵（MapControler_UI_scale.png）の表記どおり。上 = Y、左下 = X、右下 = Z、
        /// 左上の面 = XY、右上の面 = YZ、下の面 = XZ（v0.6.4.0 は X と Z が逆だった）
        /// </summary>
        private static void LocalAxesOf(Part p, out int a, out int b)
        {
            b = -1;
            switch (p)
            {
                case Part.Up: a = 1; break;                 // Y
                case Part.Left: a = 0; break;               // X
                case Part.Right: a = 2; break;              // Z
                case Part.FaceLeft: a = 0; b = 1; break;    // XY
                case Part.FaceRight: a = 1; b = 2; break;   // YZ
                default: a = 0; b = 2; break;               // XZ
            }
        }

        /// <summary>要素の矢印（面なら2本）の、パッド上の向きと 3D の向き。面なら true</summary>
        private static bool PartAxes(Part p, Vector3 right, Vector3 toward, out Vector2 a2, out Vector2 b2, out Vector3 a3, out Vector3 b3)
        {
            b2 = Vector2.zero; b3 = Vector3.zero;
            switch (p)
            {
                case Part.Up: a2 = U2; a3 = Vector3.up; return false;
                case Part.Right: a2 = R2; a3 = right; return false;
                case Part.Left: a2 = L2; a3 = toward; return false;
                case Part.FaceRight: a2 = U2; a3 = Vector3.up; b2 = R2; b3 = right; return true;
                case Part.FaceLeft: a2 = U2; a3 = Vector3.up; b2 = L2; b3 = toward; return true;
                default: a2 = R2; a3 = right; b2 = L2; b3 = toward; return true;
            }
        }

        private const float FloorProbePx = 60f;      // 床へ映すときに試す画面上の長さ（ApparentAxes の OnPlane と同じ）
        private const float FloorMaxStretch = 8f;    // 奥行きの伸ばしの上限。真横に近い角度で1px が何 m にもならないように

        /// <summary>
        /// v0.21.1.0: 床の面のドラッグの移動量（ワールド）。d はマウスの動き（px、x 右・y 上）。
        /// 基準点の画面上の位置から d の向きへ少しずらした点を、基準点の高さの水平面へ映し、その向きへ動かす。
        /// 画面の上で、物はマウスと同じ向きに動く。
        /// 速さは感度の設定（1px あたり m）をそのまま横の動きに当て、奥行きは遠近で縮んで見える分だけ伸ばす
        /// （画面の上ではどの向きにも同じ速さに見える。上限 FloorMaxStretch 倍）。
        /// v0.21.0.0 までは、パッドの2本の矢印の向き（ApparentAxes）に分けて同じ長さずつ動かしていた。
        /// 物が画面の端にあると、遠近で2本の見かけの長さが違い、斜めにずれた。
        /// 床に映せない（床をほぼ真横から見ている・基準点がカメラの後ろ）ときは、カメラの右と前へ動かす（CMD のパッドと同じ）
        /// </summary>
        private Vector3 FloorDelta(Camera cam, Vector3 pivot, Vector2 d)
        {
            float len = d.magnitude;
            if (len < 1e-6f) return Vector3.zero;
            Vector2 dn = d / len;
            Vector3 sp = cam.WorldToScreenPoint(pivot);
            if (sp.z > 0f && !cam.orthographic)
            {
                float mpp = 2f * sp.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;   // 基準点の奥行きでの 1px あたりの m
                Ray ray = cam.ScreenPointToRay(new Vector3(sp.x + dn.x * FloorProbePx, sp.y + dn.y * FloorProbePx, 0f));
                float enter;
                if (mpp > 1e-7f && new Plane(Vector3.up, pivot).Raycast(ray, out enter))
                {
                    Vector3 w = ray.GetPoint(enter) - pivot;
                    w.y = 0f;
                    float stretch = w.magnitude / (FloorProbePx * mpp);   // 横の動きなら 1、奥行きは 1 より大きい
                    if (stretch > 1e-3f) return w.normalized * (len * dragSens * Mathf.Min(stretch, FloorMaxStretch));
                }
            }
            Vector3 r = Flat(cam.transform.right, cam.transform.up);
            Vector3 f = Flat(cam.transform.forward, cam.transform.up);   // 真下を見ているときは画面の上を前に
            return (r * dn.x + f * dn.y) * (len * dragSens);
        }

        /// <summary>d = s * a + t * b を解く（面のドラッグをパッドの2本の矢印の向きに分ける）</summary>
        private static void Solve(Vector2 d, Vector2 a, Vector2 b, out float s, out float t)
        {
            float det = a.x * b.y - a.y * b.x;
            if (Mathf.Abs(det) < 1e-6f) { s = Vector2.Dot(d, a); t = 0f; return; }
            s = (d.x * b.y - d.y * b.x) / det;
            t = (a.x * d.y - a.y * d.x) / det;
        }

        /// <summary>
        /// v0.6.3.0: パッドの右下・左下の矢印に対応する 3D の向き。**画面の上で、パッドの矢印と同じ向きに動く、床と平行な向き。**
        /// 物の画面上の位置からパッドの矢印の向きに少しずらした点を取り、そこから物の高さの水平面へ視線を飛ばして、
        /// 当たった点への向きを使う。v0.6.2.0 までは「カメラから見て右・手前」で、右下に引いても画面では真横に動いた
        /// （作者: 見かけの動く方向とパッドの操作方向を同期させてほしい、2026-10-26）。
        /// 水平面に当たらない（物とほぼ同じ高さから真横に見ている等）ときは、カメラから見て右・手前に戻す。
        /// 上の矢印は真上のまま（画面でも上に見える）。回転の輪の軸・拡縮で選ぶ物の軸も、この向きを使う
        /// </summary>
        private static void ApparentAxes(Camera cam, Vector3 pivot, out Vector3 right, out Vector3 toward)
        {
            Vector3 fr = Flat(cam.transform.right, cam.transform.up);
            Vector3 ft = Flat(-cam.transform.forward, -cam.transform.up);
            Vector3 sp = cam.WorldToScreenPoint(pivot);
            var plane = new Plane(Vector3.up, pivot);
            right = sp.z > 0f ? OnPlane(cam, plane, pivot, sp, R2) : Vector3.zero;
            toward = sp.z > 0f ? OnPlane(cam, plane, pivot, sp, L2) : Vector3.zero;
            if (right == Vector3.zero || toward == Vector3.zero) { right = fr; toward = ft; }
        }

        private static Vector3 OnPlane(Camera cam, Plane plane, Vector3 pivot, Vector3 sp, Vector2 dir2)
        {
            Vector3 target = new Vector3(sp.x + dir2.x * 60f, sp.y + dir2.y * 60f, 0f);
            Ray ray = cam.ScreenPointToRay(target);
            float t;
            if (!plane.Raycast(ray, out t)) return Vector3.zero;
            Vector3 d = ray.GetPoint(t) - pivot;
            d.y = 0f;
            return d.sqrMagnitude < 1e-10f ? Vector3.zero : d.normalized;
        }

        /// <summary>床と平行にした向き。真上や真下から見ていて潰れるときは fallback を使う</summary>
        private static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            Vector3 f = new Vector3(v.x, 0f, v.z);
            if (f.sqrMagnitude < 1e-4f) f = new Vector3(fallback.x, 0f, fallback.z);
            return f.sqrMagnitude < 1e-8f ? Vector3.right : f.normalized;
        }

        private static void MoveWorld(Item it, Vector3 delta)
        {
            Vector3 w = it.t.position + delta;
            EditState.SetPosition(it.target, it.t, it.t.parent != null ? it.t.parent.InverseTransformPoint(w) : w);
        }

        // **基準点（回転・拡縮の中心、移動の数値欄の座標、軸の表示の位置）。**
        // v0.15.1.0: 物の底面の中央に変えた（2026-11-19 作者。バニラのスタジオに揃える）。バニラのアイテムは原点が底面にあり、
        // 回転・拡縮はそこを中心にする。床や台に置く物が大半なので、拡縮しても接地面が動かないのが一番いい。
        //   マップの物・アイテム形式のマップの中の物 … 形の外接箱（ワールド）の下の面の中央。studioフォルダの原点の初期値と同じ求め方。
        //     マップの中の物は Transform の原点がマップの原点にあって形だけ離れた所にある作りが多いので、原点は使えない。
        //     外接箱は物の軸でなくワールドで取る（Blender から来た物は Transform に X -90° が入っていて、物の軸の「下」が底でないことがある）
        //   スタジオのアイテム・ライト（本体） … Transform の原点（バニラの基準点そのもの）
        //   フォルダ … フォルダの原点（v0.13.0.0 から）
        // v0.6.7.0〜v0.15.0.0 は、マップの物もスタジオの本体も外接箱の中心だった。
        // ドラッグ中は押した時点の基準点を物の上の点として控え（anchors）、外接箱の揺れで基準点がずれないようにする
        private readonly Dictionary<Transform, Vector3> anchors = new Dictionary<Transform, Vector3>();

        /// <summary>物の基準点（ワールド）。形が無ければ Transform の位置</summary>
        public static Vector3 BasePoint(Item it)
        {
            if (it.t == null) return Vector3.zero;
            // スタジオの本体とフォルダは Transform の原点（フォルダの中身は全部この一点とフォルダの軸で揃って回る・拡縮する）
            if (it.target is StudioTarget || FolderOf(it) != null) return it.t.position;
            bool any = false;
            Bounds b = new Bounds(it.t.position, Vector3.zero);
            foreach (Renderer r in it.t.GetComponentsInChildren<Renderer>(false))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (it.target != null && !it.target.Contains(r.transform)) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any ? new Vector3(b.center.x, b.min.y, b.center.z) : it.t.position;
        }

        /// <summary>
        /// 回転・拡縮の中心（ワールド）。ドラッグ中は押した時点の基準点（物に固定した点）。
        /// v0.18.1.0: 数値欄の入力中も、入力を始めた時点の基準点（BeginTypingStep が控える）
        /// </summary>
        private Vector3 Pivot(Item it)
        {
            if (group != null) return group.pos;   // v0.14.1.0: studioフォルダの原点を中心に
            Vector3 lc;
            if ((dragging || (typingAnchored && focusedField != null)) && anchors.TryGetValue(it.t, out lc)) return it.t.TransformPoint(lc);
            return BasePoint(it);
        }

        /// <summary>
        /// v0.18.1.0: 数値欄の値を当てる直前。同じ入力の続き（前に積んだ件がまだ履歴の一番上で、選択も同じ）なら控えをそのまま使い、
        /// そうでなければ新しい入力として、今の基準点を物の上の点として控え直す（キャラの向きの控えも）
        /// </summary>
        private void BeginTypingStep(List<Item> items)
        {
            List<Transform> ts = items.Where(it => it.t != null).Select(it => it.t).ToList();
            bool continuing = typingAnchored && typingCmd != null && typingCmdSession == typingSession
                              && EditState.IsLatest(typingCmd) && ts.Count == typingItems.Count && ts.All(typingItems.Contains);
            if (continuing) return;
            typingSession++;
            typingCmd = null;
            typingItems = ts;
            anchors.Clear();
            foreach (Item it in items) if (it.t != null) anchors[it.t] = it.t.InverseTransformPoint(BasePoint(it));
            typingAnchored = true;
            typingUpright = StudioGroup.KeepUpright(RotatedFolders(items));
        }

        /// <summary>回転・拡縮のあと、中心が元のワールドの位置に来るよう Transform を動かす</summary>
        private static void KeepPivot(Item it, Vector3 pivotWorld, Vector3 pivotLocal)
        {
            Vector3 d = pivotWorld - it.t.TransformPoint(pivotLocal);
            if (d.sqrMagnitude > 1e-12f) MoveWorld(it, d);
        }

        private void RotateWorld(Item it, Vector3 axis, float deg)
        {
            RotateWorldBy(it, Quaternion.AngleAxis(deg, axis));
        }

        private void RotateWorldBy(Item it, Quaternion q)
        {
            Vector3 pw = Pivot(it), pl = it.t.InverseTransformPoint(pw);
            Quaternion w = q * it.t.rotation;
            EditState.SetRotation(it.target, it.t, it.t.parent != null ? Quaternion.Inverse(it.t.parent.rotation) * w : w);
            KeepPivot(it, pw, pl);
        }

        private void ScaleLocal(Item it, int axis, float factor)
        {
            if (axis < 0 || YawOnly(it)) return;   // v0.16.0.0: キャラは拡縮しない
            OCIFolder folder = FolderOf(it);
            if (folder != null)
            {
                // v0.13.0.0: フォルダは中身をフォルダの原点から、フォルダの軸で拡縮する
                Vector3 f = Vector3.one;
                f[axis] = factor;
                StudioGroup.Scale(folder, f);
                return;
            }
            if (!EditState.CanScale(it.target, it.t)) return;   // v0.10.0.0: ライトなどは拡縮しない
            Vector3 v = it.t.localScale;
            float nv = v[axis] * factor;
            if (Mathf.Abs(nv) < 1e-4f) return;   // 0 に潰すと戻せない
            v[axis] = nv;
            SetScaleKeepPivot(it, v);
        }

        private void SetScaleKeepPivot(Item it, Vector3 scale)
        {
            Vector3 pw = Pivot(it), pl = it.t.InverseTransformPoint(pw);
            EditState.SetScale(it.target, it.t, scale);
            KeepPivot(it, pw, pl);
        }

        // ==================== 数値欄 ====================

        /// <summary>表示する値。移動は基準点（v0.15.1.0 から底面の中央）のワールド座標、回転はワールドの角度、拡縮は物自身の軸</summary>
        private Vector3 Value(Item it)
        {
            if (group != null) return mode == Mode.Move ? group.pos : mode == Mode.Rotate ? group.rot.eulerAngles : group.scale;   // v0.14.1.0
            if (it.t == null) return Vector3.zero;
            if (mode == Mode.Scale && FolderOf(it) != null) return StudioGroup.GetScale(FolderOf(it));   // v0.13.0.0: SME が覚えているフォルダの拡縮
            return mode == Mode.Move ? BasePoint(it) : mode == Mode.Rotate ? it.t.eulerAngles : it.t.localScale;
        }

        /// <summary>主の選択の値を typed にし、ほかの選択にも同じだけ足す（拡縮は比率で掛ける）</summary>
        private void SetValue(List<Item> items, Item primary, int axis, float typed)
        {
            Transform p = primary.t;
            if (p == null && group == null) return;
            // v0.18.1.0: 拡縮で 0 に近い値は当てない（ドラッグの ScaleLocal と同じ）。打ちかけの「0.5」の「0」で物が潰れ、
            // 潰れた形からは元の底面が分からないので、続く値は Transform の原点から伸びて基準点がずれていた（2026-11-29 作者 報告）
            if (mode == Mode.Scale && Mathf.Abs(typed) < 1e-4f) return;
            // v0.13.0.0: 中心だけ動かすときは、フォルダの中身をその場に残す
            bool origin = OriginOnlyFor(items);
            if (origin && mode == Mode.Scale) return;
            StudioGroup.Kept kept = origin ? StudioGroup.KeepChildren(items.Select(FolderOf).Where(f => f != null)) : null;
            items = items.Where(it => !Skip(it, origin)).ToList();
            applyOrigin = origin;
            try
            {
                if (group != null) SetGroupValue(items, axis, typed);
                else if (items.Count > 0) SetValueOf(items, primary, axis, typed);
            }
            finally { applyOrigin = false; }
            StudioGroup.RestoreChildren(kept);
        }

        /// <summary>v0.14.1.0: studioフォルダの数値欄（原点の位置・軸の角度・拡縮）</summary>
        private void SetGroupValue(List<Item> items, int axis, float typed)
        {
            if (mode == Mode.Move)
            {
                Vector3 delta = WorldAxis[axis] * (typed - group.pos[axis]);
                foreach (Item it in items) if (it.t != null) MoveWorld(it, delta);
                GroupMove(delta);
            }
            else if (mode == Mode.Rotate)
            {
                Vector3 e = group.rot.eulerAngles;
                e[axis] = typed;
                Quaternion delta = Quaternion.Euler(e) * Quaternion.Inverse(group.rot);
                foreach (Item it in items)
                    if (it.t != null && !EditState.IsFKBone(it.target, it.t)) RotateWorldBy(it, delta);
                GroupRotate(delta);
            }
            else
            {
                float cur = group.scale[axis];
                Vector3 f = Vector3.one;
                f[axis] = Mathf.Abs(cur) > 1e-6f ? typed / cur : 1f;
                GroupScale(items, f);
            }
        }

        private void SetValueOf(List<Item> items, Item primary, int axis, float typed)
        {
            Transform p = primary.t;
            if (mode == Mode.Move)
            {
                Vector3 delta = WorldAxis[axis] * (typed - BasePoint(primary)[axis]);
                foreach (Item it in items) if (it.t != null) MoveWorld(it, delta);
            }
            else if (mode == Mode.Rotate)
            {
                // 主の選択がちょうど打ち込んだ角度になる回転を、全部に（ワールドで前から）掛ける
                Vector3 e = p.eulerAngles;
                e[axis] = typed;
                Quaternion delta = Quaternion.Euler(e) * Quaternion.Inverse(p.rotation);
                foreach (Item it in items)
                {
                    if (it.t == null || EditState.IsFKBone(it.target, it.t)) continue;
                    // v0.16.0.0: キャラは Y の欄だけ（Y の欄の delta はワールドの Y 軸まわりだけになる: Euler は Y が一番外側）
                    if (axis != 1 && YawOnly(it)) continue;
                    RotateWorldBy(it, delta);
                }
            }
            else
            {
                float old = Value(primary)[axis];
                foreach (Item it in items)
                {
                    if (it.t == null || YawOnly(it)) continue;   // v0.16.0.0: キャラは拡縮しない
                    OCIFolder folder = FolderOf(it);
                    if (folder != null)
                    {
                        // v0.13.0.0: フォルダは同じ比率を中身に（主の値が 0 のときは打ち込んだ値そのものに）
                        float cur = StudioGroup.GetScale(folder)[axis];
                        float ratio = Mathf.Abs(old) > 1e-6f ? typed / old : (Mathf.Abs(cur) > 1e-6f ? typed / cur : 1f);
                        Vector3 f = Vector3.one;
                        f[axis] = ratio;
                        StudioGroup.Scale(folder, f);
                        continue;
                    }
                    if (!EditState.CanScale(it.target, it.t)) continue;
                    Vector3 v = it.t.localScale;
                    if (Mathf.Abs(old) > 1e-6f) v[axis] *= typed / old; else v[axis] = typed;
                    SetScaleKeepPivot(it, v);
                }
            }
        }

        /// <summary>数値欄。入力中は打ちかけの文字列を保ち、読めた時点で値に反映する（EditorPanel と同じ作法）</summary>
        private bool FloatField(string id, float value, out float result)
        {
            result = value;
            string shown = focusedField == id ? focusedBuffer : value.ToString("0.###", CultureInfo.InvariantCulture);
            GUI.SetNextControlName(id);
            string s = GUILayout.TextField(shown, fieldStyle, GUILayout.Width(FieldWidth));
            bool focused = GUI.GetNameOfFocusedControl() == id;
            if (focused)
            {
                if (focusedField != id) typingSession++;   // v0.18.1.0: 欄に入った＝新しい入力
                focusedField = id;
                focusedBuffer = s;
            }
            else if (focusedField == id) focusedField = null;

            if (s == shown) return false;
            float parsed;
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return false;
            if (float.IsNaN(parsed) || float.IsInfinity(parsed) || Mathf.Approximately(parsed, value)) return false;
            result = parsed;
            return true;
        }

        private void EnsureStyles()
        {
            if (letterStyle != null) return;
            letterStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 16, alignment = TextAnchor.MiddleCenter };
            letterStyle.normal.textColor = Color.white;
            fieldStyle = new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleRight };
            headStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = true };   // 文言は折り返す（パネルの幅は固定）
        }

        // ==================== オブジェクトの上の軸の表示（見るだけ） ====================

        private static Material lineMat;
        private const float OverlayPx = 80f;   // 軸の長さ（画面の px）

        /// <summary>
        /// 選んだ物の上に、軸の向きを軸の色で重ねる。移動・回転はワールドの軸、拡縮は物自身の軸。
        /// パネルの OnGUI の先頭（GUI.matrix を掛ける前）で、Repaint のときだけ呼ぶ
        /// </summary>
        public void DrawOverlay(Item it)
        {
            Transform t = it.t;
            if ((t == null && group == null) || Event.current.type != EventType.Repaint) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 p = Pivot(it);   // 基準点（v0.6.7.0〜: 原点だと、原点がマップの原点にある物はどれを選んでも同じ場所に出た。v0.15.1.0 から底面の中央）
            Vector3 sp = cam.WorldToScreenPoint(p);
            if (sp.z <= 0f) return;

            if (lineMat == null)
            {
                Shader sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null) return;
                lineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                lineMat.SetInt("_ZWrite", 0);
                lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            }

            float worldPerPx = 2f * sp.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
            float len = OverlayPx * worldPerPx;
            // v0.14.1.0: studioフォルダは原点に、拡縮と座標原点だけを動かすときはフォルダの軸で
            Vector3[] axes = group != null
                ? (mode == Mode.Scale || originOnly ? new[] { group.rot * Vector3.right, group.rot * Vector3.up, group.rot * Vector3.forward } : WorldAxis)
                : mode == Mode.Scale ? new[] { t.right, t.up, t.forward } : WorldAxis;

            lineMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            // 奥の軸から描く（手前の軸が上に来るように）
            foreach (int i in new[] { 0, 1, 2 }.OrderByDescending(i => cam.WorldToScreenPoint(p + axes[i] * len).z))
            {
                Color c = AxisColor[i];
                c.a = 0.9f;
                Vector3 tip = cam.WorldToScreenPoint(p + axes[i] * len);
                if (tip.z <= 0f) continue;
                Vector2 a = sp, b = tip;
                Line(a, b, 5f, c);
                if (mode == Mode.Move) ArrowHead(a, b, 14f, c);
                else if (mode == Mode.Rotate) Ring(cam, p + axes[i] * len * 0.8f, axes[i], len * 0.28f, 4f, c);
                else Square(b, 9f, 4f, c);
            }
            GL.PopMatrix();
        }

        private static void Line(Vector2 a, Vector2 b, float w, Color c)
        {
            Vector2 d = b - a;
            if (d.sqrMagnitude < 1e-4f) return;
            Vector2 n = new Vector2(-d.y, d.x).normalized * (w * 0.5f);
            GL.Begin(GL.QUADS);
            GL.Color(c);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0); GL.Vertex3(b.x + n.x, b.y + n.y, 0);
            GL.Vertex3(b.x - n.x, b.y - n.y, 0); GL.Vertex3(a.x - n.x, a.y - n.y, 0);
            GL.End();
        }

        private static void ArrowHead(Vector2 a, Vector2 b, float size, Color c)
        {
            Vector2 d = b - a;
            if (d.sqrMagnitude < 1e-4f) return;
            d.Normalize();
            Vector2 n = new Vector2(-d.y, d.x);
            Vector2 tip = b + d * size * 0.6f, l = b - d * size * 0.4f + n * size * 0.55f, r = b - d * size * 0.4f - n * size * 0.55f;
            GL.Begin(GL.TRIANGLES);
            GL.Color(c);
            GL.Vertex3(tip.x, tip.y, 0); GL.Vertex3(l.x, l.y, 0); GL.Vertex3(r.x, r.y, 0);
            GL.End();
        }

        private static void Ring(Camera cam, Vector3 center, Vector3 axis, float radius, float w, Color c)
        {
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            Vector2 prev = Vector2.zero;
            for (int k = 0; k <= 32; k++)
            {
                float ang = k / 32f * Mathf.PI * 2f;
                Vector3 s = cam.WorldToScreenPoint(center + (u * Mathf.Cos(ang) + v * Mathf.Sin(ang)) * radius);
                Vector2 cur = s;
                if (k > 0 && s.z > 0f) Line(prev, cur, w, c);
                prev = cur;
            }
        }

        private static void Square(Vector2 center, float half, float w, Color c)
        {
            Vector2 a = center + new Vector2(-half, -half), b = center + new Vector2(half, -half);
            Vector2 cc = center + new Vector2(half, half), d = center + new Vector2(-half, half);
            Line(a, b, w, c); Line(b, cc, w, c); Line(cc, d, w, c); Line(d, a, w, c);
        }
    }
}
