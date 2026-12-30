using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// v0.18.0.0: 整理の操作の取り消し・やり直し（2026-11-25 作者 依頼「エディタの操作として取り消せて当然のものは取り消せるように」）。
    /// 対象: スタジオの本体の複製・削除・名前の変更・親子の変更・フォルダを作る／まとめる、studioフォルダの操作、焼き込み照明の切り替え。
    /// 履歴はスタジオの UndoRedoManager（Z / Shift+Z。座標操作と同じ履歴に順番どおり積む）。本編では EditState の自前の履歴。
    ///
    /// **削除は消さずに隠す。** 本体を最上段へ外して（バニラの親子付けと同じ道。ワールドの位置を保つ）、GameObject を止め、
    /// ツリー・スタジオの登録（dicObjectCtrl・dicInfo・シーンの保存の一覧）から外す。こうするとシーンの保存に入らず、
    /// 画面にもワークスペースにも出ない。取り消しは登録を戻してバニラの親子付けで元の親の元の並びへ入れる。
    /// 同じ物（インスタンス）が戻るので、ほかのプラグインのデータ（MaterialEditor など）も、それより前の取り消しの履歴もそのまま効く。
    /// 作り直す方式（シーンの保存データから読み直す）だと、別のプラグインのデータと、前の履歴が指す物が失われる。
    ///
    /// 取り消せなくなった（履歴から落ちた）隠し物は、次のフレームにバニラの削除で本当に消す（ほかのプラグインにも削除が届く）。
    /// シーンの読み直し・初期化（Studio.InitScene）では、その前にバニラの一覧へ戻してバニラにまとめて片付けさせる。
    /// 同じ仕組みを、複製・新しいフォルダの取り消し（作ったものを隠す）にも使う。
    ///
    /// v0.19.1.0: ワークスペースの削除（Delete キー・ワークスペースの削除ボタン ＝ WorkspaceCtrl.OnClickDelete）も、
    /// Harmony の前置きでこの削除に差し替える（2026-11-30 作者）。パネルの削除ボタンは取り消せるなら1回押し
    /// </summary>
    internal static class StudioUndo
    {
        // ==================== 1件の履歴 ====================

        /// <summary>取り消しの単位の中の1手。Undo は逆順、Redo は順に呼ぶ</summary>
        internal interface IStep
        {
            void Undo();
            void Redo();
        }

        private class Command : ICommand
        {
            public readonly List<IStep> steps = new List<IStep>();
            public void Do() { Redo(); }
            public void Undo() { for (int i = steps.Count - 1; i >= 0; i--) Run(steps[i].Undo); AfterChange(); }
            public void Redo() { foreach (IStep s in steps) Run(s.Redo); AfterChange(); }

            private static void Run(Action a)
            {
                try { a(); }
                catch (Exception e) { Plugin.Logger.LogWarning($"[SME-UNDO] 取り消し・やり直しの途中で失敗: {e}"); }
            }
        }

        /// <summary>手を履歴に積む（もう実行してあるもの）。隠し物の持ち主を覚える</summary>
        private static void Push(List<IStep> steps)
        {
            if (steps == null || steps.Count == 0) return;
            var c = new Command();
            c.steps.AddRange(steps);
            foreach (IStep s in steps)
            {
                HiddenStep h = s as HiddenStep;
                if (h != null) { h.rec.owner = c; if (!records.Contains(h.rec)) records.Add(h.rec); }
            }
            EditState.PushUndo(c);
        }

        private static void AfterChange()
        {
            if (!Plugin.InStudio) return;
            Ctrl.RefreshHierachy();
        }

        // ==================== スタジオの部品 ====================

        private static Studio.Studio S { get { return Singleton<Studio.Studio>.Instance; } }
        private static TreeNodeCtrl Ctrl { get { return S.treeNodeCtrl; } }

        private static FieldInfo topField, undoField, redoField;

        /// <summary>ワークスペースの最上段の並び（TreeNodeCtrl.m_TreeNodeObject）</summary>
        private static List<TreeNodeObject> TopList()
        {
            if (topField == null) topField = typeof(TreeNodeCtrl).GetField("m_TreeNodeObject", BindingFlags.Instance | BindingFlags.NonPublic);
            return topField != null ? topField.GetValue(Ctrl) as List<TreeNodeObject> : null;
        }

        private static IEnumerable<ICommand> History()
        {
            if (undoField == null)
            {
                undoField = typeof(UndoRedoManager).GetField("undo", BindingFlags.Instance | BindingFlags.NonPublic);
                redoField = typeof(UndoRedoManager).GetField("redo", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            UndoRedoManager m = Singleton<UndoRedoManager>.Instance;
            if (m == null || undoField == null || redoField == null) return null;
            var u = undoField.GetValue(m) as Stack<ICommand>;
            var r = redoField.GetValue(m) as Stack<ICommand>;
            if (u == null || r == null) return null;
            return u.Concat(r);
        }

        /// <summary>そのノードの、兄弟の中での位置（最上段なら最上段の並びの中）</summary>
        private static int NodeIndex(TreeNodeObject node)
        {
            if (node == null) return -1;
            List<TreeNodeObject> list = node.parent != null ? node.parent.child : TopList();
            return list != null ? list.IndexOf(node) : -1;
        }

        /// <summary>ノードを兄弟の中の位置へ並べ直す（ワークスペースの表示の順）</summary>
        private static void MoveNode(TreeNodeObject node, int index)
        {
            if (node == null || index < 0) return;
            List<TreeNodeObject> list = node.parent != null ? node.parent.child : TopList();
            if (list == null || !list.Remove(node)) return;
            list.Insert(Mathf.Clamp(index, 0, list.Count), node);
        }

        /// <summary>親の保存データの子の並び（シーンに保存する順）。最上段なら null</summary>
        private static List<ObjectInfo> InfoList(ObjectCtrlInfo o)
        {
            ObjectCtrlInfo p = o != null ? o.parentInfo : null;
            if (p == null) return null;
            OCIFolder f = p as OCIFolder;
            if (f != null) return f.folderInfo.child;
            OCIItem i = p as OCIItem;
            if (i != null) return i.itemInfo.child;
            OCIChar c = p as OCIChar;
            if (c != null && c.oiCharInfo != null && c.oiCharInfo.child != null)
                foreach (List<ObjectInfo> l in c.oiCharInfo.child.Values)
                    if (l != null && l.Contains(o.objectInfo)) return l;
            return null;
        }

        private static int InfoIndex(ObjectCtrlInfo o)
        {
            List<ObjectInfo> l = InfoList(o);
            return l != null ? l.IndexOf(o.objectInfo) : -1;
        }

        private static void MoveInfo(ObjectCtrlInfo o, int index)
        {
            List<ObjectInfo> l = InfoList(o);
            if (l == null || index < 0 || !l.Remove(o.objectInfo)) return;
            l.Insert(Mathf.Clamp(index, 0, l.Count), o.objectInfo);
        }

        /// <summary>ノードとその下の全部（本体でないノード、たとえばキャラの骨の付け先も）</summary>
        private static List<TreeNodeObject> NodesUnder(TreeNodeObject node)
        {
            var list = new List<TreeNodeObject>();
            var stack = new Stack<TreeNodeObject>();
            if (node != null) stack.Push(node);
            while (stack.Count > 0)
            {
                TreeNodeObject n = stack.Pop();
                if (n == null) continue;
                list.Add(n);
                if (n.child != null) for (int i = n.child.Count - 1; i >= 0; i--) stack.Push(n.child[i]);
            }
            return list;
        }

        /// <summary>スタジオに登録されている本体か（隠しているものは false）</summary>
        public static bool IsRegistered(ObjectCtrlInfo o)
        {
            if (o == null || o.objectInfo == null || !Plugin.InStudio || S == null) return false;
            ObjectCtrlInfo r;
            return S.dicObjectCtrl.TryGetValue(o.objectInfo.dicKey, out r) && r == o;
        }

        /// <summary>隠す前に選択を外す。バニラの削除のあとと同じく、右の操作パネル（アイテム・キャラ・ライトの設定）も閉じる</summary>
        private static void Deselect()
        {
            Ctrl.SelectSingle(null, true);
            GuideObjectManager gm = Singleton<GuideObjectManager>.Instance;
            if (gm != null) gm.selectObject = null;
            if (S.manipulatePanelCtrl != null) S.manipulatePanelCtrl.OnDelete(null);   // 引数は見ていない（全部閉じる）
        }

        // ==================== 消さずに隠す ====================

        internal class HiddenRec
        {
            public ObjectCtrlInfo root;
            public bool hidden;
            public ICommand owner;
            // 隠したときの状態（隠すたびに取り直す）
            public List<ObjectCtrlInfo> all = new List<ObjectCtrlInfo>();
            public List<TreeNodeObject> nodes = new List<TreeNodeObject>();
            public readonly List<GameObject> gos = new List<GameObject>();   // 中の全部の本体の GameObject（親の下に入らないものもあるので1つずつ）
            public readonly List<bool> gosActive = new List<bool>();
            public TreeNodeObject parentNode;
            public int nodeIndex = -1, infoIndex = -1;
            public readonly List<GameObject> guides = new List<GameObject>();
            public readonly List<bool> guideActive = new List<bool>();
            public readonly List<Animator> animators = new List<Animator>();
            public readonly List<bool> keepState = new List<bool>();
        }

        /// <summary>履歴が持っている隠し物の記録（隠しているもの・取り消せば隠すもの）</summary>
        private static readonly List<HiddenRec> records = new List<HiddenRec>();

        /// <summary>
        /// 隠せるか。中にルート・カメラなど本体でないもの（SME の扱わないもの）があれば隠さない（消すならバニラの削除で取り消せない）
        /// </summary>
        public static bool CanHide(ObjectCtrlInfo o)
        {
            if (o == null || o.treeNodeObject == null || o.guideObject == null || o.guideObject.transformTarget == null) return false;
            // バニラが消させないもの・親から外させないものは隠さない（外せないと親の保存データに残る）
            if (!o.treeNodeObject.enableDelete) return false;
            if (o.treeNodeObject.parent != null && !o.treeNodeObject.enableChangeParent) return false;
            foreach (TreeNodeObject n in NodesUnder(o.treeNodeObject))
            {
                ObjectCtrlInfo ci;
                if (S.dicInfo.TryGetValue(n, out ci) && !StudioBody.IsBodyKind(ci)) return false;
            }
            return true;
        }

        /// <summary>
        /// v0.19.1.0: 選んだ本体の削除が取り消せるか（Delete と同じ判定）。パネルの削除ボタンを1回押しにするか2回押しにするかに使う
        /// </summary>
        public static bool CanUndoDelete(IEnumerable<ObjectCtrlInfo> bodies)
        {
            if (!Plugin.InStudio) return false;
            List<ObjectCtrlInfo> tops = StudioOrganize.TopMost(bodies);
            return tops.Count > 0 && tops.All(CanHide);
        }

        private static void AddGuide(HiddenRec h, GuideObject g)
        {
            if (g == null) return;
            h.guides.Add(g.gameObject);
            h.guideActive.Add(g.gameObject.activeSelf);
        }

        private static void Hide(HiddenRec h)
        {
            if (h.hidden || h.root == null || h.root.treeNodeObject == null) return;
            ObjectCtrlInfo r = h.root;
            TreeNodeObject node = r.treeNodeObject;

            h.nodes = NodesUnder(node);
            h.all = h.nodes.Select(n => { ObjectCtrlInfo ci; return S.dicInfo.TryGetValue(n, out ci) ? ci : null; }).Where(ci => ci != null).ToList();
            h.parentNode = node.parent;
            h.nodeIndex = NodeIndex(node);
            h.infoIndex = InfoIndex(r);

            // 最上段へ外す（バニラの道。OnDetach がワールドの位置を保ち、保存の一覧の最上段へ移す）
            if (h.parentNode != null)
            {
                Ctrl.SetParent(node, null);
                if (node.parent != null)
                {
                    Plugin.Logger.LogWarning($"[SME-UNDO] '{StudioBody.Name(r)}' を親から外せないので隠さない");
                    return;
                }
            }

            // 止める。中の本体も1つずつ（パーティクルのアイテムはフォルダの下に入らない: OnAttach の IsParticleArray）。
            // アニメーションの状態は止めても保つ（キャラの H モーションが頭から始まり直さないように）
            h.gos.Clear(); h.gosActive.Clear();
            h.animators.Clear(); h.keepState.Clear();
            foreach (ObjectCtrlInfo o in h.all)
            {
                GameObject go = o.guideObject != null && o.guideObject.transformTarget != null ? o.guideObject.transformTarget.gameObject : null;
                if (go == null || h.gos.Contains(go)) continue;
                h.gos.Add(go);
                h.gosActive.Add(go.activeSelf);
                foreach (Animator a in go.GetComponentsInChildren<Animator>(true))
                {
                    if (h.animators.Contains(a)) continue;
                    h.animators.Add(a);
                    h.keepState.Add(a.keepAnimatorControllerStateOnDisable);
                    a.keepAnimatorControllerStateOnDisable = true;
                }
            }
            foreach (GameObject go in h.gos) go.SetActive(false);
            // ガイド（選ぶための箱・キャラの FK/IK の玉など）は物の下にいないので別に止める
            h.guides.Clear(); h.guideActive.Clear();
            foreach (ObjectCtrlInfo o in h.all)
            {
                AddGuide(h, o.guideObject);
                OCIChar ch = o as OCIChar;
                if (ch != null)
                {
                    foreach (OCIChar.BoneInfo b in ch.listBones) AddGuide(h, b.guideObject);
                    foreach (OCIChar.IKInfo ik in ch.listIKTarget) AddGuide(h, ik.guideObject);
                    if (ch.lookAtInfo != null) AddGuide(h, ch.lookAtInfo.guideObject);
                }
                OCIItem it = o as OCIItem;
                if (it != null && it.listBones != null) foreach (OCIChar.BoneInfo b in it.listBones) AddGuide(h, b.guideObject);
            }
            foreach (GameObject g in h.guides) g.SetActive(false);

            // 登録から外す（保存・ワークスペース・SME のツリーに出さない）。キーは持ったまま（ほかの物に使われない）
            Studio.Studio.DeleteInfo(r.objectInfo, false);
            foreach (ObjectCtrlInfo o in h.all)
            {
                S.dicObjectCtrl.Remove(o.objectInfo.dicKey);
                S.dicInfo.Remove(o.treeNodeObject);
            }
            List<TreeNodeObject> top = TopList();
            if (top != null) top.Remove(node);
            foreach (TreeNodeObject n in h.nodes) if (n != null) n.gameObject.SetActive(false);
            h.hidden = true;
            StudioBody.Invalidate();
        }

        /// <summary>登録だけ戻す（最上段として）。見た目と親は Show が戻す</summary>
        private static void Register(HiddenRec h)
        {
            foreach (ObjectCtrlInfo o in h.all)
            {
                S.dicObjectCtrl[o.objectInfo.dicKey] = o;
                if (o.treeNodeObject != null) S.dicInfo[o.treeNodeObject] = o;
            }
            S.sceneInfo.dicObject[h.root.objectInfo.dicKey] = h.root.objectInfo;
            Ctrl.AddNode(h.root.treeNodeObject);
            StudioBody.Invalidate();
        }

        private static void Show(HiddenRec h)
        {
            if (!h.hidden) return;
            Register(h);
            for (int i = 0; i < h.guides.Count; i++) if (h.guides[i] != null) h.guides[i].SetActive(h.guideActive[i]);
            for (int i = h.gos.Count - 1; i >= 0; i--) if (h.gos[i] != null) h.gos[i].SetActive(h.gosActive[i]);
            for (int i = 0; i < h.animators.Count; i++) if (h.animators[i] != null) h.animators[i].keepAnimatorControllerStateOnDisable = h.keepState[i];
            h.hidden = false;

            TreeNodeObject node = h.root.treeNodeObject;
            if (h.parentNode != null) Ctrl.SetParent(node, h.parentNode);   // バニラの入れ方（OnAttach がワールドの位置を保って親の空間に直す）
            MoveNode(node, h.nodeIndex);
            MoveInfo(h.root, h.infoIndex);
            Ctrl.RefreshHierachy();   // ノードの出し入れ（開いている親の下なら出す）もここで
        }

        /// <summary>取り消せなくなった隠し物を、バニラの削除で本当に消す（ほかのプラグインにも削除が届く）</summary>
        private static void Purge(HiddenRec h)
        {
            if (!h.hidden) return;
            h.hidden = false;
            if (h.root.guideObject == null)
            {
                // ガイドが無い＝シーンの初期化で片付けられた後（InitScene の前に戻せなかった）。残りを捨てる
                foreach (GameObject go in h.gos) if (go != null) UnityEngine.Object.Destroy(go);
                foreach (TreeNodeObject n in h.nodes) if (n != null) UnityEngine.Object.Destroy(n.gameObject);
                return;
            }
            Register(h);
            Ctrl.DeleteNode(h.root.treeNodeObject);
            Ctrl.RefreshHierachy();
            Plugin.Logger.LogInfo($"[SME-UNDO] 取り消せなくなった削除を確定した: {StudioBody.Name(h.root)}（中のものを含め {h.all.Count} 個）");
        }

        /// <summary>毎フレーム（スタジオ）。履歴から落ちた記録を片付ける。隠したままのものは本当に消す</summary>
        public static void Update()
        {
            if (records.Count == 0) return;
            IEnumerable<ICommand> hist = History();
            if (hist == null) return;
            var live = new HashSet<ICommand>(hist);
            foreach (HiddenRec h in records.Where(r => r.owner == null || !live.Contains(r.owner)).ToList())
            {
                records.Remove(h);
                try { Purge(h); }
                catch (Exception e) { Plugin.Logger.LogWarning($"[SME-UNDO] 隠した物を消せなかった: {e}"); }
            }
        }

        /// <summary>t が隠している物（の中）なら true。SME の選択から外すのに使う</summary>
        public static bool IsHidden(Transform t)
        {
            if (records.Count == 0 || t == null) return false;
            foreach (HiddenRec h in records)
            {
                if (!h.hidden) continue;
                foreach (GameObject go in h.gos)
                    if (go != null && t.IsChildOf(go.transform)) return true;   // IsChildOf は自分自身でも true
            }
            return false;
        }

        /// <summary>
        /// シーンの読み直し・初期化の直前（Studio.InitScene の前置き）。隠し物をバニラの一覧へ戻し、バニラにまとめて片付けさせる
        /// （戻さないと、GameObject とワークスペースの行が残る）
        /// </summary>
        private static void BeforeInitScene()
        {
            foreach (HiddenRec h in records)
            {
                if (!h.hidden) continue;
                try
                {
                    Register(h);   // バニラが dicInfo からたどって GameObject を、最上段の並びからワークスペースの行を消す
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"[SME-UNDO] 初期化の前に隠した物を戻せなかった: {e.Message}"); }
                h.hidden = false;
            }
            records.Clear();
        }

        private static Harmony harmony;

        public static void Hook()
        {
            if (harmony != null || !Plugin.InStudio) return;
            harmony = Harmony.CreateAndPatchAll(typeof(Hooks), Plugin.GUID + ".undo");
        }

        private static class Hooks
        {
            [HarmonyPrefix, HarmonyPatch(typeof(Studio.Studio), nameof(Studio.Studio.InitScene))]
            private static void InitScenePrefix()
            {
                if (records.Count > 0) BeforeInitScene();
            }

            /// <summary>
            /// v0.19.1.0: ワークスペースの削除（Delete キーと、ワークスペースの削除ボタン。どちらもここに来る）も、
            /// SME の削除と同じ「隠して取り消せる削除」にする（2026-11-30 作者）。取り消せない選択（ルート・カメラ入り）はバニラのまま
            /// </summary>
            [HarmonyPrefix, HarmonyPatch(typeof(WorkspaceCtrl), nameof(WorkspaceCtrl.OnClickDelete))]
            private static bool OnClickDeletePrefix(WorkspaceCtrl __instance)
            {
                // SME のパネルの文字の欄に入力中の Delete キーは、文字を消すためのもの。物は消さない
                if (Input.GetKeyDown(KeyCode.Delete) && EditorPanel.TextFocused) return false;
                try { return !DeleteFromWorkspace(__instance); }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning($"[SME-UNDO] ワークスペースの削除を取り消せる削除にできなかった。バニラの削除にする: {e}");
                    return true;
                }
            }
        }

        /// <summary>ワークスペースで選んでいるものを、取り消せる削除で消す。消したら true（バニラの削除はしない）</summary>
        private static bool DeleteFromWorkspace(WorkspaceCtrl ws)
        {
            TreeNodeObject[] nodes = Ctrl.selectNodes;
            if (nodes == null || nodes.Length == 0) return false;
            var bodies = new List<ObjectCtrlInfo>();
            foreach (TreeNodeObject n in nodes)
            {
                if (n == null || !n.enableDelete) continue;   // バニラも消さないもの
                ObjectCtrlInfo o;
                // 本体でないもの（ルート・カメラなど）を選んでいれば、全部バニラの削除に任せる
                if (!S.dicInfo.TryGetValue(n, out o) || !StudioBody.IsBodyKind(o)) return false;
                bodies.Add(o);
            }
            if (!CanUndoDelete(bodies)) return false;
            bool undoable;
            int count = Delete(bodies, out undoable);
            ws.UpdateUI();   // バニラの削除のあとと同じく、ワークスペースのボタンを押せなくする
            Plugin.Logger.LogInfo($"[SME] ワークスペースの削除: {count} 個を削除した（Z で取り消せる）");
            return true;
        }

        /// <summary>隠す・出すの1手。deleted なら実行の向きが「隠す」（削除）、そうでなければ「出す」（複製・作成）</summary>
        private class HiddenStep : IStep
        {
            public readonly HiddenRec rec;
            private readonly bool deleted;
            public HiddenStep(HiddenRec rec, bool deleted) { this.rec = rec; this.deleted = deleted; }
            public void Undo() { if (deleted) Show(rec); else { Deselect(); Hide(rec); } }
            public void Redo() { if (deleted) { Deselect(); Hide(rec); } else Show(rec); }
        }

        // ==================== 削除・複製・フォルダ ====================

        /// <summary>
        /// 選んだ本体を消す（取り消せる）。中にルート・カメラがあるものが混じっていれば、今までどおりバニラの削除で消して
        /// 取り消しの履歴も消す（undoable が false）。消した数（一番上のもの）を返す
        /// </summary>
        public static int Delete(IEnumerable<ObjectCtrlInfo> bodies, out bool undoable)
        {
            List<ObjectCtrlInfo> tops = StudioOrganize.TopMost(bodies);
            undoable = tops.All(CanHide);
            if (tops.Count == 0) return 0;
            if (!undoable)
            {
                int n = StudioOrganize.Delete(tops);
                Singleton<UndoRedoManager>.Instance.Clear();
                return n;
            }
            Deselect();
            var steps = new List<IStep>();
            foreach (ObjectCtrlInfo o in tops)
            {
                var h = new HiddenRec { root = o };
                Hide(h);
                steps.Add(new HiddenStep(h, true));
            }
            Ctrl.RefreshHierachy();
            Push(steps);
            return tops.Count;
        }

        /// <summary>作ったもの（複製の写し・新しいフォルダ）を履歴に積む。取り消しで隠す</summary>
        public static void Created(IEnumerable<ObjectCtrlInfo> made)
        {
            Push(made.Where(o => o != null).Select(o => (IStep)new HiddenStep(new HiddenRec { root = o }, false)).ToList());
        }

        /// <summary>新しい空のフォルダ（取り消せる）</summary>
        public static OCIFolder NewFolder()
        {
            OCIFolder f = StudioOrganize.NewFolder();
            if (f != null) Created(new[] { f });
            return f;
        }

        /// <summary>新しいフォルダを作って、選んだものをまとめて入れる（StudioOrganize.MakeFolder と同じ。取り消せる）</summary>
        public static OCIFolder MakeFolder(IEnumerable<ObjectCtrlInfo> bodies, string name)
        {
            List<ObjectCtrlInfo> tops = StudioOrganize.TopMost(bodies);
            if (tops.Count == 0) return null;
            ObjectCtrlInfo common = StudioBody.Parent(tops[0]);
            if (tops.Any(o => StudioBody.Parent(o) != common)) common = null;

            Vector3 center = Vector3.zero;
            foreach (ObjectCtrlInfo o in tops) center += o.guideObject.transformTarget.position;
            center /= tops.Count;

            OCIFolder folder = StudioOrganize.NewFolder();
            if (folder == null) return null;
            if (!string.IsNullOrEmpty(name)) folder.name = name;
            folder.objectInfo.changeAmount.pos = center;   // 最上段なのでワールドの値
            folder.objectInfo.changeAmount.rot = Vector3.zero;

            var steps = new List<IStep> { new HiddenStep(new HiddenRec { root = folder }, false) };
            if (common != null) { MoveStep m = Reparent(folder, common); if (m != null) steps.Add(m); }
            foreach (ObjectCtrlInfo o in tops) { MoveStep m = Reparent(o, folder); if (m != null) steps.Add(m); }
            Push(steps);
            return folder;
        }

        // ==================== 親子 ====================

        private class MoveStep : IStep
        {
            public ObjectCtrlInfo o;
            public TreeNodeObject fromNode, toNode;
            public int fromIndex, toIndex, fromInfo, toInfo;
            public EditState.Snapshot before, after;

            public void Undo() { Apply(fromNode, fromIndex, fromInfo, before); }
            public void Redo() { Apply(toNode, toIndex, toInfo, after); }

            private void Apply(TreeNodeObject parent, int index, int info, EditState.Snapshot snap)
            {
                if (o == null || o.treeNodeObject == null) return;
                TreeNodeObject node = o.treeNodeObject;
                if (node.parent != parent) Ctrl.SetParent(node, parent);   // null なら最上段へ（バニラの外し方）
                MoveNode(node, index);
                MoveInfo(o, info);
                EditState.Restore(snap);   // 端数を消し、SME の編集の記録（元の値）も戻す
            }
        }

        /// <summary>1つを parent の下へ（null なら最上段へ）。動いたらその手を返す（まだ積まない）</summary>
        private static MoveStep Reparent(ObjectCtrlInfo o, ObjectCtrlInfo parent)
        {
            if (o == null || o.treeNodeObject == null) return null;
            Transform t = o.guideObject.transformTarget;
            var m = new MoveStep
            {
                o = o,
                fromNode = o.treeNodeObject.parent,
                fromIndex = NodeIndex(o.treeNodeObject),
                fromInfo = InfoIndex(o),
                before = EditState.Capture(StudioTarget.Instance, t)
            };
            if (!StudioOrganize.SetParent(o, parent)) return null;
            m.toNode = o.treeNodeObject.parent;
            m.toIndex = NodeIndex(o.treeNodeObject);
            m.toInfo = InfoIndex(o);
            m.after = EditState.Capture(StudioTarget.Instance, t);
            return m;
        }

        /// <summary>まとめて parent の下へ（取り消せる）。付け替えた数を返す</summary>
        public static int SetParentAll(IEnumerable<ObjectCtrlInfo> children, ObjectCtrlInfo parent)
        {
            var steps = new List<IStep>();
            foreach (ObjectCtrlInfo c in StudioOrganize.TopMost(children))
            {
                MoveStep m = Reparent(c, parent);
                if (m != null) steps.Add(m);
            }
            Push(steps);
            return steps.Count;
        }

        // ==================== 名前 ====================

        private class NameStep : IStep
        {
            public ObjectCtrlInfo o;
            public string before, after;   // アイテム・キャラは "" で元の名前
            public void Undo() { StudioOrganize.Rename(o, before); }
            public void Redo() { StudioOrganize.Rename(o, after); }
        }

        /// <summary>今の名前（アイテム・キャラで SME の名前が無ければ ""）</summary>
        private static string NameOf(ObjectCtrlInfo o)
        {
            OCIFolder f = o as OCIFolder;
            if (f != null) return f.name;
            return StudioOrganize.IsRenamed(o) ? StudioBody.Name(o) : "";
        }

        /// <summary>名前を変える（取り消せる）。空ならアイテム・キャラは元の名前に戻す</summary>
        public static void Rename(ObjectCtrlInfo o, string name)
        {
            if (o == null) return;
            string before = NameOf(o);
            StudioOrganize.Rename(o, name);
            string after = NameOf(o);
            if (before != after) Push(new List<IStep> { new NameStep { o = o, before = before, after = after } });
        }

        // ==================== studioフォルダ（マップの物の仮のフォルダ） ====================

        private class LayoutStep : IStep
        {
            public MapLayout.State before, after;
            public void Undo() { MapLayout.RestoreState(before); }
            public void Redo() { MapLayout.RestoreState(after); }
        }

        /// <summary>studioフォルダの操作の前に取り、操作のあとで EndLayout に渡す</summary>
        public static MapLayout.State BeginLayout() { return MapLayout.CaptureState(); }

        public static void EndLayout(MapLayout.State before)
        {
            if (before == null) return;
            MapLayout.State after = MapLayout.CaptureState();
            if (after.Same(before)) return;
            Push(new List<IStep> { new LayoutStep { before = before, after = after } });
        }

        // ==================== 焼き込み照明 ====================

        private class LightmapStep : IStep
        {
            public MapTarget map;
            public bool before, after;
            public void Undo() { if (map != null && map.Alive) map.info.noLightmap = before; }   // Unbatcher.Update が実際に外す・戻す
            public void Redo() { if (map != null && map.Alive) map.info.noLightmap = after; }
        }

        public static void SetNoLightmap(MapTarget map, bool v)
        {
            if (map == null || map.info.noLightmap == v) return;
            bool before = map.info.noLightmap;
            map.info.noLightmap = v;
            Push(new List<IStep> { new LightmapStep { map = map, before = before, after = v } });
        }
    }
}
