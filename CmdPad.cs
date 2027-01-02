using BepInEx.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;
using HS2MapEdit;
using static HS2MapEdit.UiText;   // v0.40.0.0: 画面の文字の訳

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.30.0.0: 座標調整の画面をパッド操作に置き換えた（2026-12-16 作者 のモック UI_image.png）。
    ///
    ///   左: 3段。アイコンの右の**くさび（5段）を押してドラッグ**する。押した段で感度が決まる（左ほど細かい）
    ///       1段目 水平移動 … 画面の見た目どおり（右に引けば画面の右へ、上に引けば奥へ）
    ///       2段目 上下＋Y回転 … マウスの縦で上下、横で Y 軸回転（右に引くと手前の縁が右へ動く向き）。
    ///                          1ドラッグで効くのは片方だけ（最初に多く動いた向き。v0.30.1.0）
    ///       3段目 拡縮 … 均一。右か上へ引くと大きくなる
    ///   中: 数値欄（Pos Y / Pos X / Pos Z / Rot Y / Scale%）。値は今までどおり絶対値で、打ち込みもそのまま当てる
    ///   右: 対象の選択（旧「対象を選択」ポップアップを常設にした）＋ Undo
    ///
    /// **回転と拡縮の中心は「画面の中央から伸ばした視線と、物の基準面（原点の高さの水平面）の交点」。**
    /// ドラッグを始めたときに決めて、離すまで動かさない。視線が基準面に当たらない（見上げている等）ときは物の原点。
    /// 数値は回った・縮んだ結果の絶対値になる（位置も変わる）。
    ///
    /// ドラッグの測り方は SME の TransformPad と同じ（v0.5.1.0 / v0.5.2.0）: カーソルの位置ではなく移動量で動かし、
    /// 毎フレーム押した位置へカーソルを戻す。ボタンが押されているかは Windows に直接聞く。
    /// </summary>
    public partial class HS2_ImporterCore
    {
        // ==================== 設定（感度） ====================
        // くさびの左端（1段目）が最小、右端（5段目）が最大。間は指数でつなぐ。
        // 既定値は SME で 作者 が触って決めた値をもとに、移動だけマップ全体を動かす用に上を広げた
        private static ConfigEntry<float> PadMoveMin, PadMoveMax, PadRotMin, PadRotMax, PadScaleMin, PadScaleMax;

        private void BindPadConfig()
        {
            const string S = "Pad";
            PadMoveMin = Config.Bind(S, "移動の感度 最小", 0.005f, Describe("移動の感度 最小",
                "くさびの1段目（左端）を押したときの移動量。マウス 1px あたりの距離", new AcceptableValueRange<float>(0.0001f, 10f),
                new ConfigurationManagerAttributes { Order = 60 }));
            PadMoveMax = Config.Bind(S, "移動の感度 最大", 1.0f, Describe("移動の感度 最大",
                "くさびの5段目（右端）を押したときの移動量。マウス 1px あたりの距離", new AcceptableValueRange<float>(0.0001f, 10f),
                new ConfigurationManagerAttributes { Order = 50 }));
            PadRotMin = Config.Bind(S, "回転の感度 最小", 0.02f, Describe("回転の感度 最小",
                "くさびの1段目の回転量。マウス 1px あたりの角度（度）", new AcceptableValueRange<float>(0.001f, 10f),
                new ConfigurationManagerAttributes { Order = 40 }));
            PadRotMax = Config.Bind(S, "回転の感度 最大", 1.0f, Describe("回転の感度 最大",
                "くさびの5段目の回転量。マウス 1px あたりの角度（度）", new AcceptableValueRange<float>(0.001f, 10f),
                new ConfigurationManagerAttributes { Order = 30 }));
            PadScaleMin = Config.Bind(S, "拡縮の感度 最小", 0.0002f, Describe("拡縮の感度 最小",
                "くさびの1段目の拡縮の速さ。マウス 1px あたりの変化率", new AcceptableValueRange<float>(0.00001f, 0.1f),
                new ConfigurationManagerAttributes { Order = 20 }));
            PadScaleMax = Config.Bind(S, "拡縮の感度 最大", 0.01f, Describe("拡縮の感度 最大",
                "くさびの5段目の拡縮の速さ。マウス 1px あたりの変化率", new AcceptableValueRange<float>(0.00001f, 0.1f),
                new ConfigurationManagerAttributes { Order = 10 }));
        }

        private static float PadSens(ConfigEntry<float> min, ConfigEntry<float> max, int level)
        {
            float lo = Mathf.Max(1e-7f, min.Value), hi = Mathf.Max(lo, max.Value);
            return lo * Mathf.Pow(hi / lo, level / (float)(PadLevels - 1));
        }

        // ==================== 寸法 ====================
        private const int PadLevels = 5;
        private const float PadIconSize = 48f;
        private const float PadRowHeight = 54f;
        private const float PadIconGap = 10f;
        // v0.30.3.0: くさびは 作者 の描いた絵（Assets\pad_gauge.png、844×93）をそのまま使う。寸法はその縦横比
        private const float WedgeWidth = 420f;
        private const float WedgeHeight = 46f;
        private const float PadBlockWidth = PadIconSize + PadIconGap + WedgeWidth;
        private const float FieldLabelWidth = 56f;
        private const float FieldWidth = 96f;

        private enum PadRow { Move = 0, LiftTurn = 1, Scale = 2 }
        private static readonly string[] PadIcons = { "pad_row_move", "pad_row_liftturn", "pad_row_scale" };
        private static readonly string[] PadNames = { "水平移動", "上下・Y回転", "拡縮" };

        // ==================== 素材 ====================
        private static readonly Dictionary<string, Texture2D> padTex = new Dictionary<string, Texture2D>();
        private static float[] wedgeBounds;   // 区画の境目（0〜1、PadLevels+1 個）

        private static Texture2D PadAsset(string name)
        {
            Texture2D t;
            if (padTex.TryGetValue(name, out t)) return t;
            t = null;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CMD.Assets." + name + ".png"))
                {
                    if (s != null)
                    {
                        byte[] buf = new byte[s.Length];
                        int read = 0;
                        while (read < buf.Length) { int n = s.Read(buf, read, buf.Length - read); if (n <= 0) break; read += n; }
                        t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                        t.LoadImage(buf);
                        t.filterMode = FilterMode.Bilinear;
                    }
                    else Logger.LogWarning($"[PAD] 素材が見つからない: {name}");
                }
            }
            catch (Exception ex) { Logger.LogWarning($"[PAD] 素材の読み込みに失敗 {name}: {ex.Message}"); }
            padTex[name] = t;
            return t;
        }

        /// <summary>
        /// くさびの区画の境目。絵の下のほうの1行を左から見て、不透明な区間を区画、透明な隙間を切れ目とする
        /// （境目は隙間の中央。押せない所を作らない）。絵を描き直しても差し替えるだけで合う。
        /// 区画が5つ取れなければ等分にする
        /// </summary>
        private static float[] WedgeBounds(Texture2D t)
        {
            if (wedgeBounds != null) return wedgeBounds;
            float[] b = new float[PadLevels + 1];
            for (int i = 0; i <= PadLevels; i++) b[i] = i / (float)PadLevels;
            try
            {
                if (t != null)
                {
                    int w = t.width, y = Mathf.Clamp(t.height / 10, 0, t.height - 1);   // Unity のテクスチャは下が 0
                    var starts = new List<int>(); var ends = new List<int>();
                    bool inSeg = false;
                    for (int x = 0; x < w; x++)
                    {
                        bool solid = t.GetPixel(x, y).a > 0.5f;
                        if (solid && !inSeg) { starts.Add(x); inSeg = true; }
                        else if (!solid && inSeg) { ends.Add(x - 1); inSeg = false; }
                    }
                    if (inSeg) ends.Add(w - 1);
                    if (starts.Count == PadLevels)
                    {
                        for (int i = 1; i < PadLevels; i++) b[i] = (ends[i - 1] + starts[i] + 1) * 0.5f / w;
                    }
                    else Logger.LogWarning($"[PAD] くさびの絵の区画が {starts.Count} 個（{PadLevels} 個のはず）。等分で扱う");
                }
            }
            catch (Exception ex) { Logger.LogWarning($"[PAD] くさびの絵の区画を読めない（等分で扱う）: {ex.Message}"); }
            wedgeBounds = b;
            return b;
        }

        // ==================== 画面 ====================

        private void DrawTransformMode()
        {
            GUILayout.Space(4);

            List<StudioMapItem> sel = loadedItems.FindAll(x => x.selected);
            bool group = sel.Count >= 2;
            bool hasTarget = sel.Count == 1 || (group && groupContainer != null);

            GUILayout.BeginHorizontal();
            GUILayout.Space(4);

            // 左: パッド
            GUILayout.BeginVertical(GUILayout.Width(PadBlockWidth));
            for (int r = 0; r < 3; r++) DrawPadRow((PadRow)r, hasTarget);
            GUILayout.EndVertical();

            GUILayout.Space(20);

            // 中: 数値
            GUILayout.BeginVertical(GUILayout.Width(FieldLabelWidth + FieldWidth + 8f));
            if (loadedItems.Count == 0) GUILayout.Label(L("(ファイルが読み込まれていません)"));
            else if (sel.Count == 0) GUILayout.Label(L("(対象が選択されていません。右の一覧から選んでください)"));
            else if (!hasTarget) GUILayout.Label(L("(グループを準備中…)"));
            else if (!group) DrawSingleFields(sel[0]);
            else DrawGroupFields();
            GUILayout.EndVertical();

            GUILayout.Space(20);

            // 右: 対象の選択
            GUILayout.BeginVertical();
            DrawTargetList(sel.Count);
            GUILayout.EndVertical();

            GUILayout.Space(4);
            GUILayout.EndHorizontal();
            GUILayout.Space(2);
        }

        private void DrawPadRow(PadRow row, bool enabled)
        {
            Rect r = GUILayoutUtility.GetRect(PadBlockWidth, PadRowHeight, GUILayout.Width(PadBlockWidth), GUILayout.Height(PadRowHeight));
            Event e = Event.current;
            Color c0 = GUI.color;
            Color baseCol = enabled ? c0 : new Color(c0.r, c0.g, c0.b, c0.a * 0.35f);

            Rect ir = new Rect(r.x, r.y + (r.height - PadIconSize) * 0.5f, PadIconSize, PadIconSize);
            Texture2D icon = PadAsset(PadIcons[(int)row]);
            GUI.color = (padDragging && padRow == row) ? new Color(1f, 0.85f, 0.45f, baseCol.a) : baseCol;
            if (icon != null) GUI.DrawTexture(ir, icon, ScaleMode.ScaleToFit);
            else GUI.Label(ir, L(PadNames[(int)row]));

            // くさび。下端はアイコンの下端に揃える
            Texture2D wt = PadAsset("pad_gauge");
            float[] wb = WedgeBounds(wt);
            float wx = ir.xMax + PadIconGap;
            float wy = ir.yMax - WedgeHeight;
            for (int i = 0; i < PadLevels; i++)
            {
                Rect seg = new Rect(wx + wb[i] * WedgeWidth, wy, (wb[i + 1] - wb[i]) * WedgeWidth, WedgeHeight);
                Rect uv = new Rect(wb[i], 0f, wb[i + 1] - wb[i], 1f);

                bool active = padDragging && padRow == row && padLevel == i;
                bool hover = enabled && !padDragging && seg.Contains(e.mousePosition);
                GUI.color = active ? new Color(1f, 0.85f, 0.45f, baseCol.a)
                          : hover ? new Color(0.7f, 0.88f, 1f, baseCol.a)
                          : baseCol;
                if (wt != null) GUI.DrawTextureWithTexCoords(seg, wt, uv);
                else GUI.Box(seg, "");

                if (enabled && e.type == EventType.MouseDown && e.button == 0 && seg.Contains(e.mousePosition))
                {
                    BeginPadDrag(row, i);
                    e.Use();
                }
            }
            GUI.color = c0;
        }

        private void DrawSingleFields(StudioMapItem item)
        {
            float v;
            v = item.position.y; if (DrawNumField("Pos Y", ref v, "F2", 0.01f)) { item.position.y = v; ApplyItemTransform(item); }
            v = item.position.x; if (DrawNumField("Pos X", ref v, "F2", 0.01f)) { item.position.x = v; ApplyItemTransform(item); }
            v = item.position.z; if (DrawNumField("Pos Z", ref v, "F2", 0.01f)) { item.position.z = v; ApplyItemTransform(item); }
            v = item.rotationY; if (DrawRotField(ref v)) { item.rotationY = v; ApplyItemTransform(item); }
            v = item.scale; if (DrawScaleField(ref v)) { item.scale = v; ApplyItemTransform(item); }
        }

        /// <summary>複数選択。数値は一時グループ（選択範囲の中心）の値。打ち込んだ回転・拡縮はグループの中心で回る（従来どおり）</summary>
        private void DrawGroupFields()
        {
            float v;
            v = groupPosition.y; if (DrawNumField("Pos Y", ref v, "F2", 0.01f)) { groupPosition.y = v; ApplyGroupTransform(); }
            v = groupPosition.x; if (DrawNumField("Pos X", ref v, "F2", 0.01f)) { groupPosition.x = v; ApplyGroupTransform(); }
            v = groupPosition.z; if (DrawNumField("Pos Z", ref v, "F2", 0.01f)) { groupPosition.z = v; ApplyGroupTransform(); }
            v = groupRotationY; if (DrawRotField(ref v)) { groupRotationY = v; ApplyGroupTransform(); }
            v = groupScale; if (DrawScaleField(ref v)) { groupScale = v; ApplyGroupTransform(); }
        }

        private bool DrawNumField(string label, ref float value, string fmt, float eps)
        {
            bool changed = false;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(FieldLabelWidth), GUILayout.Height(26));
            string text = GUILayout.TextField(value.ToString(fmt), GUILayout.Width(FieldWidth), GUILayout.Height(24));
            float typed;
            if (float.TryParse(text, out typed) && Math.Abs(typed - value) > eps) { BeginTransformEdit(); value = typed; changed = true; }
            GUILayout.EndHorizontal();
            return changed;
        }

        private bool DrawRotField(ref float rotY)
        {
            float v = rotY;
            if (!DrawNumField("Rot Y", ref v, "F1", 0.1f)) return false;
            rotY = v % 360f;
            return true;
        }

        private bool DrawScaleField(ref float scale)
        {
            float pct = scale * 100f;
            if (!DrawNumField("Scale", ref pct, "F1", 0.1f)) return false;
            scale = Mathf.Clamp(pct / 100f, 0.05f, 10f);
            return true;
        }

        /// <summary>旧「対象を選択」ポップアップの中身を常設にしたもの。Undo・Redo もここに置く</summary>
        private void DrawTargetList(int selCount)
        {
            GUILayout.Label(selCount > 0 ? F("対象を選択（{0} / {1} 件）", selCount, loadedItems.Count) : L("対象を選択"), CenterLabelStyle());

            GUILayout.BeginHorizontal();
            GUI.enabled = loadedItems.Count > 0;
            if (GUILayout.Button(L("全選択"), GUILayout.Height(24))) foreach (StudioMapItem it in loadedItems) it.selected = true;
            if (GUILayout.Button(L("全解除"), GUILayout.Height(24))) foreach (StudioMapItem it in loadedItems) it.selected = false;
            GUI.enabled = selCount > 0;
            // 確認ダイアログは出さない。「選んでから消す」の2段階になっているため
            if (GUILayout.Button(L("選択削除"), GUILayout.Height(24))) pendingDeleteSelected = true;
            GUI.enabled = undoStack.Count > 0;
            if (GUILayout.Button($"↶ Undo ({undoStack.Count})", GUILayout.Height(24))) pendingUndo = true;
            GUI.enabled = redoStack.Count > 0;   // v0.30.2.0
            if (GUILayout.Button($"↷ Redo ({redoStack.Count})", GUILayout.Height(24))) pendingRedo = true;
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            targetPopupScroll = GUILayout.BeginScrollView(targetPopupScroll, GUI.skin.box, GUILayout.Height(PadRowHeight * 3f - 56f));
            foreach (StudioMapItem it in loadedItems)
                it.selected = GUILayout.Toggle(it.selected, "  " + it.zipmodFileName);
            GUILayout.EndScrollView();
        }

        private static GUIStyle centerLabelStyle;
        private static GUIStyle CenterLabelStyle()
        {
            if (centerLabelStyle == null) centerLabelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            return centerLabelStyle;
        }

        // ==================== ドラッグ ====================

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        private static bool LeftButtonDown { get { return (GetAsyncKeyState(0x01) & 0x8000) != 0; } }

        private bool padDragging;
        private PadRow padRow;
        private int padLevel;
        private Vector3 padPivot;
        private Vector2 padAnchorUnity;   // v0.40.0.2 からはずれの確かめ（CheckPadDrift）にだけ使う
        private POINT padAnchorDesk;      // 動かす量はこれとの差で測る
        private bool padDriftLogged;      // v0.40.0.2: ずれのログは1回のドラッグで1回だけ
        private int padDriftFrames;
        private Vector2 padDriftLast;
        // 2段目（上下・Y回転）で効かせる向き。0 = まだ決めていない、1 = 横（回転）、2 = 縦（上下）
        private int padLiftTurnAxis;
        private Vector2 padAxisAccum;
        private const float PadAxisDecidePx = 6f;

        private bool PadGetTarget(out Vector3 pos, out float rotY, out float scale)
        {
            pos = Vector3.zero; rotY = 0f; scale = 1f;
            List<StudioMapItem> sel = loadedItems.FindAll(x => x.selected);
            if (sel.Count == 1)
            {
                pos = sel[0].position; rotY = sel[0].rotationY; scale = sel[0].scale;
                return sel[0].containerObject != null;
            }
            if (sel.Count >= 2 && groupContainer != null)
            {
                pos = groupPosition; rotY = groupRotationY; scale = groupScale;
                return true;
            }
            return false;
        }

        private void PadSetTarget(Vector3 pos, float rotY, float scale)
        {
            List<StudioMapItem> sel = loadedItems.FindAll(x => x.selected);
            if (sel.Count == 1)
            {
                StudioMapItem it = sel[0];
                it.position = pos; it.rotationY = rotY; it.scale = scale;
                ApplyItemTransform(it);
            }
            else if (sel.Count >= 2 && groupContainer != null)
            {
                groupPosition = pos; groupRotationY = rotY; groupScale = scale;
                ApplyGroupTransform();
            }
        }

        /// <summary>画面の中央から伸ばした視線と、物の基準面（原点の高さの水平面）の交点。当たらなければ物の原点</summary>
        private static Vector3 PadPivot(Vector3 basePos, out bool onScreenCenter)
        {
            onScreenCenter = false;
            Camera cam = Camera.main;
            if (cam == null) return basePos;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Plane plane = new Plane(Vector3.up, basePos);
            float enter;
            if (plane.Raycast(ray, out enter) && enter > 0f && enter < 100000f)
            {
                onScreenCenter = true;
                return ray.GetPoint(enter);
            }
            return basePos;
        }

        private void BeginPadDrag(PadRow row, int level)
        {
            Vector3 pos; float rot, sc;
            if (!PadGetTarget(out pos, out rot, out sc)) return;

            PushUndoSnapshot();   // 1ドラッグ＝1段
            padRow = row;
            padLevel = level;
            padLiftTurnAxis = 0;
            padAxisAccum = Vector2.zero;
            bool center;
            padPivot = PadPivot(pos, out center);
            if (row != PadRow.Move)
                Logger.LogInfo($"[PAD] {PadNames[(int)row]} {level + 1}段目: 中心 ({padPivot.x:F2}, {padPivot.y:F2}, {padPivot.z:F2})" +
                               (center ? "（画面の中央と基準面の交点）" : "（画面の中央が基準面に当たらないので物の原点）"));

            padDragging = true;
            padAnchorUnity = Input.mousePosition;
            GetCursorPos(out padAnchorDesk);
            padDriftLogged = false; padDriftFrames = 0; padDriftLast = Vector2.zero;
            Cursor.visible = false;
            GUIUtility.keyboardControl = 0;   // 数値欄に残った入力が、動かした値を上書きしないように
        }

        private void EndPadDrag()
        {
            if (!padDragging) return;
            padDragging = false;
            Cursor.visible = true;
        }

        /// <summary>Update から。ドラッグ中の移動と終了を拾う</summary>
        private void UpdatePadDrag()
        {
            if (!padDragging) return;
            if (!LeftButtonDown || !isInHScene || !showUI || currentMode != UIMode.Transform) { EndPadDrag(); return; }
            // v0.40.0.2: 動かす量は Windows のカーソルの位置で測る（戻す先と同じ物差し）。SME v0.22.3.0 と同じ直し
            //（2027-01-02 作者「マウスボタンを押したままドラッグを止めても、操作が続くことがある」。Unity の Input.mousePosition と
            // 押した位置の読み方が別で、動かしながら押すとずれが残り、止めても毎フレームその分だけ動き続けた）
            POINT cur;
            Vector2 d = GetCursorPos(out cur) ? new Vector2(cur.x - padAnchorDesk.x, padAnchorDesk.y - cur.y) : Vector2.zero;   // デスクトップは y が下向き
            if (d.sqrMagnitude > 0f)
            {
                ApplyPadDrag(d);
                SetCursorPos(padAnchorDesk.x, padAnchorDesk.y);   // 押した位置へ戻す
                padDriftFrames = 0;
            }
            else CheckPadDrift();
        }

        /// <summary>v0.40.0.2: 原因の確かめ用。止めているのに Unity の位置が押した位置からずれたままなら、ログに1行出す。動きには使わない</summary>
        private void CheckPadDrift()
        {
            if (padDriftLogged) return;
            Vector2 old = (Vector2)Input.mousePosition - padAnchorUnity;
            if (old.sqrMagnitude == 0f || old != padDriftLast) { padDriftLast = old; padDriftFrames = 0; return; }
            if (++padDriftFrames < 3) return;
            padDriftLogged = true;
            Logger.LogInfo($"[PAD] マウスを止めているのに、Unity の位置が押した位置から ({old.x:F0}, {old.y:F0}) px ずれている。" +
                           "v0.40.0.1 まではこの分だけ毎フレーム動き続けた（今は動かさない）");
        }

        /// <summary>OnGUI の先頭（窓の外）で呼ぶ。Update が離したのを取りこぼしたときの保険</summary>
        private void HandlePadDragEvents()
        {
            if (padDragging && Event.current.rawType == EventType.MouseUp && Event.current.button == 0) EndPadDrag();
        }

        /// <summary>d はスクリーンの px（x 右、y 上）</summary>
        private void ApplyPadDrag(Vector2 d)
        {
            Vector3 pos; float rot, sc;
            if (!PadGetTarget(out pos, out rot, out sc)) { EndPadDrag(); return; }

            switch (padRow)
            {
                case PadRow.Move:
                    {
                        Vector3 right, fwd;
                        PadScreenAxes(out right, out fwd);
                        pos += (right * d.x + fwd * d.y) * PadSens(PadMoveMin, PadMoveMax, padLevel);
                        break;
                    }
                case PadRow.LiftTurn:
                    {
                        // v0.30.1.0: 縦か横の片方だけを効かせる（2026-12-16 作者）。
                        // 両方を同時に当てると、上下させるつもりの手の横ぶれで回ってしまう。
                        // 押してから数 px 動くまでは溜めておき、多く動いたほうに1ドラッグのあいだ固定する
                        if (padLiftTurnAxis == 0)
                        {
                            padAxisAccum += d;
                            if (padAxisAccum.magnitude < PadAxisDecidePx) return;
                            padLiftTurnAxis = Mathf.Abs(padAxisAccum.x) >= Mathf.Abs(padAxisAccum.y) ? 1 : 2;
                            d = padAxisAccum;
                            Logger.LogInfo($"[PAD] 上下・Y回転: {(padLiftTurnAxis == 1 ? "横に引いたので Y 回転" : "縦に引いたので上下")}だけを効かせる");
                        }
                        if (padLiftTurnAxis == 1) d.y = 0f; else d.x = 0f;

                        pos.y += d.y * PadSens(PadMoveMin, PadMoveMax, padLevel);
                        // 右に引くと手前の縁が右へ動く向き（上から見て反時計回り＝Unity の Y の負）
                        float dr = -d.x * PadSens(PadRotMin, PadRotMax, padLevel);
                        if (dr != 0f)
                        {
                            Vector3 off = pos - padPivot; off.y = 0f;
                            off = Quaternion.Euler(0f, dr, 0f) * off;
                            pos.x = padPivot.x + off.x;
                            pos.z = padPivot.z + off.z;
                            rot = Mathf.Repeat(rot + dr, 360f);
                        }
                        break;
                    }
                case PadRow.Scale:
                    {
                        float k = Mathf.Exp((d.x + d.y) * PadSens(PadScaleMin, PadScaleMax, padLevel));
                        float ns = Mathf.Clamp(sc * k, 0.05f, 10f);
                        k = ns / sc;
                        Vector3 off = pos - padPivot; off.y = 0f;   // 中心は基準面の上なので高さは変えない
                        pos.x = padPivot.x + off.x * k;
                        pos.z = padPivot.z + off.z * k;
                        sc = ns;
                        break;
                    }
            }
            PadSetTarget(pos, rot, sc);
        }

        /// <summary>画面の右と奥を、床と平行な向きで。真上から見下ろしているときは画面の上を奥とする</summary>
        private static void PadScreenAxes(out Vector3 right, out Vector3 fwd)
        {
            right = Vector3.right; fwd = Vector3.forward;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 r = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up);
            Vector3 f = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (f.sqrMagnitude < 0.01f) f = Vector3.ProjectOnPlane(cam.transform.up, Vector3.up);
            if (r.sqrMagnitude > 1e-6f) right = r.normalized;
            if (f.sqrMagnitude > 1e-6f) fwd = f.normalized;
        }
    }
}
