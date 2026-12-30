using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// スタジオのアイテム・フォルダの整理（v0.11.0.0、段階2）。名前の変更・親子付け・フォルダを作ってまとめる。
    ///
    /// 親子付けはバニラのワークスペースと同じ TreeNodeCtrl.SetParent を通す。
    /// その先の Studio.OnParentage → OCIFolder/OCIItem.OnAttach が Transform を付け替え、
    /// ワールドの位置・回転を保ったまま ChangeAmount を新しい親の空間に直す。外すときは OnDetach が同じことをする。
    ///
    /// 名前: フォルダはバニラが名前を保存する（OIFolderInfo.name）。**アイテムの名前はバニラでは保存されない**
    /// （ワークスペースの名前はアイテムの一覧の表示名から毎回作る）ので、SME の保存に dicKey → 名前で持つ。
    /// v0.17.0.0: キャラも同じ（バニラはキャラカードの名前を毎回出す）。変えるのはワークスペースの表示だけで、キャラカードの名前は触らない
    /// </summary>
    internal static class StudioOrganize
    {
        /// <summary>SME で付けたアイテム・キャラの名前。シーンの保存に入れる</summary>
        private static readonly Dictionary<ObjectCtrlInfo, string> names = new Dictionary<ObjectCtrlInfo, string>();

        private static TreeNodeCtrl Ctrl { get { return Singleton<Studio.Studio>.Instance.treeNodeCtrl; } }

        // ==================== 名前 ====================

        /// <summary>SME が名前を持つ種類（フォルダはバニラが持つ。ライトはバニラが決める）</summary>
        private static bool Nameable(ObjectCtrlInfo o) { return o is OCIItem || o is OCIChar; }

        /// <summary>
        /// 消えたものと、SME の知らないうちに表示が変わったもの（キャラの差し替えでバニラがキャラカードの名前に戻す）を忘れる
        /// </summary>
        private static void Prune()
        {
            names.Where(kv => kv.Key == null || kv.Key.objectInfo == null || kv.Key.treeNodeObject == null
                              || kv.Key.treeNodeObject.textName != kv.Value)
                 .Select(kv => kv.Key).ToList().ForEach(o => names.Remove(o));
        }

        public static bool IsRenamed(ObjectCtrlInfo o)
        {
            Prune();
            return o != null && names.ContainsKey(o);
        }

        /// <summary>名前を変える。アイテム・キャラで空の名前なら元の名前（一覧の表示名・キャラカードの名前）に戻す</summary>
        public static void Rename(ObjectCtrlInfo o, string name)
        {
            name = (name ?? "").Trim();
            OCIFolder folder = o as OCIFolder;
            if (folder != null)
            {
                if (name.Length > 0) folder.name = name;   // OIFolderInfo とワークスペースの表示を両方変える
                return;
            }
            if (!Nameable(o) || o.treeNodeObject == null) return;
            if (name.Length == 0 || name == DefaultName(o))
            {
                names.Remove(o);
                o.treeNodeObject.textName = DefaultName(o);
            }
            else
            {
                names[o] = name;
                o.treeNodeObject.textName = name;
            }
        }

        /// <summary>
        /// 元の名前（バニラがワークスペースに出す名前）。アイテムは一覧の表示名、キャラはキャラカードの名前（OCIChar.ChangeChara と同じ）
        /// </summary>
        public static string DefaultName(ObjectCtrlInfo o)
        {
            OCIChar ch = o as OCIChar;
            if (ch != null)
                return ch.charInfo != null && ch.charInfo.chaFile != null && ch.charInfo.chaFile.parameter != null
                     ? ch.charInfo.chaFile.parameter.fullname
                     : ch.treeNodeObject != null ? ch.treeNodeObject.textName : "";
            OCIItem item = o as OCIItem;
            OIItemInfo ii = item != null ? item.itemInfo : null;
            Info info = Singleton<Info>.Instance;
            Dictionary<int, Dictionary<int, Info.ItemLoadInfo>> byCategory;
            Dictionary<int, Info.ItemLoadInfo> byNo;
            Info.ItemLoadInfo li;
            if (ii != null && info != null && info.dicItemLoadInfo != null
                && info.dicItemLoadInfo.TryGetValue(ii.group, out byCategory)
                && byCategory.TryGetValue(ii.category, out byNo)
                && byNo.TryGetValue(ii.no, out li) && li != null)
                return li.name;
            return o != null && o.treeNodeObject != null ? o.treeNodeObject.textName : "";
        }

        /// <summary>保存用。生きているアイテム・キャラの dicKey → 名前</summary>
        public static Dictionary<int, string> BuildItemNames()
        {
            Prune();
            // v0.18.0.0: 削除して隠しているもの（取り消し待ち）はシーンに入らないので名前も書かない
            return names.Where(kv => StudioUndo.IsRegistered(kv.Key)).ToDictionary(kv => kv.Key.objectInfo.dicKey, kv => kv.Value);
        }

        /// <summary>読込用。保存時の dicKey で引いたアイテム・キャラに名前を当てる。当てた数を返す</summary>
        public static int ApplyItemNames(Dictionary<int, string> saved, IDictionary<int, ObjectCtrlInfo> items)
        {
            int n = 0;
            if (saved == null || items == null) return 0;
            foreach (KeyValuePair<int, string> kv in saved)
            {
                ObjectCtrlInfo o;
                if (!items.TryGetValue(kv.Key, out o) || !Nameable(o) || o.treeNodeObject == null || string.IsNullOrEmpty(kv.Value)) continue;
                names[o] = kv.Value;
                o.treeNodeObject.textName = kv.Value;
                n++;
            }
            return n;
        }

        /// <summary>コピーされたアイテム・キャラに、元の名前を写す</summary>
        public static void CopyName(int srcKey, ObjectCtrlInfo dst)
        {
            if (!Nameable(dst) || dst.treeNodeObject == null) return;
            ObjectCtrlInfo src = names.Keys.FirstOrDefault(o => o != null && o.objectInfo != null && o.objectInfo.dicKey == srcKey);
            if (src == null) return;
            names[dst] = names[src];
            dst.treeNodeObject.textName = names[src];
        }

        public static void Forget(ObjectCtrlInfo o)
        {
            if (o != null) names.Remove(o);
        }

        public static void Clear() { names.Clear(); }

        // ==================== 親子 ====================

        /// <summary>同じ選択に祖先も入っているものを除く（親ごと動くので、子だけ付け替えると親子が崩れる）</summary>
        public static List<ObjectCtrlInfo> TopMost(IEnumerable<ObjectCtrlInfo> bodies)
        {
            var set = new HashSet<ObjectCtrlInfo>(bodies.Where(o => o != null));
            return set.Where(o =>
            {
                for (ObjectCtrlInfo p = StudioBody.Parent(o); p != null; p = StudioBody.Parent(p))
                    if (set.Contains(p)) return false;
                return true;
            }).ToList();
        }

        /// <summary>child を parent の下へ（parent が null なら最上段へ）。バニラが断ったら false</summary>
        public static bool SetParent(ObjectCtrlInfo child, ObjectCtrlInfo parent)
        {
            if (child == null || child.treeNodeObject == null) return false;
            if (parent == child) return false;
            for (ObjectCtrlInfo p = parent; p != null; p = StudioBody.Parent(p))
                if (p == child) return false;   // 自分の子孫の下には入れられない
            TreeNodeObject before = child.treeNodeObject.parent;
            Ctrl.SetParent(child.treeNodeObject, parent != null ? parent.treeNodeObject : null);
            if (child.treeNodeObject.parent == before) return false;
            EditState.ForgetBodies(new[] { child.guideObject.transformTarget });   // 元の値は前の親の空間なので捨てる
            return true;
        }

        // v0.18.0.0: まとめて付け替える SetParentAll は StudioUndo.SetParentAll へ（1つずつ取り消しの手を作る）

        // ==================== 選択・作成・複製・削除（v0.12.0.0） ====================

        private static readonly MethodInfo addSelectNode =
            typeof(TreeNodeCtrl).GetMethod("AddSelectNode", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>スタジオのワークスペースで選ぶ。先頭がスタジオの1件目（バニラの数値欄が指すもの）</summary>
        public static void SelectInStudio(IList<ObjectCtrlInfo> bodies)
        {
            List<ObjectCtrlInfo> list = bodies.Where(o => o != null && o.treeNodeObject != null).ToList();
            if (list.Count == 0) return;
            Ctrl.SelectSingle(list[0].treeNodeObject, false);
            if (addSelectNode != null)
                for (int i = 1; i < list.Count; i++) addSelectNode.Invoke(Ctrl, new object[] { list[i].treeNodeObject, true });
        }

        /// <summary>空のフォルダを作る（置き場所はバニラの「フォルダ」ボタンと同じ）</summary>
        public static OCIFolder NewFolder()
        {
            return AddObjectFolder.Add();
        }

        /// <summary>
        /// バニラの複製（ワークスペースの「複製」と同じ Studio.Duplicate）。親子はそのまま、写しは元と同じ親の下に入る。
        /// 祖先も選んでいるものは親ごと写るので除く。できた写し（の一番上）を返す
        /// </summary>
        public static List<ObjectCtrlInfo> Duplicate(IEnumerable<ObjectCtrlInfo> bodies)
        {
            List<ObjectCtrlInfo> tops = TopMost(bodies);
            Studio.Studio s = Singleton<Studio.Studio>.Instance;
            if (tops.Count == 0 || s == null) return new List<ObjectCtrlInfo>();
            var before = new HashSet<ObjectCtrlInfo>(s.dicObjectCtrl.Values);
            SelectInStudio(tops);
            s.Duplicate();
            var made = new HashSet<ObjectCtrlInfo>(s.dicObjectCtrl.Values.Where(o => !before.Contains(o)));
            return made.Where(o => StudioBody.IsBodyKind(o) && !made.Contains(StudioBody.Parent(o))).ToList();
        }

        /// <summary>
        /// バニラの削除（ワークスペースの「削除」と同じ TreeNodeCtrl.DeleteNode）。中に入っているものも消える。取り消せない。
        /// 消した数（一番上のもの）を返す。v0.18.0.0: SME の削除は StudioUndo.Delete（隠して取り消せる）。
        /// これを使うのは、中にルート・カメラが入っていて隠せないときだけ
        /// </summary>
        public static int Delete(IEnumerable<ObjectCtrlInfo> bodies)
        {
            List<ObjectCtrlInfo> tops = TopMost(bodies);
            if (tops.Count == 0) return 0;
            SelectInStudio(tops);
            Ctrl.DeleteNode();
            return tops.Count;
        }

        // v0.18.0.0: 新しいフォルダにまとめる MakeFolder は StudioUndo.MakeFolder へ（作る・入れるを1回の取り消しにする）
    }
}
