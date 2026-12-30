using System;
using System.Collections.Generic;
using System.Linq;
using HS2MapEdit;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>ノード1つぶんの編集。元の値は最初に触る直前に控える（リセット用）。</summary>
    internal class NodeEdit
    {
        public Transform t;
        public EditFlags flags;
        public bool orgActive;
        public Vector3 orgPos;
        public Quaternion orgRot;
        public Vector3 orgScl;
        public bool orgLight = true;   // v0.20.0.0: Light の部品が点いていたか（Light が無ければ true）
    }

    /// <summary>
    /// 編集の記録。シーンに保存するのは「立っているフラグの項目の、今の値」。
    /// 値そのものは Transform が持っているので、ここではフラグと元の値だけを持つ。
    /// 対象（アイテム／マップ）ごとに分けて持つ。
    /// </summary>
    internal static class EditState
    {
        private static readonly Dictionary<EditTarget, Dictionary<Transform, NodeEdit>> edits =
            new Dictionary<EditTarget, Dictionary<Transform, NodeEdit>>();

        // ==================== 対象 ====================

        private static readonly Dictionary<OCIItem, ItemTarget> itemTargets = new Dictionary<OCIItem, ItemTarget>();
        private static MapTarget mapTarget;

        public static ItemTarget TargetOf(OCIItem oci)
        {
            if (oci == null) return null;
            ItemTarget t;
            if (!itemTargets.TryGetValue(oci, out t)) itemTargets[oci] = t = new ItemTarget(oci);
            return t;
        }

        /// <summary>
        /// 今のマップの対象。マップが切り替わったら新しい対象を作り、前のマップの編集は捨てる
        /// （前のマップのオブジェクトはもう無い）。マップが読み込まれていなければ null
        /// </summary>
        public static MapTarget CurrentMap()
        {
            GameObject root = MapTarget.CurrentRoot();
            if (root == null) return null;
            if (mapTarget != null && mapTarget.mapRoot == root) return mapTarget;

            if (mapTarget != null) edits.Remove(mapTarget);
            clones.Clear();   // 前のマップの複製はマップごと消えている
            ClearGameUndo();
            mapTarget = MapTarget.Current();
            return mapTarget;
        }

        /// <summary>
        /// クリックで選ぶときに描く対象（マップと、スタジオのアイテム・フォルダの本体）。
        /// v0.10.0.0: アイテムは中の部品ごとではなく本体の対象（StudioTarget）で描く。当たった Renderer から
        /// 本体と部品のどちらを選ぶかはパネルが決める（既定は本体。2026-11-02 作者）
        /// </summary>
        public static IEnumerable<EditTarget> AllTargets()
        {
            MapTarget m = CurrentMap();
            if (m != null) yield return m;
            if (StudioTarget.Instance.Alive) yield return StudioTarget.Instance;
        }

        // ==================== 照合の除外 ====================
        // アイテムの childRoot には、ほかのスタジオオブジェクトをぶら下げられる。
        // それらはアイテムの中身ではないので、ツリーにも出さず、兄弟番号の数えにも入れない。
        // 判定は「いずれかのスタジオオブジェクトの Transform そのもの」かどうか。

        private static readonly HashSet<Transform> foreign = new HashSet<Transform>();
        private static int foreignFrame = -1;

        public static bool IsForeign(Transform t)
        {
            // v0.8.0.0: 本編では CMD が出したもの（入れ物・シーン PNG の中身。名前が HS2Importer_ で始まる）を対象にしない。
            // シーン PNG の中身はスタジオで編集する（2026-10-27 作者 の方針）。CMD が当てるときも同じ規則で数える
            if (!Plugin.InStudio) return t != null && t.name.StartsWith(CmdObjectPrefix, StringComparison.Ordinal);
            if (foreignFrame != Time.frameCount)
            {
                foreignFrame = Time.frameCount;
                foreign.Clear();
                Studio.Studio s = Singleton<Studio.Studio>.Instance;
                if (s != null && s.dicObjectCtrl != null)
                    foreach (ObjectCtrlInfo oci in s.dicObjectCtrl.Values)
                    {
                        Transform tt = oci != null && oci.guideObject != null ? oci.guideObject.transformTarget : null;
                        if (tt != null) foreign.Add(tt);
                    }
            }
            return foreign.Contains(t);
        }

        public static readonly Func<Transform, bool> Exclude = IsForeign;

        /// <summary>CMD が本編に出すオブジェクトの名前の頭（CMD の HS2Importer_Container_ / HS2Importer_Scene_ など）</summary>
        public const string CmdObjectPrefix = "HS2Importer_";

        /// <summary>ツリーに出す子（ほかのスタジオオブジェクトと、取り消した複製を除く）</summary>
        public static IEnumerable<Transform> ChildrenOf(Transform t)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (!IsForeign(c) && !IsRemovedClone(c)) yield return c;
            }
        }

        // ==================== スタジオ・マップが握っているもの ====================

        /// <summary>FK が有効で、この Transform が FK の骨なら true（回転は FK が毎フレーム書く）</summary>
        public static bool IsFKBone(EditTarget target, Transform t)
        {
            OCIItem oci = target != null ? target.Item : null;
            if (oci == null || oci.itemInfo == null || !oci.itemInfo.enableFK || oci.listBones == null) return false;
            foreach (OCIChar.BoneInfo b in oci.listBones)
                if (b != null && b.gameObject != null && b.gameObject.transform == t) return true;
            return false;
        }

        /// <summary>アイテムのオプションで表示が切り替わる部品なら true（表示はオプションが決める）</summary>
        public static bool IsOptionObject(EditTarget target, Transform t)
        {
            OCIItem oci = target != null ? target.Item : null;
            ItemComponent ic = oci != null ? oci.itemComponent : null;
            if (ic == null || ic.optionInfos == null) return false;
            foreach (ItemComponent.OptionInfo o in ic.optionInfos)
            {
                if (o == null) continue;
                if (o.objectsOn != null && o.objectsOn.Any(g => g != null && g.transform == t)) return true;
                if (o.objectsOff != null && o.objectsOff.Any(g => g != null && g.transform == t)) return true;
            }
            return false;
        }

        /// <summary>アニメーション付きのアイテム（動かした値がアニメに上書きされることがある）</summary>
        public static bool IsAnimated(EditTarget target)
        {
            OCIItem oci = target != null ? target.Item : null;
            return oci != null && oci.animator != null && oci.isAnime;
        }

        /// <summary>
        /// 自分の Renderer が静的バッチなら true。頂点がワールド座標で結合メッシュに焼き込まれているので、
        /// そのままでは Transform を動かしても見た目は動かない（表示/非表示は効く）。構想 §5。
        /// v0.4.0.0 から、位置・回転・拡縮を触ると Unbatcher がそのノードだけ静的バッチから外す
        /// </summary>
        public static bool IsStaticBatched(Transform t)
        {
            Renderer r = t != null ? t.GetComponent<Renderer>() : null;
            return r != null && r.isPartOfStaticBatch;
        }

        // ==================== 編集 ====================

        public static NodeEdit Get(EditTarget target, Transform t)
        {
            Dictionary<Transform, NodeEdit> d;
            NodeEdit e;
            return target != null && t != null && edits.TryGetValue(target, out d) && d.TryGetValue(t, out e) ? e : null;
        }

        public static bool IsEdited(EditTarget target, Transform t)
        {
            NodeEdit e = Get(target, t);
            return e != null && e.flags != EditFlags.None;
        }

        public static int CountEdits(EditTarget target)
        {
            Dictionary<Transform, NodeEdit> d;
            return target != null && edits.TryGetValue(target, out d) ? d.Values.Count(e => e.t != null && e.flags != EditFlags.None && !IsRemoved(e.t)) : 0;
        }

        /// <summary>シーンに保存する編集の数（スタジオの本体はバニラが保存するので数えない）</summary>
        public static int CountAll()
        {
            return edits.Where(kv => kv.Key.Alive && !(kv.Key is StudioTarget)).Sum(kv => kv.Value.Values.Count(e => e.flags != EditFlags.None && !IsRemoved(e.t)))
                 + clones.Count(c => !c.removed && c.clone != null);
        }

        public static IEnumerable<Transform> EditedNodes(EditTarget target)
        {
            Dictionary<Transform, NodeEdit> d;
            if (target == null || !edits.TryGetValue(target, out d)) return Enumerable.Empty<Transform>();
            return d.Values.Where(e => e.flags != EditFlags.None && e.t != null && !IsRemoved(e.t)).Select(e => e.t).ToList();
        }

        private static NodeEdit GetOrCreate(EditTarget target, Transform t)
        {
            Dictionary<Transform, NodeEdit> d;
            if (!edits.TryGetValue(target, out d)) edits[target] = d = new Dictionary<Transform, NodeEdit>();
            NodeEdit e;
            if (!d.TryGetValue(t, out e))
            {
                d[t] = e = new NodeEdit
                {
                    t = t,
                    orgActive = GetActive(target, t),
                    orgPos = t.localPosition,
                    orgRot = t.localRotation,
                    orgScl = t.localScale,
                    orgLight = MapEditFormat.GetLightOn(t)
                };
            }
            return e;
        }

        // ---- 書き込み先の振り分け（v0.10.0.0） ----
        // 操作の窓口（パッド・数値欄・表示・リセット・取り消し）は1本のまま、ここで書き込み先だけを分ける。
        // スタジオのアイテム・フォルダの本体は ChangeAmount とワークスペースの表示へ（StudioBody）、それ以外は Transform へ直接

        private static ObjectCtrlInfo Body(EditTarget target, Transform t) { return target is StudioTarget ? StudioBody.Of(t) : null; }

        /// <summary>表示されているか。本体はワークスペースの目のボタンの状態、それ以外は GameObject の activeSelf</summary>
        public static bool GetActive(EditTarget target, Transform t)
        {
            ObjectCtrlInfo o = Body(target, t);
            return o != null ? StudioBody.GetVisible(o) : t.gameObject.activeSelf;
        }

        /// <summary>拡縮できるか（フォルダ・ライト・キャラや、拡縮を許さないアイテムの本体は false）</summary>
        public static bool CanScale(EditTarget target, Transform t)
        {
            ObjectCtrlInfo o = Body(target, t);
            return o == null || StudioBody.CanScale(o);
        }

        /// <summary>v0.16.0.0: 縦軸（ワールドの Y）の回転だけ許すか（キャラ）</summary>
        public static bool YawOnly(EditTarget target, Transform t)
        {
            ObjectCtrlInfo o = Body(target, t);
            return o != null && StudioBody.YawOnly(o);
        }

        private static void WriteActive(EditTarget target, Transform t, bool v)
        {
            ObjectCtrlInfo o = Body(target, t);
            if (o != null) StudioBody.SetVisible(o, v); else t.gameObject.SetActive(v);
        }

        private static void WritePosition(EditTarget target, Transform t, Vector3 v)
        {
            ObjectCtrlInfo o = Body(target, t);
            if (o != null) StudioBody.SetLocalPosition(o, t, v); else t.localPosition = v;
        }

        private static void WriteRotation(EditTarget target, Transform t, Quaternion v)
        {
            ObjectCtrlInfo o = Body(target, t);
            if (o != null) StudioBody.SetLocalRotation(o, t, v); else t.localRotation = v;
        }

        private static void WriteScale(EditTarget target, Transform t, Vector3 v)
        {
            ObjectCtrlInfo o = Body(target, t);
            if (o != null) StudioBody.SetLocalScale(o, t, v); else t.localScale = v;
        }

        public static void SetActive(EditTarget target, Transform t, bool v)
        {
            NodeEdit e = GetOrCreate(target, t);
            WriteActive(target, t, v);
            e.flags |= EditFlags.Active;
        }

        public static void SetPosition(EditTarget target, Transform t, Vector3 v)
        {
            Unbatcher.Request(target, t);   // 静的バッチなら、このノードだけ外す（v0.4.0.0）
            NodeEdit e = GetOrCreate(target, t);
            WritePosition(target, t, v);
            e.flags |= EditFlags.Position;
        }

        public static void SetRotation(EditTarget target, Transform t, Quaternion v)
        {
            Unbatcher.Request(target, t);
            NodeEdit e = GetOrCreate(target, t);
            WriteRotation(target, t, v);
            e.flags |= EditFlags.Rotation;
        }

        public static void SetScale(EditTarget target, Transform t, Vector3 v)
        {
            if (!CanScale(target, t)) return;
            Unbatcher.Request(target, t);
            NodeEdit e = GetOrCreate(target, t);
            WriteScale(target, t, v);
            e.flags |= EditFlags.Scale;
        }

        // ---- v0.20.0.0: ライトのオン・オフ（2026-12-25 作者）。その物自身の Light の部品だけ。GameObject は止めない ----

        public static bool GetLightOn(Transform t) { return MapEditFormat.GetLightOn(t); }

        public static void SetLightOn(EditTarget target, Transform t, bool v)
        {
            if (!MapEditFormat.HasLight(t)) return;
            NodeEdit e = GetOrCreate(target, t);
            MapEditFormat.SetLightOn(t, v);
            e.flags |= EditFlags.Light;
        }

        /// <summary>指定した項目を元の値へ戻し、フラグを落とす。全部落ちたら記録ごと消す</summary>
        public static void Reset(EditTarget target, Transform t, EditFlags which)
        {
            NodeEdit e = Get(target, t);
            if (e == null || t == null) return;
            if ((which & EditFlags.Position) != 0 && (e.flags & EditFlags.Position) != 0) WritePosition(target, t, e.orgPos);
            if ((which & EditFlags.Rotation) != 0 && (e.flags & EditFlags.Rotation) != 0) WriteRotation(target, t, e.orgRot);
            if ((which & EditFlags.Scale) != 0 && (e.flags & EditFlags.Scale) != 0) WriteScale(target, t, e.orgScl);
            if ((which & EditFlags.Active) != 0 && (e.flags & EditFlags.Active) != 0) WriteActive(target, t, e.orgActive);
            if ((which & EditFlags.Light) != 0 && (e.flags & EditFlags.Light) != 0) MapEditFormat.SetLightOn(t, e.orgLight);
            e.flags &= ~which;
            if (e.flags == EditFlags.None) edits[target].Remove(t);
        }

        public static void ResetTarget(EditTarget target)
        {
            Dictionary<Transform, NodeEdit> d;
            if (target == null || !edits.TryGetValue(target, out d)) return;
            foreach (NodeEdit e in d.Values.ToList())
                Reset(target, e.t, EditFlags.All);
            edits.Remove(target);
        }

        /// <summary>
        /// マップの編集を全部やめる（v0.8.1.0）。編集は元の値に戻し、複製は壊し、取り消しの履歴も捨てる。
        /// 本編で CMD の設定を読み込むとき（設定の中身で置き換える）
        /// </summary>
        public static void DiscardMap(MapTarget m)
        {
            if (m == null) return;
            ResetTarget(m);
            foreach (CloneRec r in clones.Where(r => r.target == m).ToList())
            {
                if (r.clone != null)
                {
                    // Destroy はフレームの終わりまで遅れる。同じフレームで設定の複製を作り直す（同じ名前）ので、
                    // 先にマップから切り離して、名前の重なりの判定にも道筋の解決にも引っかからないようにする（v0.8.1.1）
                    r.clone.gameObject.SetActive(false);
                    r.clone.SetParent(null, false);
                    UnityEngine.Object.Destroy(r.clone.gameObject);
                }
                clones.Remove(r);
            }
            m.info.noLightmap = false;
            ClearGameUndo();
        }

        /// <summary>そのマップの生きている複製の数</summary>
        public static int CountClones(MapTarget m)
        {
            return clones.Count(c => c.target == m && !c.removed && c.clone != null);
        }

        /// <summary>記録を捨てる（元に戻さない）。アイテムの削除のとき</summary>
        public static void Forget(OCIItem oci)
        {
            ItemTarget t;
            if (oci == null || !itemTargets.TryGetValue(oci, out t)) return;
            edits.Remove(t);
            itemTargets.Remove(oci);
        }

        /// <summary>
        /// v0.11.0.0: 本体の記録を捨てる（元に戻さない）。親を付け替えたとき。
        /// 記録した元の値は前の親から見た位置なので、戻すと別の場所へ飛ぶ
        /// </summary>
        public static void ForgetBodies(IEnumerable<Transform> bodies)
        {
            Dictionary<Transform, NodeEdit> d;
            if (!edits.TryGetValue(StudioTarget.Instance, out d)) return;
            foreach (Transform t in bodies) if (t != null) d.Remove(t);
        }

        /// <summary>全部捨てる（元に戻さない）。シーンの読み直し・初期化のとき。オブジェクトは作り直されている</summary>
        public static void Clear()
        {
            edits.Clear();
            itemTargets.Clear();
            clones.Clear();
            ClearGameUndo();
            mapTarget = null;
        }

        /// <summary>消えた対象・消えた Transform の記録を掃除する</summary>
        public static void Prune()
        {
            foreach (EditTarget target in edits.Keys.ToList())
            {
                if (!target.Alive) { edits.Remove(target); continue; }
                Dictionary<Transform, NodeEdit> d = edits[target];
                foreach (Transform t in d.Keys.ToList())
                    if (t == null) d.Remove(t);
            }
            foreach (OCIItem oci in itemTargets.Keys.ToList())
                if (oci == null || oci.objectItem == null) itemTargets.Remove(oci);
        }

        // ==================== 取り消し（v0.6.0.0） ====================
        // スタジオの取り消しの履歴（UndoRedoManager）に、こちらの編集も積む。キーはスタジオの ShortcutKeyCtrl が見る
        // （Z で取り消し、Shift+Z でやり直し。Ctrl は見ていないので Ctrl+Z / Ctrl+Shift+Z でも効く）。
        // 戻すのは Transform の値と、編集の記録（フラグと元の値）の両方。最初の移動を取り消せば未編集に戻り、保存にも入らない

        /// <summary>1ノードの、ある時点の状態</summary>
        internal class Snapshot
        {
            public EditTarget target;
            public Transform t;
            public bool hasEdit;
            public NodeEdit edit;   // 写し（hasEdit のとき）
            public bool active;
            public bool light;      // v0.20.0.0: Light の部品が点いているか
            public Vector3 pos, scl;
            public Quaternion rot;
            public OCIFolder folder;      // v0.13.0.0: フォルダなら、SME が覚えている拡縮の値も戻す
            public Vector3 folderScale;
        }

        public static Snapshot Capture(EditTarget target, Transform t)
        {
            NodeEdit e = Get(target, t);
            OCIFolder folder = StudioGroup.FolderOf(target, t);
            return new Snapshot
            {
                target = target,
                t = t,
                hasEdit = e != null,
                edit = e == null ? null : new NodeEdit { t = e.t, flags = e.flags, orgActive = e.orgActive, orgPos = e.orgPos, orgRot = e.orgRot, orgScl = e.orgScl, orgLight = e.orgLight },
                active = GetActive(target, t),
                light = MapEditFormat.GetLightOn(t),
                pos = t.localPosition,
                rot = t.localRotation,
                scl = t.localScale,
                folder = folder,
                folderScale = StudioGroup.GetScale(folder)
            };
        }

        public static void Restore(Snapshot s)
        {
            if (s == null || s.t == null || s.target == null || !s.target.Alive) return;
            if ((s.pos - s.t.localPosition).sqrMagnitude > 0f || s.rot != s.t.localRotation || (s.scl - s.t.localScale).sqrMagnitude > 0f)
                Unbatcher.Request(s.target, s.t);   // 静的バッチのものなら外す（やり直しで初めて動く場合）
            WritePosition(s.target, s.t, s.pos);
            WriteRotation(s.target, s.t, s.rot);
            if (CanScale(s.target, s.t)) WriteScale(s.target, s.t, s.scl);
            if (GetActive(s.target, s.t) != s.active) WriteActive(s.target, s.t, s.active);
            if (MapEditFormat.GetLightOn(s.t) != s.light) MapEditFormat.SetLightOn(s.t, s.light);
            if (s.folder != null) StudioGroup.SetScaleValue(s.folder, s.folderScale);

            Dictionary<Transform, NodeEdit> d;
            if (!edits.TryGetValue(s.target, out d)) edits[s.target] = d = new Dictionary<Transform, NodeEdit>();
            if (s.hasEdit)
                d[s.t] = new NodeEdit { t = s.t, flags = s.edit.flags, orgActive = s.edit.orgActive, orgPos = s.edit.orgPos, orgRot = s.edit.orgRot, orgScl = s.edit.orgScl, orgLight = s.edit.orgLight };
            else
                d.Remove(s.t);
        }

        /// <summary>
        /// 1回の操作の始まり。対象のノードの今の状態を控える。終わったら End を呼ぶ（変化があれば履歴に積む）
        /// </summary>
        public static Change Begin(IEnumerable<KeyValuePair<EditTarget, Transform>> nodes)
        {
            var c = new Change();
            c.originsBefore = MapLayout.CaptureOrigins();   // v0.14.1.0: studioフォルダの原点も同じ取り消しの単位に
            foreach (KeyValuePair<EditTarget, Transform> n in nodes)
                if (n.Key != null && n.Value != null) c.before.Add(Capture(n.Key, n.Value));
            return c;
        }

        internal class Change
        {
            public readonly List<Snapshot> before = new List<Snapshot>();
            public List<MapLayout.OriginState> originsBefore;

            /// <summary>操作の終わり。何か変わっていれば、スタジオの取り消しの履歴に積む。積んだ1件を返す（変わっていなければ null）</summary>
            public ICommand End()
            {
                var after = before.Where(b => b.t != null).Select(b => Capture(b.target, b.t)).ToList();
                bool changed = false;
                for (int i = 0; i < after.Count && !changed; i++)
                {
                    Snapshot a = after[i], b = before.First(x => x.t == a.t && x.target == a.target);
                    changed = a.active != b.active || a.light != b.light || a.pos != b.pos || a.rot != b.rot || a.scl != b.scl || a.folderScale != b.folderScale
                           || a.hasEdit != b.hasEdit || (a.hasEdit && b.hasEdit && a.edit.flags != b.edit.flags);
                }
                List<MapLayout.OriginState> originsAfter = MapLayout.CaptureOrigins();
                bool originChanged = !MapLayout.SameOrigins(originsBefore, originsAfter);
                if (!changed && !originChanged) return null;
                var c = new EditCommand(before.ToList(), after, originChanged ? originsBefore : null, originChanged ? originsAfter : null);
                PushUndo(c);
                return c;
            }
        }

        // ---- v0.18.1.0: 数値欄の1回の入力を、取り消し1回にまとめる ----
        // 数値欄は打ちかけでも読めた時点で当てるので、打鍵ごとに1件ずつ積まれていた（「1.25」なら「1.2」「1.25」の2件）。
        // 続けて積んだ2件が履歴の一番上に並んでいるときだけ、1件（前の件の「前」と後の件の「後」）にまとめる。
        // 間にほかの操作が挟まっていたら（一番上が違えば）まとめない

        private static System.Reflection.FieldInfo studioUndoField;

        private static Stack<ICommand> StudioUndoStack()
        {
            if (studioUndoField == null)
                studioUndoField = typeof(UndoRedoManager).GetField("undo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            UndoRedoManager m = Singleton<UndoRedoManager>.Instance;
            return m != null && studioUndoField != null ? studioUndoField.GetValue(m) as Stack<ICommand> : null;
        }

        /// <summary>c が取り消しの履歴の一番上（次に Z で戻るもの）なら true</summary>
        internal static bool IsLatest(ICommand c)
        {
            if (c == null) return false;
            if (!Plugin.InStudio) return gameUndo.Count > 0 && gameUndo[gameUndo.Count - 1] == c;
            Stack<ICommand> st = StudioUndoStack();
            return st != null && st.Count > 0 && st.Peek() == c;
        }

        /// <summary>
        /// 履歴の一番上が cur、そのすぐ下が prev なら、2件を1件にまとめて積み直し、まとめた1件を返す。並んでいなければ cur をそのまま返す
        /// </summary>
        internal static ICommand Coalesce(ICommand prev, ICommand cur)
        {
            EditCommand a = prev as EditCommand, b = cur as EditCommand;
            if (a == null || b == null || a == b) return cur;
            if (Plugin.InStudio)
            {
                Stack<ICommand> st = StudioUndoStack();
                if (st == null || st.Count < 2 || st.Peek() != cur) return cur;
                st.Pop();
                if (st.Peek() != prev) { st.Push(cur); return cur; }
                st.Pop();
            }
            else
            {
                int n = gameUndo.Count;
                if (n < 2 || gameUndo[n - 1] != cur || gameUndo[n - 2] != prev) return cur;
                gameUndo.RemoveRange(n - 2, 2);
            }
            EditCommand m = EditCommand.Merge(a, b);
            PushUndo(m);
            return m;
        }

        // v0.8.0.0: 本編にはスタジオの取り消しの履歴が無いので自前で持つ。キーはパネルが見る（Ctrl+Z / Ctrl+Shift+Z。
        // 本編の H シーンでは Z だけだとカメラの切り替えになるので Ctrl を要る）
        private static readonly List<ICommand> gameUndo = new List<ICommand>(), gameRedo = new List<ICommand>();
        private const int GameUndoLimit = 100;

        /// <summary>取り消しの履歴に積む。スタジオならスタジオの履歴、本編なら自前の履歴（v0.18.0.0: StudioUndo からも使う）</summary>
        internal static void PushUndo(ICommand c)
        {
            if (Plugin.InStudio)
            {
                try { Singleton<UndoRedoManager>.Instance.Push(c); }
                catch (Exception ex) { Plugin.Logger.LogWarning($"[SME-UNDO] 取り消しの履歴に積めない: {ex.Message}"); }
                return;
            }
            gameUndo.Add(c);
            if (gameUndo.Count > GameUndoLimit) gameUndo.RemoveAt(0);
            gameRedo.Clear();
        }

        public static bool CanGameUndo { get { return gameUndo.Count > 0; } }
        public static bool CanGameRedo { get { return gameRedo.Count > 0; } }

        public static void GameUndo()
        {
            if (gameUndo.Count == 0) return;
            ICommand c = gameUndo[gameUndo.Count - 1];
            gameUndo.RemoveAt(gameUndo.Count - 1);
            c.Undo();
            gameRedo.Add(c);
        }

        public static void GameRedo()
        {
            if (gameRedo.Count == 0) return;
            ICommand c = gameRedo[gameRedo.Count - 1];
            gameRedo.RemoveAt(gameRedo.Count - 1);
            c.Redo();
            gameUndo.Add(c);
        }

        private static void ClearGameUndo()
        {
            gameUndo.Clear();
            gameRedo.Clear();
        }

        /// <summary>スタジオの取り消しの履歴に積む1件</summary>
        private class EditCommand : ICommand
        {
            private readonly List<Snapshot> before, after;
            private readonly List<MapLayout.OriginState> originsBefore, originsAfter;   // v0.14.1.0
            public EditCommand(List<Snapshot> before, List<Snapshot> after, List<MapLayout.OriginState> ob, List<MapLayout.OriginState> oa)
            {
                this.before = before; this.after = after; originsBefore = ob; originsAfter = oa;
            }
            public void Do() { Redo(); }
            public void Undo() { foreach (Snapshot s in before) Restore(s); MapLayout.RestoreOrigins(originsBefore); }
            public void Redo() { foreach (Snapshot s in after) Restore(s); MapLayout.RestoreOrigins(originsAfter); }

            /// <summary>v0.18.1.0: 続けて積んだ a・b を1件に。「前」は a の（b にしか無いノードは b の）、「後」は b の（a にしか無いノードは a の）</summary>
            public static EditCommand Merge(EditCommand a, EditCommand b)
            {
                var before = a.before.ToList();
                foreach (Snapshot s in b.before) if (!before.Any(x => x.t == s.t && x.target == s.target)) before.Add(s);
                var after = b.after.ToList();
                foreach (Snapshot s in a.after) if (!after.Any(x => x.t == s.t && x.target == s.target)) after.Add(s);
                // 原点は変えた件だけが持つ。前は a に無ければ b の前（a は変えていない）、後は b に無ければ a の後
                return new EditCommand(before, after, a.originsBefore ?? b.originsBefore, b.originsAfter ?? a.originsAfter);
            }
        }

        // ==================== 複製（v0.7.0.0） ====================
        // マップの中の物を同じ親の下に複製する（2026-10-27 作者 の要望）。保存形式は MapEditClone。
        // 複製は元の物の「その時点の」写しだが、読み込むときは編集を当てる前（元の物が未編集のとき）に作る。
        // なので作った時点で、元の物とその配下の編集（フラグと元の値）を写しの対応するノードにも付ける。
        // 保存にはそれが通常の編集として入り、読み込みで同じ姿に戻る。写しを「元に戻す」と元の物の未編集の姿になる。
        //
        // 取り消しは、写しを壊さずに隠して「取り消し済み」にする（壊すと、写しを指している取り消しの履歴が辿れなくなる）。
        // 取り消し済みの写しはツリーにも保存にも出さない。やり直しで戻す

        internal class CloneRec
        {
            public MapTarget target;
            public Transform source, clone;
            public bool removed;
            public bool activeBeforeRemove;
        }

        private static readonly List<CloneRec> clones = new List<CloneRec>();

        private static bool IsRemovedClone(Transform t)
        {
            for (int i = 0; i < clones.Count; i++)
                if (clones[i].removed && clones[i].clone == t) return true;
            return false;
        }

        /// <summary>取り消した複製か、その配下なら true</summary>
        public static bool IsRemoved(Transform t)
        {
            if (clones.Count == 0) return false;
            for (Transform p = t; p != null; p = p.parent)
                if (IsRemovedClone(p)) return true;
            return false;
        }

        /// <summary>複製できるか。できなければ理由</summary>
        public static string CannotClone(EditTarget target, Transform t)
        {
            MapTarget m = target as MapTarget;
            if (m == null) return UiText.L("アイテムはスタジオのコピーで増やす");   // v0.21.0.0: パネルに出すので訳す
            if (t == null || m.TopNodes.Contains(t)) return UiText.L("マップのルートそのものは複製できない");
            if (t.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.isPartOfStaticBatch) && !Unbatcher.Ready)
                return !Unbatcher.IsSettledFor(m)
                    ? UiText.L("[静的] のものは、静的バッチの準備が終わるまで複製できない")
                    : UiText.L("[静的] のものは、このマップでは複製できない（静的バッチから外せない）");
            return null;
        }

        /// <summary>
        /// 選んだものを複製する。祖先も選ばれているものは、祖先の複製に含まれるので飛ばす。
        /// 作った写しを返し、まとめて1回の取り消しにする
        /// </summary>
        public static List<KeyValuePair<EditTarget, Transform>> Clone(IList<KeyValuePair<EditTarget, Transform>> nodes, List<string> errors)
        {
            var made = new List<CloneRec>();
            foreach (KeyValuePair<EditTarget, Transform> n in nodes)
            {
                Transform t = n.Value;
                if (t == null) continue;
                if (nodes.Any(o => o.Value != t && o.Value != null && t.IsChildOf(o.Value))) continue;
                string why = CannotClone(n.Key, t);
                if (why != null) { errors.Add($"{t.name}: {why}"); continue; }

                MapTarget m = (MapTarget)n.Key;
                string err;
                Transform c = MapEditFormat.CreateClone(t, MapEditFormat.UniqueCloneName(t), s => Unbatcher.UnbatchNow(m, s), out err);
                if (c == null) { errors.Add($"{t.name}: {err}"); continue; }
                CopyEdits(m, t, c);
                var rec = new CloneRec { target = m, source = t, clone = c };
                clones.Add(rec);
                made.Add(rec);
                Plugin.Logger.LogInfo($"[SME-CLONE] 複製した: {m.PathText(t)} → {c.name}");
            }
            if (made.Count > 0)
            {
                PushUndo(new CloneCommand(made));
            }
            return made.Select(r => new KeyValuePair<EditTarget, Transform>(r.target, r.clone)).ToList();
        }

        /// <summary>元の物とその配下の編集を、写しの対応するノードにも付ける（写しは Instantiate なので並びが同じ）</summary>
        private static void CopyEdits(MapTarget m, Transform source, Transform clone)
        {
            Dictionary<Transform, NodeEdit> d;
            if (!edits.TryGetValue(m, out d)) return;
            Transform[] src = source.GetComponentsInChildren<Transform>(true), dst = clone.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < src.Length && i < dst.Length; i++)
            {
                NodeEdit e;
                if (!d.TryGetValue(src[i], out e) || e.flags == EditFlags.None) continue;
                d[dst[i]] = new NodeEdit { t = dst[i], flags = e.flags, orgActive = e.orgActive, orgPos = e.orgPos, orgRot = e.orgRot, orgScl = e.orgScl, orgLight = e.orgLight };
            }
        }

        private static void HideClones(List<CloneRec> recs)
        {
            foreach (CloneRec r in recs)
            {
                if (r.clone == null || r.removed) continue;
                r.activeBeforeRemove = r.clone.gameObject.activeSelf;
                r.removed = true;
                r.clone.gameObject.SetActive(false);
            }
        }

        private static void ShowClones(List<CloneRec> recs)
        {
            foreach (CloneRec r in recs)
            {
                if (r.clone == null || !r.removed) continue;
                r.removed = false;
                r.clone.gameObject.SetActive(r.activeBeforeRemove);
            }
        }

        /// <summary>複製の取り消し。写しを隠して取り消し済みにする（壊さない）</summary>
        private class CloneCommand : ICommand
        {
            private readonly List<CloneRec> recs;
            public CloneCommand(List<CloneRec> recs) { this.recs = recs; }
            public void Do() { Redo(); }
            public void Undo() { HideClones(recs); }
            public void Redo() { ShowClones(recs); }
        }

        // ---- 複製の解除（v0.7.1.0、2026-10-27 作者 の要望。「複製」の隣のボタン） ----
        // 取り消しと同じく、壊さずに隠して取り消し済みにする。解除の取り消しで戻る

        /// <summary>生きている複製そのもの（写しのルート）なら true。配下のノードは含めない</summary>
        public static bool IsClone(Transform t)
        {
            if (t == null) return false;
            for (int i = 0; i < clones.Count; i++)
                if (!clones[i].removed && clones[i].clone == t) return true;
            return false;
        }

        /// <summary>
        /// 選んだ複製を解除する。解除する複製を元にした複製（複製の複製）や、その中に作った複製も、
        /// 元が無くなって保存できなくなるので一緒に解除する。解除した数を返す
        /// </summary>
        public static int RemoveClones(IEnumerable<Transform> nodes)
        {
            List<CloneRec> recs = clones.Where(r => !r.removed && r.clone != null && nodes.Contains(r.clone)).ToList();
            if (recs.Count == 0) return 0;
            for (bool grew = true; grew; )
            {
                grew = false;
                foreach (CloneRec r in clones)
                {
                    if (r.removed || r.clone == null || recs.Contains(r)) continue;
                    if (recs.Any(x => (r.source != null && r.source.IsChildOf(x.clone)) || r.clone.IsChildOf(x.clone)))
                    {
                        recs.Add(r);
                        grew = true;
                    }
                }
            }
            foreach (CloneRec r in recs) Plugin.Logger.LogInfo($"[SME-CLONE] 複製を解除した: {r.clone.name}");
            HideClones(recs);
            PushUndo(new RemoveCloneCommand(recs));
            return recs.Count;
        }

        /// <summary>複製の解除。取り消しで写しを戻す</summary>
        private class RemoveCloneCommand : ICommand
        {
            private readonly List<CloneRec> recs;
            public RemoveCloneCommand(List<CloneRec> recs) { this.recs = recs; }
            public void Do() { Redo(); }
            public void Undo() { ShowClones(recs); }
            public void Redo() { HideClones(recs); }
        }

        /// <summary>保存する複製の一覧。作った順（複製の複製は、元の複製より後ろ）</summary>
        public static List<MapEditClone> BuildClones(MapTarget m, List<string> warnings)
        {
            var list = new List<MapEditClone>();
            if (m == null) return list;
            foreach (CloneRec r in clones)
            {
                if (r.removed || r.clone == null || r.target != m) continue;
                string[] names;
                int[] dups;
                if (r.source == null || IsRemoved(r.source) || !m.TryBuildPath(r.source, out names, out dups))
                {
                    warnings?.Add($"複製 '{r.clone.name}' の元の物が辿れない。保存しない");
                    continue;
                }
                list.Add(new MapEditClone { names = names, dups = dups, name = r.clone.name });
            }
            return list;
        }

        /// <summary>保存された複製を作る。編集を当てる前に呼ぶ。作った数を返す</summary>
        public static int CreateSavedClones(MapTarget m, IEnumerable<MapEditClone> saved, List<string> warnings)
        {
            int n = 0;
            foreach (MapEditClone c in saved)
            {
                Transform src;
                string err;
                Transform t = MapEditFormat.CreateClone(m.TopNodes, c, Exclude, s => Unbatcher.UnbatchNow(m, s), out src, out err);
                if (t == null) { warnings?.Add($"複製 '{c.name}' を作れない: {err}"); continue; }
                clones.Add(new CloneRec { target = m, source = src, clone = t });
                n++;
            }
            return n;
        }

        // ==================== 保存形式との変換 ====================

        /// <summary>今の編集を保存形式のエントリにする。アイテムのキーは今のシーン上のキー（＝ファイルに書かれるキー）</summary>
        public static List<MapEditEntry> BuildEntries(List<string> warnings)
        {
            Prune();
            var list = new List<MapEditEntry>();
            foreach (KeyValuePair<EditTarget, Dictionary<Transform, NodeEdit>> kv in edits)
            {
                EditTarget target = kv.Key;
                if (target is StudioTarget) continue;   // v0.10.0.0: 本体の値はバニラのシーンデータに入っている
                int key = target.ItemKey;
                if (target is ItemTarget && key < 0) continue;
                // v0.18.0.0: 削除して隠しているアイテム（取り消し待ち）の部品の編集は保存しない（アイテム自体もシーンに入らない）
                if (target is ItemTarget && Plugin.InStudio && !StudioUndo.IsRegistered(((ItemTarget)target).oci)) continue;

                foreach (NodeEdit e in kv.Value.Values)
                {
                    if (e.flags == EditFlags.None || e.t == null || IsRemoved(e.t)) continue;
                    string[] names;
                    int[] dups;
                    if (!target.TryBuildPath(e.t, out names, out dups))
                    {
                        warnings?.Add($"'{e.t.name}' は {target.Label} の中身として辿れない。保存しない");
                        continue;
                    }
                    list.Add(new MapEditEntry
                    {
                        itemKey = key,
                        names = names,
                        dups = dups,
                        flags = e.flags,
                        active = e.t.gameObject.activeSelf,
                        pos = e.t.localPosition,
                        rot = e.t.localRotation,
                        scl = e.t.localScale,
                        lightOn = MapEditFormat.GetLightOn(e.t)
                    });
                }
            }
            return list;
        }

        /// <summary>
        /// エントリを1つの対象に当てる。照合できないエントリはログに出して飛ばすだけ（ほかのエントリには影響しない）
        /// </summary>
        public static int ApplyEntries(EditTarget target, IEnumerable<MapEditEntry> entries, List<string> warnings)
        {
            if (target == null || !target.Alive) return 0;
            int applied = 0;
            foreach (MapEditEntry me in entries)
            {
                int failedAt;
                Transform t = target.Resolve(me, out failedAt);
                if (t == null)
                {
                    warnings?.Add($"{target.Label} の中に見つからない: {me.PathText}（{failedAt + 1} 段目）");
                    continue;
                }

                NodeEdit e = GetOrCreate(target, t);   // 当てる前の値を元の値として控える
                if ((me.flags & (EditFlags.Position | EditFlags.Rotation | EditFlags.Scale)) != 0) Unbatcher.Request(target, t);
                MapEditFormat.Apply(t, me);
                e.flags |= me.flags;
                applied++;
            }
            return applied;
        }
    }
}
