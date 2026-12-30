using System.Collections.Generic;
using System.Linq;
using HS2MapEdit;
using KKAPI.Studio;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// 編集の対象。アイテム（アイテム形式のマップ）とマップ（スタジオのマップのシーン）を同じ UI で扱うための抽象。
    /// ツリーの最上段・パスの作り方・照合の仕方だけが違う。
    /// </summary>
    internal abstract class EditTarget
    {
        public abstract string Label { get; }

        /// <summary>対象がまだ生きているか（アイテムの削除・マップの切替で false）</summary>
        public abstract bool Alive { get; }

        /// <summary>ツリーの最上段に並べるノード</summary>
        public abstract IList<Transform> TopNodes { get; }

        /// <summary>このノードが対象の中身か（ツリーの最上段より下にあるか、最上段そのものか）</summary>
        public virtual bool Contains(Transform t)
        {
            if (t == null) return false;
            IList<Transform> tops = TopNodes;
            for (Transform p = t; p != null; p = p.parent)
            {
                if (tops.Contains(p)) return true;
                if (EditState.IsForeign(p) && !IsOwnRoot(p)) return false;   // 別のスタジオオブジェクトに入った
            }
            return false;
        }

        protected virtual bool IsOwnRoot(Transform t) { return false; }

        public abstract bool TryBuildPath(Transform t, out string[] names, out int[] dups);

        public abstract Transform Resolve(MapEditEntry e, out int failedAt);

        /// <summary>保存形式のエントリの itemKey。マップは -1</summary>
        public abstract int ItemKey { get; }

        /// <summary>アイテムなら OCIItem（FK・オプションの判定に使う）</summary>
        public virtual OCIItem Item { get { return null; } }

        public string PathText(Transform t)
        {
            string[] n;
            int[] d;
            return TryBuildPath(t, out n, out d) ? new MapEditEntry { names = n, dups = d }.PathText : (t != null ? t.name : "");
        }
    }

    /// <summary>アイテム。起点はアイテムのルート（OCIItem.objectItem）で、ルート自身は含まない</summary>
    internal class ItemTarget : EditTarget
    {
        public readonly OCIItem oci;

        public ItemTarget(OCIItem oci) { this.oci = oci; }

        public Transform Root { get { return oci != null && oci.objectItem != null ? oci.objectItem.transform : null; } }

        public override string Label { get { return $"アイテム: {oci?.treeNodeObject?.textName}"; } }

        public override bool Alive { get { return Root != null; } }

        public override IList<Transform> TopNodes
        {
            get { Transform r = Root; return r != null ? EditState.ChildrenOf(r).ToList() : new List<Transform>(); }
        }

        protected override bool IsOwnRoot(Transform t) { return t == Root; }

        public override bool TryBuildPath(Transform t, out string[] names, out int[] dups)
        {
            return MapEditFormat.TryBuildPath(Root, t, EditState.Exclude, out names, out dups);
        }

        public override Transform Resolve(MapEditEntry e, out int failedAt)
        {
            failedAt = 0;
            Transform r = Root;
            return r != null ? MapEditFormat.Resolve(r, e.names, e.dups, EditState.Exclude, out failedAt) : null;
        }

        public override int ItemKey { get { return oci != null ? oci.GetSceneId() : -1; } }

        public override OCIItem Item { get { return oci; } }
    }

    /// <summary>
    /// スタジオに置いたアイテムとフォルダの「本体」（v0.10.0.0、2026-11-02 作者 の方針）。
    /// バニラのワークスペースを開かずに、マップの物と同じパッド・ツリー・クリックで扱うための対象。
    /// ノードは各オブジェクトの Transform（guideObject.transformTarget）。**値はバニラの ChangeAmount に書く**（StudioBody）。
    /// Transform に直接書くとスタジオに上書きされて戻るうえ、シーンにも保存されない。
    /// 保存はバニラのシーンデータが受け持つので、SME の保存形式には入れない（EditState.BuildEntries で飛ばす）
    /// </summary>
    internal class StudioTarget : EditTarget
    {
        public static readonly StudioTarget Instance = new StudioTarget();

        private StudioTarget() { }

        public override string Label { get { return "スタジオアイテム"; } }

        public override bool Alive { get { return Plugin.InStudio && Singleton<Studio.Studio>.Instance != null; } }

        public override IList<Transform> TopNodes
        {
            get { return StudioBody.Roots().Select(o => o.guideObject.transformTarget).Where(t => t != null).ToList(); }
        }

        /// <summary>
        /// アイテム・フォルダ・ライト・キャラ（v0.16.0.0）の本体の下にあれば中身。本体でないスタジオオブジェクトに入ったら外す。
        /// フォルダなら配下のアイテム全部、アイテムならそれにぶら下げたアイテムも含む（一緒に動くもの）
        /// </summary>
        public override bool Contains(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                if (StudioBody.Of(p) != null) return true;
                if (EditState.IsForeign(p)) return false;
            }
            return false;
        }

        /// <summary>表示用のパス（ワークスペースの親子の名前）。本体でなければ false</summary>
        public override bool TryBuildPath(Transform t, out string[] names, out int[] dups)
        {
            ObjectCtrlInfo o = StudioBody.Of(t);
            var list = new List<string>();
            for (ObjectCtrlInfo p = o; p != null; p = StudioBody.Parent(p)) list.Insert(0, StudioBody.Name(p));
            names = list.ToArray();
            dups = new int[names.Length];
            return o != null;
        }

        public override Transform Resolve(MapEditEntry e, out int failedAt) { failedAt = 0; return null; }

        /// <summary>保存しないので使わない。マップ（-1）と紛れないよう別の値にしておく</summary>
        public override int ItemKey { get { return -2; } }
    }

    /// <summary>
    /// スタジオのアイテム・フォルダの本体への読み書き（v0.10.0.0）。
    /// **書き込みは ChangeAmount 経由。** バニラの GuideObject が ChangeAmount の変更を受けて Transform に流す
    /// （pos・rot は setter の中で即座に、拡縮は GuideObject.LateUpdate で）。
    /// 子の拡縮は親の拡縮を打ち消す作り（calcScale: lossyScale ＝ ChangeAmount.scale）なので、拡縮はワールドの値で持つ。
    /// フォルダは拡縮できない（AddObjectFolder が enableScale = false にする）
    /// </summary>
    internal static class StudioBody
    {
        private static readonly Dictionary<Transform, ObjectCtrlInfo> byTransform = new Dictionary<Transform, ObjectCtrlInfo>();
        private static int frame = -1;

        /// <summary>
        /// v0.12.0.0: ライトも本体に入れる（移動・回転だけ。拡縮はバニラも許さない: AddObjectLight が enableScale = false）。
        /// ライト特有の値（色・強さ・範囲など）はバニラの編集に任せる（2026-11-03 作者）。
        /// v0.16.0.0: キャラも本体に入れる（2026-11-22 作者。家具の高さ合わせ用に、体位ごとのテンプレートを作るため）。
        /// **キャラは位置（X・Y・Z）と縦軸（ワールドの Y）の回転だけ。** 横軸の回転と拡縮は、かえって編集ミスのもとなのでさせない（同 作者）。
        /// v0.16.1.0: フォルダに入れる・出すはできる（2026-11-23 作者: テンプレート用のキャラをフォルダにまとめて管理したい）。
        /// キャラの下には何も入れない（バニラもキャラのノードに子を持たせない: enableAddChild = false）。
        /// v0.17.0.0: 座標操作のほかは、複製・削除・名前の変更もアイテムと同じに扱う（2026-11-23 作者）
        /// </summary>
        public static bool IsBodyKind(ObjectCtrlInfo o) { return o is OCIItem || o is OCIFolder || o is OCILight || o is OCIChar; }

        /// <summary>
        /// v0.16.0.0: 縦軸の回転だけ許すもの（キャラ）。拡縮もしない。
        /// v0.17.0.0: キャラの入ったフォルダは外した（v0.16.1.0 ではフォルダも縦軸の回転だけ・拡縮なしにしていた）。
        /// フォルダはアイテムと同じに回し・拡縮し、中のキャラは位置と縦軸の向きだけが変わる（StudioGroup.Upright、StudioGroup.Scale）
        /// </summary>
        public static bool YawOnly(ObjectCtrlInfo o) { return o is OCIChar; }

        /// <summary>v0.18.0.0: 登録が変わった（隠した・戻した）ので、同じフレームでも引き直させる</summary>
        public static void Invalidate() { frame = -1; }

        private static void Refresh()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            byTransform.Clear();
            Studio.Studio s = Plugin.InStudio ? Singleton<Studio.Studio>.Instance : null;
            if (s == null || s.dicObjectCtrl == null) return;
            foreach (ObjectCtrlInfo o in s.dicObjectCtrl.Values)
            {
                if (!IsBodyKind(o) || o.guideObject == null || o.guideObject.transformTarget == null) continue;
                byTransform[o.guideObject.transformTarget] = o;
            }
        }

        /// <summary>その Transform がアイテム・フォルダの本体なら、その ObjectCtrlInfo。違えば null</summary>
        public static ObjectCtrlInfo Of(Transform t)
        {
            if (t == null) return null;
            Refresh();
            ObjectCtrlInfo o;
            return byTransform.TryGetValue(t, out o) ? o : null;
        }

        /// <summary>v0.16.0.0: t を含む一番近い本体（自分自身も含む）。クリックで当たった Renderer がキャラのものかを見る</summary>
        public static ObjectCtrlInfo Owner(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                ObjectCtrlInfo o = Of(p);
                if (o != null) return o;
            }
            return null;
        }

        /// <summary>t を含む一番近いアイテムの本体（自分自身も含む）。クリックで当たった Renderer からアイテムを引く</summary>
        public static OCIItem OwnerItem(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                OCIItem item = Of(p) as OCIItem;
                if (item != null) return item;
            }
            return null;
        }

        private static ObjectCtrlInfo InfoOf(TreeNodeObject node)
        {
            Studio.Studio s = Singleton<Studio.Studio>.Instance;
            ObjectCtrlInfo o;
            return node != null && s != null && s.dicInfo != null && s.dicInfo.TryGetValue(node, out o) ? o : null;
        }

        /// <summary>ワークスペースの親（本体だけ）。親が本体でないものなら null（v0.16.0.0 からキャラは本体。キャラはバニラが子を持たせない: enableAddChild = false）</summary>
        public static ObjectCtrlInfo Parent(ObjectCtrlInfo o)
        {
            ObjectCtrlInfo p = o != null && o.treeNodeObject != null ? InfoOf(o.treeNodeObject.parent) : null;
            return IsBodyKind(p) ? p : null;
        }

        /// <summary>ワークスペースの子のうち本体のもの。並びはワークスペースのとおり</summary>
        public static IEnumerable<ObjectCtrlInfo> Children(ObjectCtrlInfo o)
        {
            if (o == null || o.treeNodeObject == null || o.treeNodeObject.child == null) yield break;
            foreach (TreeNodeObject c in o.treeNodeObject.child)
            {
                ObjectCtrlInfo ci = InfoOf(c);
                if (IsBodyKind(ci) && ci.guideObject != null && ci.guideObject.transformTarget != null) yield return ci;
            }
        }

        /// <summary>
        /// ツリーの最上段に出す本体。ワークスペースの最上段のものと、親が本体でないもの。
        /// 並びはワークスペースの表示順
        /// </summary>
        public static IEnumerable<ObjectCtrlInfo> Roots()
        {
            Refresh();
            return byTransform.Values.Where(o => Parent(o) == null && o.treeNodeObject != null)
                              .OrderBy(o => o.treeNodeObject.transform.GetSiblingIndex()).ToList();
        }

        public static string Name(ObjectCtrlInfo o)
        {
            return o != null && o.treeNodeObject != null ? o.treeNodeObject.textName : "";
        }

        /// <summary>拡縮できるか。v0.16.0.0: キャラはバニラでは拡縮できるが、SME ではさせない</summary>
        public static bool CanScale(ObjectCtrlInfo o) { return o != null && !(o is OCIChar) && o.guideObject != null && o.guideObject.enableScale; }

        /// <summary>表示はワークスペースの目のボタンと同じもの（Renderer を切る。GameObject は止めない）</summary>
        public static bool GetVisible(ObjectCtrlInfo o) { return o.treeNodeObject == null || o.treeNodeObject.visible; }

        public static void SetVisible(ObjectCtrlInfo o, bool v) { if (o.treeNodeObject != null) o.treeNodeObject.SetVisible(v); }

        /// <summary>v は t の親から見た位置（EditState の約束）。親とつながっていない（nonconnect）ものは GuideObject の親の空間へ直す</summary>
        public static void SetLocalPosition(ObjectCtrlInfo o, Transform t, Vector3 v)
        {
            GuideObject g = o.guideObject;
            if (g.parent != null && g.nonconnect)
            {
                Vector3 world = t.parent != null ? t.parent.TransformPoint(v) : v;
                o.objectInfo.changeAmount.pos = g.parent.InverseTransformPoint(world);
            }
            else o.objectInfo.changeAmount.pos = v;
        }

        public static void SetLocalRotation(ObjectCtrlInfo o, Transform t, Quaternion v)
        {
            GuideObject g = o.guideObject;
            if (g.parent != null && g.nonconnect)
            {
                Quaternion world = t.parent != null ? t.parent.rotation * v : v;
                o.objectInfo.changeAmount.rot = (Quaternion.Inverse(g.parent.rotation) * world).eulerAngles;
            }
            else o.objectInfo.changeAmount.rot = v.eulerAngles;
        }

        /// <summary>
        /// v は t の localScale として欲しい値。calcScale のものは ChangeAmount.scale がワールドの拡縮なので、親の拡縮を掛けて渡す。
        /// Transform への反映は GuideObject.LateUpdate まで遅れるので、ここでも書いておく（パッドが同じフレームで中心を合わせ直すため）
        /// </summary>
        public static void SetLocalScale(ObjectCtrlInfo o, Transform t, Vector3 v)
        {
            if (!CanScale(o)) return;
            GuideObject g = o.guideObject;
            Vector3 parent = t.parent != null && g.calcScale ? t.parent.lossyScale : Vector3.one;
            o.objectInfo.changeAmount.scale = Vector3.Scale(v, parent);
            t.localScale = v;
        }
    }

    /// <summary>
    /// スタジオのマップ。起点はマップのシーンのルート群。
    /// **Studio.Map.MapRoot は「シーンのルートの先頭」にすぎない**（OnLoadAfter が GetRootGameObjects()[0] を入れる。
    /// hooh のマップなら Bakery の残骸 '!ftraceLightmaps' になる）。なので MapRoot が属するシーンのルート全部を使う。
    /// 本編の CMD が読み込むマップのシーンのルート群と同じになる。
    /// </summary>
    internal class MapTarget : EditTarget
    {
        /// <summary>マップの切替の検知用。MapRoot が変わったら別のマップ</summary>
        public readonly GameObject mapRoot;
        public readonly MapEditMapInfo info;
        private List<Transform> roots;

        public MapTarget(GameObject mapRoot, MapEditMapInfo info)
        {
            this.mapRoot = mapRoot;
            this.info = info;
        }

        public override string Label { get { return $"マップ: {info.name}"; } }

        public override bool Alive { get { return mapRoot != null; } }

        public override IList<Transform> TopNodes
        {
            get
            {
                if (roots == null || roots.Any(r => r == null))
                    roots = mapRoot != null
                        ? mapRoot.scene.GetRootGameObjects().Select(g => g.transform).Where(t => !EditState.IsForeign(t)).ToList()
                        : new List<Transform>();
                return roots;
            }
        }

        public override bool TryBuildPath(Transform t, out string[] names, out int[] dups)
        {
            return MapEditFormat.TryBuildPathFromRoots(TopNodes, t, EditState.Exclude, out names, out dups);
        }

        public override Transform Resolve(MapEditEntry e, out int failedAt)
        {
            return MapEditFormat.ResolveFromRoots(TopNodes, e.names, e.dups, EditState.Exclude, out failedAt);
        }

        public override int ItemKey { get { return -1; } }

        /// <summary>CMD の空のベースマップの名前（MapKey）</summary>
        public const string BlankStageName = "[CMD] Blank Stage";

        /// <summary>
        /// 本編の H シーンで、マップが Blank Stage か（v0.9.1.0）。
        /// Blank Stage の上ではエディタを使わせない（2026-10-28 作者。カスタムマップのシーンの編集はスタジオで）
        /// </summary>
        public static bool OnBlankStage()
        {
            if (Plugin.InStudio || !Manager.HSceneManager.isHScene) return false;
            MapInfo.Param p = Manager.BaseMap.Info;
            return p != null && p.MapNames != null && p.MapNames.Count > 0 && p.MapNames[0] == BlankStageName;
        }

        /// <summary>
        /// 今のマップのルート（切替の検知に使う）。読み込まれていなければ null。
        /// v0.8.0.0: 本編では H シーンの元のマップ（Manager.BaseMap）。H シーンの外では null。
        /// v0.9.1.0: Blank Stage でも null（編集の対象にしない。CMD の設定のマップの編集も当てない）
        /// </summary>
        public static GameObject CurrentRoot()
        {
            if (!Plugin.InStudio)
            {
                if (!Manager.HSceneManager.isHScene || Manager.BaseMap.isMapLoading || OnBlankStage()) return null;
                return Manager.BaseMap.mapRoot;
            }
            Studio.Map map = Singleton<Studio.Map>.Instance;
            if (map == null || map.isLoading) return null;
            return map.MapRoot;
        }

        /// <summary>今のマップ。読み込まれていなければ null</summary>
        public static MapTarget Current()
        {
            GameObject root = CurrentRoot();
            if (root == null) return null;
            if (!Plugin.InStudio)
            {
                // 本編のマップは MapInfo.Param で表す。no は BaseMap の番号（スタジオのマップ番号とは別の表）
                var gi = new MapEditMapInfo { no = Manager.BaseMap.no };
                MapInfo.Param p = Manager.BaseMap.Info;
                if (p != null)
                {
                    gi.name = p.MapNames != null && p.MapNames.Count > 0 ? p.MapNames[0] ?? "" : "";
                    gi.bundle = p.AssetBundleName ?? "";
                    gi.asset = p.AssetName ?? "";
                }
                return new MapTarget(root, gi);
            }

            Studio.Map map = Singleton<Studio.Map>.Instance;
            var info = new MapEditMapInfo { no = map.no };
            Studio.Info si = Singleton<Studio.Info>.Instance;
            Info.MapLoadInfo li;
            if (si != null && si.dicMapLoadInfo != null && si.dicMapLoadInfo.TryGetValue(map.no, out li) && li != null)
            {
                info.name = li.name ?? "";
                info.bundle = li.bundlePath ?? "";
                info.asset = li.fileName ?? "";
            }
            return new MapTarget(map.MapRoot, info);
        }
    }
}
