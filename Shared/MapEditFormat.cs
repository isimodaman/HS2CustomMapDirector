using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// HS2 Studio Map Editor と HS2 Custom Map Director が共有する保存形式。
// **両方の csproj からこのファイルをリンクする。** ここ以外に形式の定義を書かないこと。
// 仕様は documents/StudioMapEditor 保存形式 v1（案）.md。
//
// 依存は UnityEngine と System だけ。スタジオ（StudioNEOV2）と本編（HoneySelect2）で
// Assembly-CSharp が別物なので、ゲーム側の型はここで使わない。
namespace HS2MapEdit
{
    /// <summary>変更した項目。立っているビットの項目だけを当てる。</summary>
    [Flags]
    public enum EditFlags
    {
        None = 0,
        Active = 1,
        Position = 2,
        Rotation = 4,
        Scale = 8,

        /// <summary>
        /// ライトのオン・オフ（2026-12-25 追加）。その物に付いている Light の部品だけを点け消しする。
        /// GameObject は止めないので、ランプの形とライトが同じ物に付いていても形は残る
        /// </summary>
        Light = 16,

        /// <summary>全部の項目。読むときに知らないビットを落とすのと、まとめて元に戻すときに使う</summary>
        All = Active | Position | Rotation | Scale | Light
    }

    /// <summary>オブジェクト1つぶんの編集。値はローカル座標の絶対値。</summary>
    public class MapEditEntry
    {
        /// <summary>対象のアイテムのシーン上のキー（ObjectInfo.dicKey）。-1 ならマップのシーンが対象</summary>
        public int itemKey = -1;

        /// <summary>
        /// 起点からの名前の並び。アイテムが対象なら、アイテムのルートからの相対（ルート自身は含まない）。
        /// マップのシーンが対象なら、先頭がシーンのルートの名前
        /// </summary>
        public string[] names = new string[0];

        /// <summary>各段で「同じ名前の兄弟の中で何番目か」（0 始まり）。names と同じ長さ</summary>
        public int[] dups = new int[0];

        public EditFlags flags;
        public bool active = true;
        public Vector3 pos;
        public Quaternion rot = Quaternion.identity;
        public Vector3 scl = Vector3.one;
        public bool lightOn = true;   // EditFlags.Light のとき。Light の部品が点いているか

        public string PathText
        {
            get
            {
                var parts = new string[names.Length];
                for (int i = 0; i < names.Length; i++)
                    parts[i] = dups.Length > i && dups[i] > 0 ? $"{names[i]}[{dups[i]}]" : names[i];
                return string.Join("/", parts);
            }
        }
    }

    /// <summary>
    /// マップの中の物の複製1つ（2026-10-27 追加）。元の物と同じ親の下に、name の名前で作る。
    /// 読み込むときは**編集を当てる前に、保存された順に作る**（複製の複製は、元の複製の後に並ぶ）。
    /// 作った直後の複製は元の物の未編集の写しで、位置などは通常の編集（entries）として別に記録される。
    /// マップのシーンが対象のものだけ（アイテムにはスタジオ自身のコピーがある）
    /// </summary>
    public class MapEditClone
    {
        /// <summary>元の物のパス。MapEditEntry と同じく、先頭がマップのシーンのルートの名前</summary>
        public string[] names = new string[0];
        public int[] dups = new int[0];

        /// <summary>複製の名前。兄弟の中で重ならない名前にしてある（パスの照合が名前と兄弟番号なので）</summary>
        public string name = "";

        public string PathText { get { return new MapEditEntry { names = names, dups = dups }.PathText; } }
    }

    /// <summary>
    /// どのマップに対する編集か。
    /// 照合は bundle + asset（マップのシーンのバンドルのパスとシーン名）が正本。Sideloader が番号を
    /// 振り直しても変わらず、本編の CMD も同じ値（MapLoadInfo.bundlePath / fileName）を持っている。
    /// 無い古いデータだけ guid、それも無ければ no で照合する（2026-10-12）。
    /// </summary>
    public class MapEditMapInfo
    {
        public int no = -1;
        public string guid = "";
        public string name = "";
        public string bundle = "";
        public string asset = "";

        /// <summary>
        /// マップの焼き込み照明（ライトマップ）を外す。マップ全体の設定で、既定はオフ（2026-10-20 追加）。
        /// 照合（SameMap）には使わない。古いデータには無いキーなので、無ければオフ
        /// </summary>
        public bool noLightmap;

        public bool HasBundle { get { return !string.IsNullOrEmpty(bundle) && !string.IsNullOrEmpty(asset); } }

        /// <summary>同じマップか。片方にしか情報が無いときは一致しない扱い</summary>
        public bool SameMap(MapEditMapInfo other)
        {
            if (other == null) return false;
            if (HasBundle && other.HasBundle)
                return string.Equals(bundle, other.bundle, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(asset, other.asset, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(guid) && !string.IsNullOrEmpty(other.guid)) return guid == other.guid;
            return no >= 0 && no == other.no;
        }

        public override string ToString()
        {
            return HasBundle ? $"'{name}' ({bundle} / {asset})" : $"'{name}' (no={no})";
        }
    }

    public static class MapEditFormat
    {
        /// <summary>ESF の ID。プラグイン GUID と同じ。**配布後は変えない**</summary>
        public const string ExtendedDataId = "com.isimodaman.hs2.studiomapeditor";

        /// <summary>形式の版数（PluginData.version）。項目を足すだけなら上げない</summary>
        public const int Version = 1;

        // ==================== 書き出し ====================

        /// <summary>PluginData.data に入れる辞書を作る。MessagePack の素の型だけを使う</summary>
        public static Dictionary<string, object> ToData(MapEditMapInfo map, IEnumerable<MapEditEntry> entries,
                                                        IEnumerable<MapEditClone> clones = null)
        {
            var list = new List<object>();
            foreach (MapEditEntry e in entries)
            {
                if (e == null || e.flags == EditFlags.None) continue;
                var d = new Dictionary<string, object>();
                if (e.itemKey >= 0) d["item"] = e.itemKey;
                d["names"] = e.names;
                d["dups"] = e.dups;
                d["flags"] = (int)e.flags;
                if ((e.flags & EditFlags.Active) != 0) d["active"] = e.active;
                if ((e.flags & EditFlags.Position) != 0) d["pos"] = new[] { e.pos.x, e.pos.y, e.pos.z };
                if ((e.flags & EditFlags.Rotation) != 0) d["rot"] = new[] { e.rot.x, e.rot.y, e.rot.z, e.rot.w };
                if ((e.flags & EditFlags.Scale) != 0) d["scl"] = new[] { e.scl.x, e.scl.y, e.scl.z };
                if ((e.flags & EditFlags.Light) != 0) d["light"] = e.lightOn;
                list.Add(d);
            }

            var m = new Dictionary<string, object>
            {
                ["no"] = map != null ? map.no : -1,
                ["guid"] = map != null && map.guid != null ? map.guid : "",
                ["name"] = map != null && map.name != null ? map.name : "",
                ["bundle"] = map != null && map.bundle != null ? map.bundle : "",
                ["asset"] = map != null && map.asset != null ? map.asset : ""
            };
            if (map != null && map.noLightmap) m["noLightmap"] = true;   // 既定のオフは書かない

            var result = new Dictionary<string, object>
            {
                ["map"] = m,
                ["entries"] = list.ToArray()
            };

            // 複製（2026-10-27）。無ければキーごと書かない。古い版はこのキーを知らないので読み飛ばす（複製が出ないだけ）
            var cl = new List<object>();
            if (clones != null)
                foreach (MapEditClone c in clones)
                    if (c != null && c.names.Length > 0 && !string.IsNullOrEmpty(c.name))
                        cl.Add(new Dictionary<string, object> { ["names"] = c.names, ["dups"] = c.dups, ["name"] = c.name });
            if (cl.Count > 0) result["clones"] = cl.ToArray();
            return result;
        }

        // ==================== 読み込み ====================

        /// <summary>
        /// PluginData の中身を読む。知らないキーは無視する。
        /// 自分より新しい版なら false（呼ぶ側は警告を出して全件を飛ばす）。
        /// 壊れたエントリは1件ずつ捨て、errors に理由を足す。
        /// </summary>
        public static bool FromData(int version, IDictionary data, out MapEditMapInfo map,
                                    out List<MapEditEntry> entries, List<string> errors)
        {
            map = new MapEditMapInfo();
            entries = new List<MapEditEntry>();
            if (version > Version)
            {
                errors?.Add($"形式の版数 {version} はこの版（{Version}）より新しい");
                return false;
            }
            if (data == null) return true;

            IDictionary m = AsDict(Get(data, "map"));
            if (m != null)
            {
                map.no = ToInt(Get(m, "no"), -1);
                map.guid = Get(m, "guid") as string ?? "";
                map.name = Get(m, "name") as string ?? "";
                map.bundle = Get(m, "bundle") as string ?? "";
                map.asset = Get(m, "asset") as string ?? "";
                map.noLightmap = ToBool(Get(m, "noLightmap"), false);
            }

            IList list = AsList(Get(data, "entries"));
            if (list == null) return true;

            for (int i = 0; i < list.Count; i++)
            {
                IDictionary d = AsDict(list[i]);
                if (d == null) { errors?.Add($"#{i}: 辞書ではない"); continue; }

                var e = new MapEditEntry();
                e.itemKey = ToInt(Get(d, "item"), -1);

                IList names = AsList(Get(d, "names"));
                IList dups = AsList(Get(d, "dups"));
                if (names == null) { errors?.Add($"#{i}: names が無い"); continue; }
                e.names = new string[names.Count];
                e.dups = new int[names.Count];
                bool bad = false;
                for (int k = 0; k < names.Count; k++)
                {
                    e.names[k] = names[k] as string;
                    if (e.names[k] == null) { bad = true; break; }
                    e.dups[k] = dups != null && k < dups.Count ? ToInt(dups[k], 0) : 0;
                }
                if (bad) { errors?.Add($"#{i}: names に文字列でない要素がある"); continue; }

                e.flags = (EditFlags)ToInt(Get(d, "flags"), 0) & EditFlags.All;
                if ((e.flags & EditFlags.Active) != 0) e.active = ToBool(Get(d, "active"), true);
                if ((e.flags & EditFlags.Light) != 0) e.lightOn = ToBool(Get(d, "light"), true);
                if ((e.flags & EditFlags.Position) != 0 && !TryVec3(Get(d, "pos"), out e.pos)) { e.flags &= ~EditFlags.Position; errors?.Add($"#{i}: pos が読めない"); }
                if ((e.flags & EditFlags.Rotation) != 0 && !TryQuat(Get(d, "rot"), out e.rot)) { e.flags &= ~EditFlags.Rotation; errors?.Add($"#{i}: rot が読めない"); }
                if ((e.flags & EditFlags.Scale) != 0 && !TryVec3(Get(d, "scl"), out e.scl)) { e.flags &= ~EditFlags.Scale; errors?.Add($"#{i}: scl が読めない"); }

                if (e.flags != EditFlags.None) entries.Add(e);
            }
            return true;
        }

        /// <summary>複製の一覧を読む（FromData とは別。版数の確認は FromData で済ませてから呼ぶ）。壊れたものは1件ずつ捨てる</summary>
        public static List<MapEditClone> ClonesFromData(IDictionary data, List<string> errors)
        {
            var clones = new List<MapEditClone>();
            IList list = AsList(Get(data, "clones"));
            if (list == null) return clones;
            for (int i = 0; i < list.Count; i++)
            {
                IDictionary d = AsDict(list[i]);
                IList names = AsList(Get(d, "names"));
                IList dups = AsList(Get(d, "dups"));
                string name = Get(d, "name") as string;
                if (names == null || names.Count == 0 || string.IsNullOrEmpty(name)) { errors?.Add($"複製 #{i}: 元のパスか名前が無い"); continue; }
                var c = new MapEditClone { name = name, names = new string[names.Count], dups = new int[names.Count] };
                bool bad = false;
                for (int k = 0; k < names.Count; k++)
                {
                    c.names[k] = names[k] as string;
                    if (c.names[k] == null) { bad = true; break; }
                    c.dups[k] = dups != null && k < dups.Count ? ToInt(dups[k], 0) : 0;
                }
                if (bad) { errors?.Add($"複製 #{i}: names に文字列でない要素がある"); continue; }
                clones.Add(c);
            }
            return clones;
        }

        // ==================== 複製（2026-10-27） ====================

        /// <summary>複製の名前に付ける印。「元の名前 (複製N)」。複製の複製でも印は重ねず、番号だけ変える</summary>
        private const string CloneMark = " (複製";

        /// <summary>t の複製に付ける名前。兄弟（除外分も含めて全部）と重ならない番号を選ぶ</summary>
        public static string UniqueCloneName(Transform t)
        {
            string baseName = t.name;
            int at = baseName.LastIndexOf(CloneMark, StringComparison.Ordinal);
            if (at > 0 && baseName.EndsWith(")", StringComparison.Ordinal)) baseName = baseName.Substring(0, at);
            var used = new HashSet<string>();
            Transform p = t.parent;
            if (p != null) for (int i = 0; i < p.childCount; i++) used.Add(p.GetChild(i).name);
            for (int n = 1; ; n++)
            {
                string name = $"{baseName}{CloneMark}{n})";
                if (!used.Contains(name)) return name;
            }
        }

        /// <summary>
        /// source を同じ親の下に複製し、name を付ける。マップのシーンのルートそのものは複製しない
        /// （親が無い、または CMD では自前の入れ物になるため）。
        /// prepare は複製の直前に元の物へ呼ぶ（静的バッチから外す）。**外せずに静的バッチのものが残っていれば作らない**
        /// （結合メッシュを指したままの写しになり、元の位置に重なって描かれ、動かしても動かない）。
        /// 焼き込み照明を外している最中なら、写しの Renderer も戻す対象に入れる
        /// </summary>
        public static Transform CreateClone(Transform source, string name, Action<Transform> prepare, out string error)
        {
            error = null;
            if (source == null || source.parent == null) { error = "マップのルートそのものは複製できない"; return null; }
            for (int i = 0; i < source.parent.childCount; i++)
                if (source.parent.GetChild(i).name == name) { error = $"同じ名前のものがもうある: {name}"; return null; }

            if (prepare != null) prepare(source);
            foreach (Renderer r in source.GetComponentsInChildren<Renderer>(true))
                if (r.isPartOfStaticBatch) { error = "静的バッチから外せないものを含む"; return null; }

            GameObject go = UnityEngine.Object.Instantiate(source.gameObject, source.parent, false);
            go.name = name;
            Transform clone = go.transform;
            clone.SetSiblingIndex(source.GetSiblingIndex() + 1);   // 元の物のすぐ後ろ（ツリーで隣に並ぶ）

            Renderer[] src = source.GetComponentsInChildren<Renderer>(true), dst = clone.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < src.Length && i < dst.Length; i++) Unbatch.LightmapToggle.OnCloned(src[i], dst[i]);
            return clone;
        }

        /// <summary>保存された複製を1つ作る。元の物をルート群から辿る</summary>
        public static Transform CreateClone(IList<Transform> roots, MapEditClone c, Func<Transform, bool> exclude,
                                            Action<Transform> prepare, out Transform source, out string error)
        {
            int failedAt;
            source = ResolveFromRoots(roots, c.names, c.dups, exclude, out failedAt);
            if (source == null) { error = $"元の物が見つからない: {c.PathText}（{failedAt + 1} 段目）"; return null; }
            if (c.names.Length < 2) { error = "マップのルートそのものは複製できない"; return null; }
            return CreateClone(source, c.name, prepare, out error);
        }

        // ==================== 適用 ====================

        /// <summary>立っている項目だけを当てる。立っていない項目には触らない</summary>
        public static void Apply(Transform t, MapEditEntry e)
        {
            if (t == null || e == null) return;
            if ((e.flags & EditFlags.Position) != 0) t.localPosition = e.pos;
            if ((e.flags & EditFlags.Rotation) != 0) t.localRotation = e.rot;
            if ((e.flags & EditFlags.Scale) != 0) t.localScale = e.scl;
            if ((e.flags & EditFlags.Active) != 0) t.gameObject.SetActive(e.active);
            if ((e.flags & EditFlags.Light) != 0) SetLightOn(t, e.lightOn);
        }

        // ==================== ライト（2026-12-25） ====================
        // 対象はその物自身に付いている Light だけ（子の物のライトは、その子のエントリで扱う）

        /// <summary>その物自身に Light の部品が付いているか</summary>
        public static bool HasLight(Transform t)
        {
            return t != null && t.GetComponent<Light>() != null;
        }

        /// <summary>その物自身の Light がひとつでも点いていれば true。Light が無ければ true（消していない扱い）</summary>
        public static bool GetLightOn(Transform t)
        {
            if (t == null) return true;
            Light[] ls = t.GetComponents<Light>();
            if (ls.Length == 0) return true;
            foreach (Light l in ls) if (l != null && l.enabled) return true;
            return false;
        }

        /// <summary>その物自身の Light を全部点ける・消す。GameObject には触らない</summary>
        public static void SetLightOn(Transform t, bool on)
        {
            if (t == null) return;
            foreach (Light l in t.GetComponents<Light>()) if (l != null) l.enabled = on;
        }

        // ==================== パス ====================
        // exclude は「この Transform は照合の対象外」を返す。スタジオではほかのスタジオオブジェクト
        // （アイテムの childRoot にぶら下がったもの）を除外するのに使う。兄弟番号の数え方にも効くので、
        // 書く側と読む側で同じ判定にすること。

        /// <summary>同じ名前の兄弟（除外分を除く）の中で何番目か</summary>
        public static int DupIndex(Transform t, Func<Transform, bool> exclude)
        {
            Transform p = t.parent;
            if (p == null) return 0;
            int n = 0;
            for (int i = 0; i < p.childCount; i++)
            {
                Transform c = p.GetChild(i);
                if (c == t) return n;
                if (c.name == t.name && (exclude == null || !exclude(c))) n++;
            }
            return n;
        }

        /// <summary>
        /// root から target までのパス（root 自身は含まない）を作る。
        /// target が root の下に無い、または途中に除外対象を挟むなら false
        /// </summary>
        public static bool TryBuildPath(Transform root, Transform target, Func<Transform, bool> exclude,
                                        out string[] names, out int[] dups)
        {
            names = null;
            dups = null;
            if (root == null || target == null || target == root) return false;

            var n = new List<string>();
            var d = new List<int>();
            for (Transform t = target; t != root; t = t.parent)
            {
                if (t == null) return false;
                if (exclude != null && exclude(t)) return false;
                n.Add(t.name);
                d.Add(DupIndex(t, exclude));
            }
            n.Reverse();
            d.Reverse();
            names = n.ToArray();
            dups = d.ToArray();
            return true;
        }

        /// <summary>
        /// マップのシーンのルート群を起点にパスを作る（names[0] がルートの名前、dups[0] は同名ルートの中の番号）。
        /// target がどのルートの下にも無ければ false
        /// </summary>
        public static bool TryBuildPathFromRoots(IList<Transform> roots, Transform target, Func<Transform, bool> exclude,
                                                 out string[] names, out int[] dups)
        {
            names = null;
            dups = null;
            if (roots == null || target == null) return false;

            // **最上位まで登らず、ルートに当たったところで止める。**
            // スタジオではルートがシーンの最上位だが、CMD はルートを自前のコンテナの下へ移すので、
            // 最上位まで登るとコンテナに着いてしまい、全件が「ルートの下に無い」になっていた（CMD v0.25.1.0）
            Transform top = target;
            while (top != null && !roots.Contains(top)) top = top.parent;
            if (top == null || (exclude != null && exclude(top))) return false;

            int dup0 = 0;
            foreach (Transform r in roots)
            {
                if (r == top) break;
                if (r != null && r.name == top.name && (exclude == null || !exclude(r))) dup0++;
            }

            string[] restN;
            int[] restD;
            if (target == top) { restN = new string[0]; restD = new int[0]; }
            else if (!TryBuildPath(top, target, exclude, out restN, out restD)) return false;

            names = new string[restN.Length + 1];
            dups = new int[restD.Length + 1];
            names[0] = top.name;
            dups[0] = dup0;
            Array.Copy(restN, 0, names, 1, restN.Length);
            Array.Copy(restD, 0, dups, 1, restD.Length);
            return true;
        }

        /// <summary>root からパスを辿る。見つからなければ null と、どの段で外れたか</summary>
        public static Transform Resolve(Transform root, string[] names, int[] dups,
                                        Func<Transform, bool> exclude, out int failedAt)
        {
            failedAt = -1;
            Transform cur = root;
            for (int i = 0; i < names.Length; i++)
            {
                Transform next = FindChild(cur, names[i], dups.Length > i ? dups[i] : 0, exclude);
                if (next == null) { failedAt = i; return null; }
                cur = next;
            }
            return cur;
        }

        /// <summary>
        /// マップのシーンのルート群からパスを辿る（names[0] がルートの名前）。
        /// ルートに同名が並ぶときも dups[0] で区別する
        /// </summary>
        public static Transform ResolveFromRoots(IList<Transform> roots, string[] names, int[] dups,
                                                 Func<Transform, bool> exclude, out int failedAt)
        {
            failedAt = 0;
            if (names.Length == 0 || roots == null) return null;

            int want = dups.Length > 0 ? dups[0] : 0, n = 0;
            Transform start = null;
            foreach (Transform r in roots)
            {
                if (r == null || r.name != names[0] || (exclude != null && exclude(r))) continue;
                if (n++ == want) { start = r; break; }
            }
            if (start == null) return null;

            var restN = new string[names.Length - 1];
            var restD = new int[names.Length - 1];
            Array.Copy(names, 1, restN, 0, restN.Length);
            for (int i = 0; i < restD.Length; i++) restD[i] = dups.Length > i + 1 ? dups[i + 1] : 0;

            int f;
            Transform t = Resolve(start, restN, restD, exclude, out f);
            failedAt = t == null ? f + 1 : -1;
            return t;
        }

        private static Transform FindChild(Transform parent, string name, int dup, Func<Transform, bool> exclude)
        {
            int n = 0;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c.name != name || (exclude != null && exclude(c))) continue;
                if (n++ == dup) return c;
            }
            return null;
        }

        // ==================== 型の揺れを許す読み取り ====================
        // MessagePack は数値を最小の型で詰め、配列は object[]、辞書は Dictionary<object, object> で返す。

        private static object Get(IDictionary d, string key)
        {
            return d != null && d.Contains(key) ? d[key] : null;
        }

        private static IDictionary AsDict(object o) { return o as IDictionary; }

        private static IList AsList(object o) { return o is string ? null : o as IList; }

        private static int ToInt(object o, int fallback)
        {
            if (o == null || o is string || o is bool) return fallback;
            try { return Convert.ToInt32(o); } catch { return fallback; }
        }

        private static bool ToBool(object o, bool fallback)
        {
            if (o is bool) return (bool)o;
            if (o == null || o is string) return fallback;
            try { return Convert.ToInt32(o) != 0; } catch { return fallback; }
        }

        private static bool TryFloat(object o, out float f)
        {
            f = 0f;
            if (o == null || o is string || o is bool) return false;
            try { f = Convert.ToSingle(o); return !float.IsNaN(f) && !float.IsInfinity(f); }
            catch { return false; }
        }

        private static bool TryVec3(object o, out Vector3 v)
        {
            v = Vector3.zero;
            IList l = AsList(o);
            float x, y, z;
            if (l == null || l.Count < 3 || !TryFloat(l[0], out x) || !TryFloat(l[1], out y) || !TryFloat(l[2], out z)) return false;
            v = new Vector3(x, y, z);
            return true;
        }

        private static bool TryQuat(object o, out Quaternion q)
        {
            q = Quaternion.identity;
            IList l = AsList(o);
            float x, y, z, w;
            if (l == null || l.Count < 4 || !TryFloat(l[0], out x) || !TryFloat(l[1], out y)
                || !TryFloat(l[2], out z) || !TryFloat(l[3], out w)) return false;
            float len = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            if (len < 1e-4f) return false;
            q = new Quaternion(x / len, y / len, z / len, w / len);
            return true;
        }
    }
}
