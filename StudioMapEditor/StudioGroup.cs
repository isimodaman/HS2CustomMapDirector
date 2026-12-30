using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// フォルダを 3D ツールのグループのように扱う（v0.13.0.0、段階3。2026-11-05 作者 の方針）。
    ///
    /// 使い方の実態は「テーブルとその上に乗っている物を1つのフォルダにまとめる」。フォルダを動かす・回す・拡縮すると、
    /// 中身は全部**フォルダの原点（一点）とフォルダの軸**を基準に揃って変わる。
    ///
    /// - 移動・回転: バニラの親子で中身がついてくる。回転の中心はフォルダの原点（TransformPad.BasePoint）
    /// - 拡縮: **バニラのフォルダは拡縮できず、子は親の拡縮を打ち消す**ので、SME が中身に書く。
    ///   中身の位置をフォルダの原点からフォルダの軸に沿って伸ばし、中身の大きさにも同じ比率を掛ける。
    ///   斜めに置いた物は、その物の軸がフォルダの軸でどれだけ伸びるかで近似する（Transform は歪みを表せない）。
    ///   フォルダの軸に揃った物（向きの差が 90° 単位）と、全体を同じ比率で拡縮したときは正確
    /// - フォルダの拡縮の値は SME が覚えて保存する（(i) 案）。数値欄に出て、Reset で 1 に戻る
    /// - 中心だけ動かす: 中身をその場に残してフォルダの原点だけを動かす・回す（3D ツールのピボット編集）
    /// </summary>
    internal static class StudioGroup
    {
        /// <summary>SME で付けたフォルダの拡縮（フォルダの軸ごと）。1 のものは持たない</summary>
        private static readonly Dictionary<OCIFolder, Vector3> scales = new Dictionary<OCIFolder, Vector3>();

        private const float MinScale = 1e-3f;

        /// <summary>スタジオのフォルダの本体なら、その OCIFolder</summary>
        public static OCIFolder FolderOf(EditTarget target, Transform t)
        {
            return target is StudioTarget ? StudioBody.Of(t) as OCIFolder : null;
        }

        public static Vector3 GetScale(OCIFolder f)
        {
            Vector3 v;
            return f != null && scales.TryGetValue(f, out v) ? v : Vector3.one;
        }

        /// <summary>値だけを置く（中身は動かさない）。取り消しの復元と読込で使う</summary>
        public static void SetScaleValue(OCIFolder f, Vector3 v)
        {
            if (f == null) return;
            if ((v - Vector3.one).sqrMagnitude < 1e-10f) scales.Remove(f); else scales[f] = v;
        }

        public static bool IsScaled(OCIFolder f) { return f != null && scales.ContainsKey(f); }

        /// <summary>フォルダの中の本体を全部、親が先になる順で（ワークスペースの並び）</summary>
        public static List<ObjectCtrlInfo> Descendants(ObjectCtrlInfo o)
        {
            var list = new List<ObjectCtrlInfo>();
            var stack = new Stack<ObjectCtrlInfo>();
            foreach (ObjectCtrlInfo c in StudioBody.Children(o).Reverse()) stack.Push(c);
            while (stack.Count > 0)
            {
                ObjectCtrlInfo c = stack.Pop();
                list.Add(c);
                foreach (ObjectCtrlInfo cc in StudioBody.Children(c).Reverse()) stack.Push(cc);
            }
            return list;
        }

        /// <summary>
        /// 取り消しの単位に入れるノード。フォルダならその中身も（親が先）。
        /// 中身の拡縮は親の拡縮を見て書くので、戻すときも親から順に戻す必要がある
        /// </summary>
        public static List<KeyValuePair<EditTarget, Transform>> Expand(IEnumerable<KeyValuePair<EditTarget, Transform>> nodes)
        {
            var list = new List<KeyValuePair<EditTarget, Transform>>();
            var seen = new HashSet<Transform>();
            foreach (KeyValuePair<EditTarget, Transform> n in nodes)
            {
                if (n.Key == null || n.Value == null) continue;
                if (seen.Add(n.Value)) list.Add(n);
                OCIFolder f = FolderOf(n.Key, n.Value);
                if (f == null) continue;
                foreach (ObjectCtrlInfo d in Descendants(f))
                {
                    Transform t = d.guideObject.transformTarget;
                    if (t != null && seen.Add(t)) list.Add(new KeyValuePair<EditTarget, Transform>(StudioTarget.Instance, t));
                }
            }
            return list;
        }

        // ==================== 拡縮 ====================

        /// <summary>
        /// フォルダを factor 倍する（フォルダの軸ごと）。中身の位置はフォルダの原点から伸ばし、大きさにも同じ比率を掛ける。
        /// 書き込みは EditState 経由（記録・取り消しは呼ぶ側の Change が受け持つ）
        /// </summary>
        public static void Scale(OCIFolder folder, Vector3 factor)
        {
            Transform ft = folder != null && folder.guideObject != null ? folder.guideObject.transformTarget : null;
            if (ft == null) return;
            Vector3 cur = GetScale(folder), next = Vector3.Scale(cur, factor);
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(next[i]) < MinScale) return;   // 0 に潰すと戻せない
            }

            Vector3 o = ft.position;
            Quaternion r = ft.rotation, ri = Quaternion.Inverse(r);
            // 先に全部の行き先を決めてから、親から順に書く（書くと子のワールドの値が変わるため）
            var plan = new List<KeyValuePair<Transform, Vector3[]>>();
            foreach (ObjectCtrlInfo d in Descendants(folder))
            {
                Transform t = d.guideObject.transformTarget;
                if (t == null) continue;
                Vector3 pos = o + r * Vector3.Scale(factor, ri * (t.position - o));
                Quaternion q = ri * t.rotation;   // 中身の向き（フォルダの軸から見て）
                Vector3 k = new Vector3(Stretch(factor, q * Vector3.right), Stretch(factor, q * Vector3.up), Stretch(factor, q * Vector3.forward));
                plan.Add(new KeyValuePair<Transform, Vector3[]>(t, new[] { pos, Vector3.Scale(t.lossyScale, k) }));
            }
            foreach (KeyValuePair<Transform, Vector3[]> p in plan)
            {
                Transform t = p.Key;
                if (t == null) continue;
                EditState.SetPosition(StudioTarget.Instance, t, t.parent != null ? t.parent.InverseTransformPoint(p.Value[0]) : p.Value[0]);
                if (!EditState.CanScale(StudioTarget.Instance, t)) continue;   // ライト・拡縮できないアイテム・キャラは位置だけ（v0.17.0.0: キャラも）
                Vector3 pl = t.parent != null ? t.parent.lossyScale : Vector3.one;
                Vector3 w = p.Value[1];
                EditState.SetScale(StudioTarget.Instance, t, new Vector3(Div(w.x, pl.x), Div(w.y, pl.y), Div(w.z, pl.z)));
            }
            SetScaleValue(folder, next);
        }

        /// <summary>フォルダの拡縮を 1 に戻す</summary>
        public static void ResetScale(OCIFolder folder)
        {
            Vector3 cur = GetScale(folder);
            if (!IsScaled(folder)) return;
            Scale(folder, new Vector3(1f / cur.x, 1f / cur.y, 1f / cur.z));
            scales.Remove(folder);   // 端数で 1 からずれても 1 に
        }

        /// <summary>向き d（単位ベクトル、フォルダの軸から見て）の長さが factor でどれだけ伸びるか</summary>
        private static float Stretch(Vector3 factor, Vector3 d) { return Vector3.Scale(factor, d).magnitude; }

        private static float Div(float a, float b) { return Mathf.Abs(b) > 1e-6f ? a / b : a; }

        // ==================== 中心だけ動かす ====================

        /// <summary>中身をその場に残すために控えたもの（フォルダの直下の本体のワールドの位置・回転）</summary>
        internal class Kept
        {
            public readonly List<Transform> ts = new List<Transform>();
            public readonly List<Vector3> pos = new List<Vector3>();
            public readonly List<Quaternion> rot = new List<Quaternion>();
        }

        public static Kept KeepChildren(IEnumerable<OCIFolder> folders)
        {
            var k = new Kept();
            foreach (OCIFolder f in folders)
                foreach (ObjectCtrlInfo c in StudioBody.Children(f))
                {
                    Transform t = c.guideObject.transformTarget;
                    k.ts.Add(t);
                    k.pos.Add(t.position);
                    k.rot.Add(t.rotation);
                }
            return k;
        }

        /// <summary>控えたワールドの位置・回転へ戻す（フォルダが動いた分を打ち消す）</summary>
        public static void RestoreChildren(Kept k)
        {
            if (k == null) return;
            for (int i = 0; i < k.ts.Count; i++)
            {
                Transform t = k.ts[i];
                if (t == null) continue;
                if ((t.position - k.pos[i]).sqrMagnitude > 1e-12f)
                    EditState.SetPosition(StudioTarget.Instance, t, t.parent != null ? t.parent.InverseTransformPoint(k.pos[i]) : k.pos[i]);
                if (Quaternion.Angle(t.rotation, k.rot[i]) > 1e-4f)
                    EditState.SetRotation(StudioTarget.Instance, t, t.parent != null ? Quaternion.Inverse(t.parent.rotation) * k.rot[i] : k.rot[i]);
            }
        }

        // ==================== 中のキャラを傾けない（v0.17.0.0） ====================

        /// <summary>
        /// v0.17.0.0: フォルダを回したとき、中のキャラ（下の階層も）を傾けない（2026-11-23 作者）。
        /// キャラは位置（X・Y・Z）と縦軸の回転しか受け付けないので、フォルダごと回しても、キャラは位置だけついていき、
        /// 向きはフォルダが回った分の縦軸（ワールドの Y）まわりの成分だけを受け取る。拡縮では位置だけ動く（Scale は CanScale を見る）。
        ///
        /// 操作の前に控え（キャラのワールドの向きと、親のワールドの向き）を取り、操作のあとに
        /// 「親が回った分の Y 成分 × 控えの向き」へ書き直す。Y 成分は swing-twist 分解の twist（四元数の y と w だけを残して正規化）。
        /// 控えの向きが縦軸の回転だけなら twist(Δ × R) = twist(Δ) × R がちょうど成り立つので、
        /// ドラッグの途中で何度書き直しても、控えから計算する限り道筋によらない
        /// </summary>
        internal class Upright
        {
            public readonly List<Transform> ts = new List<Transform>();
            public readonly List<Quaternion> parent0 = new List<Quaternion>();
            public readonly List<Quaternion> rot0 = new List<Quaternion>();
        }

        /// <summary>
        /// folders の中のキャラの控え。exclude に入っているキャラは除く（元に戻す操作で、キャラ自身も戻すとき）。
        /// キャラ自身も選んでいて一緒に回したときは除かない（親と自分で二重に回るのを、控えからの書き直しで一回分にする）
        /// </summary>
        public static Upright KeepUpright(IEnumerable<OCIFolder> folders, ICollection<Transform> exclude = null)
        {
            var u = new Upright();
            var seen = new HashSet<Transform>();
            foreach (OCIFolder f in folders)
            {
                if (f == null) continue;
                foreach (ObjectCtrlInfo d in Descendants(f))
                {
                    if (!(d is OCIChar) || d.guideObject == null) continue;
                    Transform t = d.guideObject.transformTarget;
                    if (t == null || t.parent == null || !seen.Add(t)) continue;
                    if (exclude != null && exclude.Contains(t)) continue;
                    u.ts.Add(t);
                    u.parent0.Add(t.parent.rotation);
                    u.rot0.Add(t.rotation);
                }
            }
            return u;
        }

        /// <summary>控えのキャラの向きを、親が回った分の縦軸の成分だけを足した向きに書き直す</summary>
        public static void ApplyUpright(Upright u)
        {
            if (u == null) return;
            for (int i = 0; i < u.ts.Count; i++)
            {
                Transform t = u.ts[i];
                if (t == null || t.parent == null) continue;
                Quaternion want = YawPart(t.parent.rotation * Quaternion.Inverse(u.parent0[i])) * u.rot0[i];
                if (Quaternion.Angle(t.rotation, want) < 1e-3f) continue;
                EditState.SetRotation(StudioTarget.Instance, t, Quaternion.Inverse(t.parent.rotation) * want);
            }
        }

        /// <summary>q の、ワールドの Y 軸まわりの成分（swing-twist の twist）。真横に 180° 倒す回転では決まらないので回さない</summary>
        private static Quaternion YawPart(Quaternion q)
        {
            float m = Mathf.Sqrt(q.y * q.y + q.w * q.w);
            return m < 1e-6f ? Quaternion.identity : new Quaternion(0f, q.y / m, 0f, q.w / m);
        }

        /// <summary>中（下の階層も）にキャラが入っているか（パネルの説明の出し分け）</summary>
        public static bool HasChar(OCIFolder f) { return f != null && Descendants(f).Any(d => d is OCIChar); }

        // ==================== 保存・読込 ====================

        public const string SaveKeys = "folderScaleKeys";
        public const string SaveValues = "folderScales";

        private static void PruneDead()
        {
            scales.Keys.Where(f => f == null || f.objectInfo == null || f.treeNodeObject == null).ToList().ForEach(f => scales.Remove(f));
        }

        public static int Count { get { PruneDead(); return scales.Count; } }

        /// <summary>保存用。dicKey の配列と、xyz を並べた値の配列</summary>
        public static void Build(out int[] keys, out float[] values)
        {
            PruneDead();
            // v0.18.0.0: 削除して隠しているフォルダ（取り消し待ち）は書かない
            List<KeyValuePair<OCIFolder, Vector3>> live = scales.Where(kv => StudioUndo.IsRegistered(kv.Key)).ToList();
            keys = live.Select(kv => kv.Key.objectInfo.dicKey).ToArray();
            values = live.SelectMany(kv => new[] { kv.Value.x, kv.Value.y, kv.Value.z }).ToArray();
        }

        /// <summary>読込用。保存時の dicKey で引いたフォルダに値を当てる（中身は保存された値のまま）。当てた数を返す</summary>
        public static int Apply(IDictionary data, IDictionary<int, ObjectCtrlInfo> items)
        {
            IList keys = data.Contains(SaveKeys) ? data[SaveKeys] as IList : null;
            IList values = data.Contains(SaveValues) ? data[SaveValues] as IList : null;
            if (keys == null || values == null || values.Count != keys.Count * 3 || items == null) return 0;
            int n = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                try
                {
                    ObjectCtrlInfo o;
                    OCIFolder f = items.TryGetValue(Convert.ToInt32(keys[i]), out o) ? o as OCIFolder : null;
                    if (f == null) continue;
                    SetScaleValue(f, new Vector3(Convert.ToSingle(values[i * 3]), Convert.ToSingle(values[i * 3 + 1]), Convert.ToSingle(values[i * 3 + 2])));
                    n++;
                }
                catch (Exception) { }
            }
            return n;
        }

        /// <summary>コピーされたフォルダに、元のフォルダの拡縮の値を写す（中身はコピーで同じ値になっている）</summary>
        public static void Copy(int srcKey, OCIFolder dst)
        {
            OCIFolder src = scales.Keys.FirstOrDefault(f => f != null && f.objectInfo != null && f.objectInfo.dicKey == srcKey);
            if (src != null && dst != null) scales[dst] = scales[src];
        }

        public static void Forget(ObjectCtrlInfo o)
        {
            OCIFolder f = o as OCIFolder;
            if (f != null) scales.Remove(f);
        }

        public static void Clear() { scales.Clear(); }
    }
}
