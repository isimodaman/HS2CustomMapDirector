using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HS2MapEdit;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// v0.14.0.0: マップの物の「仮のフォルダ」（2026-11-09 作者）。SME のリストの見かけだけを整理する。
    ///
    /// - マップの本当の親子・位置は変えない。仮のフォルダは SME のシーンの保存にだけある（CMD・本編は知らない）
    /// - マップの物（ノード）を仮のフォルダに入れると、リストではそのフォルダの下に出る（中身の子も一緒に）。
    ///   本来の親の下からは消える。フォルダから出すと本来の場所に戻る
    /// - 物は保存の道筋（MapEditEntry と同じ names / dups）で覚える。マップから見つからなくなった物は、出さないが記録は残す
    /// - 仮のフォルダは入れ子にできる。並びは、フォルダの下に子のフォルダ（作った順）→ 物（入れた順）
    /// - フォルダには原点・軸・拡縮の値も持たせて保存する（v0.14.1 で座標系として使う。今は作ったときの値を持つだけ）
    /// - 保存は、そのときのマップと同じマップのときだけ出す・保存する（マップを替えたシーンでは使わない）
    /// </summary>
    internal static class MapLayout
    {
        internal class Folder
        {
            public int id;
            public string name = "";
            public int parent = -1;   // -1 なら最上段
            public bool hasOrigin;
            public Vector3 pos;
            public Quaternion rot = Quaternion.identity;
            public Vector3 scale = Vector3.one;
        }

        internal class Member
        {
            public string[] names;
            public int[] dups;
            public int folder;
            public Transform t;   // 解決したもの（見つからなければ null）
            public string Key { get { return new MapEditEntry { names = names, dups = dups }.PathText; } }
        }

        private static readonly List<Folder> folders = new List<Folder>();
        private static readonly List<Member> members = new List<Member>();
        private static MapEditMapInfo mapInfo;   // この整理がどのマップのものか
        private static MapTarget resolvedFor;
        private static int resolvedFrame = -999, checkedFrame = -999;
        private static bool dirty = true;
        private static readonly Dictionary<Transform, Member> byTransform = new Dictionary<Transform, Member>();

        public static bool Empty { get { return folders.Count == 0 && members.Count == 0; } }

        /// <summary>今のマップで使えるか（保存したマップと同じか、まだ何も無い）</summary>
        public static bool Usable(MapTarget map)
        {
            return map != null && (mapInfo == null || mapInfo.SameMap(map.info));
        }

        // ==================== 解決 ====================

        /// <summary>道筋から Transform を引き直す。マップが替わった・物が消えたら引き直す。見つからない物があれば 30 フレームごとに</summary>
        private static void Resolve(MapTarget map)
        {
            if (map == null) return;
            if (!dirty && resolvedFor == map && checkedFrame == Time.frameCount) return;   // 1 フレームに 1 回だけ見る
            checkedFrame = Time.frameCount;
            // 消えた物は Unity の == null で null になる（object としては残っている）
            bool stale = members.Any(m => (object)m.t != null && (m.t == null || EditState.IsRemoved(m.t)));
            bool missing = members.Any(m => (object)m.t == null);
            if (!dirty && resolvedFor == map && !stale && !(missing && Time.frameCount - resolvedFrame >= 30)) return;
            dirty = false;
            resolvedFor = map;
            resolvedFrame = Time.frameCount;
            byTransform.Clear();
            foreach (Member m in members)
            {
                int failedAt;
                Transform t = map.Resolve(new MapEditEntry { names = m.names, dups = m.dups }, out failedAt);
                m.t = t != null && !EditState.IsRemoved(t) && !byTransform.ContainsKey(t) ? t : null;
                if (m.t != null) byTransform[m.t] = m;
            }
        }

        private static Member MemberOf(MapTarget map, Transform t)
        {
            if (t == null || !Usable(map)) return null;
            Resolve(map);
            Member m;
            return byTransform.TryGetValue(t, out m) ? m : null;
        }

        /// <summary>仮のフォルダに入っている物なら、そのフォルダの id。違えば -1</summary>
        public static int FolderOf(MapTarget map, Transform t)
        {
            Member m = MemberOf(map, t);
            return m != null ? m.folder : -1;
        }

        public static bool IsAssigned(MapTarget map, Transform t) { return MemberOf(map, t) != null; }

        // ==================== 読み出し（リストの描画） ====================

        public static Folder Get(int id) { return folders.FirstOrDefault(f => f.id == id); }

        public static IEnumerable<Folder> ChildFolders(int parent) { return folders.Where(f => f.parent == parent); }

        /// <summary>フォルダの直下の物（入れた順。マップから見つからない物は除く）</summary>
        public static IEnumerable<Transform> Members(MapTarget map, int folder)
        {
            if (!Usable(map)) yield break;
            Resolve(map);
            foreach (Member m in members)
                if (m.folder == folder && m.t != null) yield return m.t;
        }

        /// <summary>フォルダの中の物を全部（子のフォルダの中も）</summary>
        public static List<Transform> AllMembers(MapTarget map, int folder)
        {
            var list = new List<Transform>();
            var stack = new Stack<int>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                int id = stack.Pop();
                list.AddRange(Members(map, id));
                foreach (Folder c in ChildFolders(id)) stack.Push(c.id);
            }
            return list;
        }

        /// <summary>見つからない物の数（フォルダの直下）</summary>
        public static int MissingCount(int folder) { return members.Count(m => m.folder == folder && m.t == null); }

        /// <summary>v0.15.1.0: 中身（物も子のフォルダも）が無いか。見つからない物も中身に数える（解けばひとつ上へ出る）</summary>
        public static bool IsEmptyFolder(int id) { return !members.Any(m => m.folder == id) && !folders.Any(f => f.parent == id); }

        public static bool IsInside(int id, int ancestor)
        {
            for (Folder f = Get(id); f != null; f = Get(f.parent))
                if (f.id == ancestor) return true;
            return false;
        }

        public static List<int> Chain(int id)
        {
            var list = new List<int>();
            for (Folder f = Get(id); f != null && list.Count < 64; f = Get(f.parent)) list.Add(f.id);
            return list;
        }

        // ==================== 編集 ====================

        private static void Bind(MapTarget map)
        {
            if (mapInfo == null && map != null) mapInfo = map.info;
        }

        /// <summary>新しい仮のフォルダ。物を渡せばそこへ入れる（原点は中身の足元の中央）</summary>
        public static Folder Create(MapTarget map, string name, int parent, IList<Transform> put)
        {
            if (!Usable(map)) return null;
            Bind(map);
            var f = new Folder { id = folders.Count == 0 ? 1 : folders.Max(x => x.id) + 1, name = name, parent = Get(parent) != null ? parent : -1 };
            folders.Add(f);
            if (put != null && put.Count > 0)
            {
                Assign(map, put, f.id, null);
                SetOriginFromContents(f, put);
            }
            return f;
        }

        // ==================== 座標系（v0.14.1.0） ====================
        // studioフォルダを、原点（pos）・軸（rot）・拡縮（scale）を持つ座標系として操作する（2026-11-10 作者）。
        // 中身の物はマップの本来の親の下のまま、SME がフォルダの原点と軸を基準に動かす・回す・拡縮する（StudioGroup と同じ計算）

        /// <summary>原点が無ければ中身から作る（足元の中央、ワールドの軸）</summary>
        public static void EnsureOrigin(MapTarget map, int id)
        {
            Folder f = Get(id);
            if (f == null || f.hasOrigin || !Usable(map)) return;
            SetOriginFromContents(f, AllMembers(map, id));
        }

        /// <summary>原点の位置を中身の足元の中央に戻す。rotToo なら軸もワールドに。拡縮の値はそのまま</summary>
        public static void ResetOrigin(MapTarget map, int id, bool rotToo)
        {
            Folder f = Get(id);
            if (f == null || !Usable(map)) return;
            Quaternion r = f.rot;
            Vector3 sc = f.scale;
            SetOriginFromContents(f, AllMembers(map, id));
            if (!rotToo) f.rot = r;
            f.scale = sc;
        }

        /// <summary>下の階層の studioフォルダ全部（自分は入れない）</summary>
        public static List<Folder> DescendantFolders(int id)
        {
            var list = new List<Folder>();
            var stack = new Stack<int>();
            stack.Push(id);
            while (stack.Count > 0 && list.Count < 4096)
            {
                int cur = stack.Pop();
                foreach (Folder c in ChildFolders(cur)) { list.Add(c); stack.Push(c.id); }
            }
            return list;
        }

        /// <summary>取り消し用。全部のフォルダの原点・軸・拡縮の写し</summary>
        internal class OriginState
        {
            public int id;
            public bool has;
            public Vector3 pos, scale;
            public Quaternion rot;
        }

        public static List<OriginState> CaptureOrigins()
        {
            return folders.Select(f => new OriginState { id = f.id, has = f.hasOrigin, pos = f.pos, rot = f.rot, scale = f.scale }).ToList();
        }

        public static void RestoreOrigins(List<OriginState> list)
        {
            if (list == null) return;
            foreach (OriginState o in list)
            {
                Folder f = Get(o.id);
                if (f == null) continue;
                f.hasOrigin = o.has; f.pos = o.pos; f.rot = o.rot; f.scale = o.scale;
            }
        }

        public static bool SameOrigins(List<OriginState> a, List<OriginState> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].id != b[i].id || a[i].has != b[i].has || a[i].pos != b[i].pos || a[i].rot != b[i].rot || a[i].scale != b[i].scale) return false;
            return true;
        }

        /// <summary>原点を中身の足元の中央に（表示の外形の、下の面の中央）。軸はワールドに揃える</summary>
        private static void SetOriginFromContents(Folder f, IList<Transform> ts)
        {
            bool any = false;
            Bounds b = new Bounds();
            foreach (Transform t in ts)
            {
                if (t == null) continue;
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
                {
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
            }
            if (!any)
            {
                Transform first = ts.FirstOrDefault(t => t != null);
                if (first == null) return;
                b = new Bounds(first.position, Vector3.zero);
            }
            f.pos = new Vector3(b.center.x, b.min.y, b.center.z);
            f.rot = Quaternion.identity;
            f.scale = Vector3.one;
            f.hasOrigin = true;
        }

        /// <summary>
        /// 物をフォルダへ入れる（folder が -1 なら出して本来の場所へ）。before を渡せば、その物の前に並べる。入れた数を返す
        /// </summary>
        public static int Assign(MapTarget map, IEnumerable<Transform> ts, int folder, Transform before)
        {
            if (!Usable(map)) return 0;
            Bind(map);
            if (folder != -1 && Get(folder) == null) return 0;
            Resolve(map);
            int n = 0;
            var moved = new List<Member>();
            foreach (Transform t in ts.Distinct())
            {
                if (t == null) continue;
                Member m;
                if (byTransform.TryGetValue(t, out m))
                {
                    members.Remove(m);
                    byTransform.Remove(t);
                }
                if (folder == -1) { n++; continue; }
                string[] names;
                int[] dups;
                if (!map.TryBuildPath(t, out names, out dups)) continue;
                m = new Member { names = names, dups = dups, folder = folder, t = t };
                moved.Add(m);
                byTransform[t] = m;
                n++;
            }
            if (moved.Count > 0)
            {
                Member at;
                int idx = before != null && byTransform.TryGetValue(before, out at) && !moved.Contains(at) ? members.IndexOf(at) : -1;
                if (idx >= 0) members.InsertRange(idx, moved); else members.AddRange(moved);
            }
            return n;
        }

        /// <summary>フォルダの親を変える（-1 なら最上段）。自分の中へは入れない</summary>
        public static bool SetParent(int id, int parent)
        {
            Folder f = Get(id);
            if (f == null || f.parent == parent) return false;
            if (parent != -1 && (Get(parent) == null || parent == id || IsInside(parent, id))) return false;
            f.parent = parent;
            folders.Remove(f);
            folders.Add(f);   // 新しい親の下で最後に並べる
            return true;
        }

        public static void Rename(int id, string name)
        {
            Folder f = Get(id);
            if (f != null) f.name = string.IsNullOrEmpty(name) ? "studioフォルダ" : name;
        }

        /// <summary>フォルダを解く。中の物と子のフォルダは、ひとつ上（最上段なら本来の場所）へ出す</summary>
        public static void Dissolve(int id)
        {
            Folder f = Get(id);
            if (f == null) return;
            foreach (Folder c in folders.Where(x => x.parent == id)) c.parent = f.parent;
            foreach (Member m in members.Where(x => x.folder == id)) m.folder = f.parent;
            members.RemoveAll(m => m.folder == -1);
            folders.Remove(f);
            dirty = true;
        }

        // ==================== 取り消し（v0.18.0.0） ====================
        // studioフォルダの操作（作る・名前・解く・消す・入れる・出す・捨てる）は、整理の全体を写して戻す（StudioUndo.LayoutStep）

        internal class State
        {
            public List<Folder> folders;
            public List<Member> members;
            public MapEditMapInfo mapInfo;
            public string sig;
            public bool Same(State o) { return o != null && o.sig == sig && o.mapInfo == mapInfo; }
        }

        private static Folder CopyOf(Folder f)
        {
            return new Folder { id = f.id, name = f.name, parent = f.parent, hasOrigin = f.hasOrigin, pos = f.pos, rot = f.rot, scale = f.scale };
        }

        private static Member CopyOf(Member m)
        {
            return new Member { names = m.names, dups = m.dups, folder = m.folder, t = m.t };
        }

        public static State CaptureState()
        {
            var sb = new System.Text.StringBuilder();
            // Vector3 の ToString は小数1桁に丸めるので、成分を R で書く
            foreach (Folder f in folders)
                sb.Append($"F{f.id}|{f.name}|{f.parent}|{f.hasOrigin}|{f.pos.x:R},{f.pos.y:R},{f.pos.z:R}|{f.rot.x:R},{f.rot.y:R},{f.rot.z:R},{f.rot.w:R}|{f.scale.x:R},{f.scale.y:R},{f.scale.z:R};");
            foreach (Member m in members) sb.Append($"M{m.folder}|{m.Key};");
            return new State { folders = folders.Select(CopyOf).ToList(), members = members.Select(CopyOf).ToList(), mapInfo = mapInfo, sig = sb.ToString() };
        }

        public static void RestoreState(State s)
        {
            if (s == null) return;
            folders.Clear();
            folders.AddRange(s.folders.Select(CopyOf));
            members.Clear();
            members.AddRange(s.members.Select(CopyOf));
            mapInfo = s.mapInfo;
            byTransform.Clear();
            resolvedFor = null;
            dirty = true;   // 物は道筋から引き直す
        }

        // ==================== 保存・読込 ====================

        private const string KFolderIds = "mapFolderIds", KFolderNames = "mapFolderNames", KFolderParents = "mapFolderParents";
        private const string KFolderOrigin = "mapFolderHasOrigin", KFolderXform = "mapFolderXforms";
        private const string KMemberFolders = "mapMemberFolders", KMemberLens = "mapMemberLens", KMemberNames = "mapMemberNames", KMemberDups = "mapMemberDups";
        private const string KMapBundle = "mapLayoutBundle", KMapAsset = "mapLayoutAsset", KMapGuid = "mapLayoutGuid", KMapNo = "mapLayoutNo";

        /// <summary>保存する。今のマップで使えないとき（マップを替えた）は何も書かない。書いたら true</summary>
        public static bool Build(MapTarget map, IDictionary<string, object> data)
        {
            if (Empty || map == null || !Usable(map)) return false;
            MapEditMapInfo info = mapInfo ?? map.info;
            data[KMapBundle] = info.bundle ?? "";
            data[KMapAsset] = info.asset ?? "";
            data[KMapGuid] = info.guid ?? "";
            data[KMapNo] = info.no;
            data[KFolderIds] = folders.Select(f => f.id).ToArray();
            data[KFolderNames] = folders.Select(f => f.name ?? "").ToArray();
            data[KFolderParents] = folders.Select(f => f.parent).ToArray();
            data[KFolderOrigin] = folders.Select(f => f.hasOrigin ? 1 : 0).ToArray();
            data[KFolderXform] = folders.SelectMany(f => new[] { f.pos.x, f.pos.y, f.pos.z, f.rot.x, f.rot.y, f.rot.z, f.rot.w, f.scale.x, f.scale.y, f.scale.z }).ToArray();
            data[KMemberFolders] = members.Select(m => m.folder).ToArray();
            data[KMemberLens] = members.Select(m => m.names.Length).ToArray();
            data[KMemberNames] = members.SelectMany(m => m.names).ToArray();
            data[KMemberDups] = members.SelectMany(m => m.dups.Length == m.names.Length ? m.dups : new int[m.names.Length]).ToArray();
            return true;
        }

        public static int FolderCount { get { return folders.Count; } }
        public static int MemberCount { get { return members.Count; } }

        private static IList L(IDictionary d, string k) { return d.Contains(k) ? d[k] as IList : null; }

        /// <summary>読込。壊れていたら何も当てない。当てたフォルダの数を返す</summary>
        public static int Apply(IDictionary data)
        {
            Clear();
            try
            {
                IList ids = L(data, KFolderIds), names = L(data, KFolderNames), parents = L(data, KFolderParents),
                      origin = L(data, KFolderOrigin), xf = L(data, KFolderXform);
                IList mf = L(data, KMemberFolders), ml = L(data, KMemberLens), mn = L(data, KMemberNames), md = L(data, KMemberDups);
                if (ids == null || names == null || parents == null || ids.Count != names.Count || ids.Count != parents.Count) return 0;
                mapInfo = new MapEditMapInfo
                {
                    bundle = data.Contains(KMapBundle) ? data[KMapBundle] as string ?? "" : "",
                    asset = data.Contains(KMapAsset) ? data[KMapAsset] as string ?? "" : "",
                    guid = data.Contains(KMapGuid) ? data[KMapGuid] as string ?? "" : "",
                    no = data.Contains(KMapNo) ? Convert.ToInt32(data[KMapNo]) : -1,
                };
                for (int i = 0; i < ids.Count; i++)
                {
                    var f = new Folder { id = Convert.ToInt32(ids[i]), name = names[i] as string ?? "", parent = Convert.ToInt32(parents[i]) };
                    if (origin != null && origin.Count == ids.Count) f.hasOrigin = Convert.ToInt32(origin[i]) != 0;
                    if (xf != null && xf.Count == ids.Count * 10)
                    {
                        Func<int, float> v = k => Convert.ToSingle(xf[i * 10 + k]);
                        f.pos = new Vector3(v(0), v(1), v(2));
                        f.rot = new Quaternion(v(3), v(4), v(5), v(6));
                        f.scale = new Vector3(v(7), v(8), v(9));
                    }
                    folders.Add(f);
                }
                if (mf != null && ml != null && mn != null && md != null && mf.Count == ml.Count && mn.Count == md.Count)
                {
                    int at = 0;
                    for (int i = 0; i < mf.Count; i++)
                    {
                        int len = Convert.ToInt32(ml[i]);
                        if (len <= 0 || at + len > mn.Count) break;
                        var m = new Member { folder = Convert.ToInt32(mf[i]), names = new string[len], dups = new int[len] };
                        for (int k = 0; k < len; k++) { m.names[k] = mn[at + k] as string ?? ""; m.dups[k] = Convert.ToInt32(md[at + k]); }
                        at += len;
                        if (Get(m.folder) != null) members.Add(m);
                    }
                }
                foreach (Folder f in folders) if (f.parent != -1 && (Get(f.parent) == null || IsInside(f.parent, f.id))) f.parent = -1;
                if (Empty) mapInfo = null;
                return folders.Count;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"[SME-LOAD] 仮のフォルダが読めなかった: {e.Message}");
                Clear();
                return 0;
            }
        }

        public static void Clear()
        {
            folders.Clear();
            members.Clear();
            byTransform.Clear();
            mapInfo = null;
            resolvedFor = null;
            dirty = true;
        }
    }
}
