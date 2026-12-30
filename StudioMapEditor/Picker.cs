using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// 画面上のクリックから、カーソルの下で一番手前に描かれているオブジェクトを決める。
    ///
    /// **コライダーには頼れない。** マップのメッシュにはコライダーがほとんど無く（カメラ侵入防止の箱くらい）、
    /// メッシュも読み取り不可（isReadable = false）のことが多い。
    /// そこで **GPU ピッキング**: クリックした瞬間だけ、対象の Renderer をオブジェクトごとに違う単色で
    /// 1×1 の画像に描き直し、その画素の色からオブジェクトを引く。前後関係は GPU の深度バッファが決めるので
    /// 普段の画面と同じになり、静的バッチ・骨で変形するメッシュ・読めないメッシュでも正確。
    /// 投影行列を拡大して、カーソルの1画素だけが画像全体に写るようにする（画面全体は描かない）。
    ///
    /// 「奥へ進む」は、それまでに選んだ Renderer を除いて描き直す。
    /// 半透明・抜き（葉や金網）の透けた部分も当たりになるが、それが手前に被るケースは想定外（2026-10-12 作者 判断）。
    ///
    /// 単色で描くシェーダー（Hidden/Internal-Colored）が見つからなければ、Renderer.bounds とレイの当たりで代用する。
    /// </summary>
    internal static class Picker
    {
        public class Candidate
        {
            public Transform t;
            public Renderer renderer;
            public EditTarget target;
            public float dist;
            public bool exact;     // 三角形で当たりを確かめたか（箱の方式のとき）
            public bool inside;    // カメラが箱の中にいる（箱の方式のとき。部屋の壁など。後ろに回す）
            public float volume;
            /// <summary>「奥へ」で一緒に除く Renderer（アイテムの本体を選んだときは、そのアイテムの Renderer 全部。v0.10.0.0）</summary>
            public List<Renderer> group;
        }

        // ==================== GPU ピッキング ====================

        private static RenderTexture idTexture;
        private static Texture2D readback;
        private static Shader idShader;
        private static bool shaderTried;
        // 色ごとのマテリアル。色は番号で固定なので、クリックのたびに作り直さず使い回す。[0] が裏面を描かない、[1] が両面
        private static readonly List<Material>[] idMaterials = { new List<Material>(), new List<Material>() };

        /// <summary>GPU ピッキングが使えるか（シェーダーがあるか）</summary>
        public static bool GpuAvailable
        {
            get
            {
                if (!shaderTried)
                {
                    shaderTried = true;
                    idShader = Shader.Find("Hidden/Internal-Colored");
                    Plugin.Logger.LogInfo(idShader != null
                        ? "[SME-PICK] GPU ピッキングを使う（Hidden/Internal-Colored）"
                        : "[SME-PICK] Hidden/Internal-Colored が無い。描画範囲の箱で代用する");
                }
                return idShader != null;
            }
        }

        /// <summary>
        /// カーソルの1画素で一番手前に描かれているオブジェクト。exclude に入れた Renderer は描かない（奥へ進むとき）。
        /// 何も描かれていなければ null
        /// </summary>
        public static Candidate PickFront(Vector2 screenPos, ICollection<Renderer> exclude)
        {
            Camera cam = Camera.main;
            if (cam == null || !GpuAvailable) return null;

            // 描く対象を集める。普段の画面で見えているものだけ（有効・カメラに写るレイヤー）
            var renderers = new List<Renderer>();
            var owners = new List<EditTarget>();
            foreach (EditTarget target in EditState.AllTargets())
                foreach (Transform top in target.TopNodes)
                {
                    if (top == null) continue;
                    foreach (Renderer r in top.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || !r.enabled) continue;
                        if ((cam.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                        if (exclude != null && exclude.Contains(r)) continue;
                        if (!target.Contains(r.transform)) continue;   // アイテムにぶら下がった別のスタジオオブジェクト
                        renderers.Add(r);
                        owners.Add(target);
                    }
                }
            if (renderers.Count == 0) return null;

            if (idTexture == null)
            {
                idTexture = new RenderTexture(1, 1, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                idTexture.Create();
                readback = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            }

            // カーソルの1画素を、クリップ空間で [-1,1] 全体に引き伸ばす投影
            Rect pr = cam.pixelRect;
            // マウスの座標は画素の角。画素の中心（+0.5）に合わせる
            float cx = 2f * (screenPos.x + 0.5f - pr.x) / pr.width - 1f;
            float cy = 2f * (screenPos.y + 0.5f - pr.y) / pr.height - 1f;
            Matrix4x4 zoom = Matrix4x4.identity;
            zoom.m00 = pr.width;  zoom.m03 = -cx * pr.width;
            zoom.m11 = pr.height; zoom.m13 = -cy * pr.height;
            Matrix4x4 proj = zoom * cam.projectionMatrix;

            var cmd = new UnityEngine.Rendering.CommandBuffer { name = "SME pick" };
            cmd.SetRenderTarget(idTexture);
            cmd.ClearRenderTarget(true, true, new Color(0, 0, 0, 0));   // 0 = 何も無い
            cmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, proj);
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                Material[] mats = r.sharedMaterials;
                int subs = Mathf.Max(1, mats.Length);
                for (int s = 0; s < subs; s++)
                {
                    bool twoSided = s < mats.Length && mats[s] != null && mats[s].HasProperty("_Cull") && mats[s].GetFloat("_Cull") == 0f;
                    cmd.DrawRenderer(r, IdMaterial(i + 1, twoSided), s);
                }
            }

            RenderTexture prev = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = idTexture;
            readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = prev;
            cmd.Release();

            Color32 px = readback.GetPixel(0, 0);
            int id = px.r | (px.g << 8) | (px.b << 16);
            if (id <= 0 || id > renderers.Count) return null;

            Renderer hit = renderers[id - 1];
            return new Candidate
            {
                t = hit.transform,
                renderer = hit,
                target = owners[id - 1],
                dist = Vector3.Distance(cam.transform.position, hit.bounds.ClosestPoint(cam.transform.position)),
                exact = true
            };
        }

        // ==================== 診断 ====================

        /// <summary>
        /// クリックの判定の中身をログに出す（v0.3.1.0、パイプが選べず後ろの大きなものが選ばれる件の切り分け用）。
        ///   1. レイが通る Renderer（描画範囲の箱で調べたもの）を手前から。種類・レイヤー・有効・カメラに写るか・対象の中身か
        ///   2. GPU の判定で、手前から描かれていたもの（奥へ剥がしながら上位 5 つ）
        /// 1 にあって判定から外れていれば外す条件の問題、2 の順番がおかしければ深度の問題
        /// </summary>
        public static void LogDiagnosis(Vector2 screenPos)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(screenPos);
            var log = new System.Text.StringBuilder();
            log.AppendLine($"[SME-PICK] ===== 診断 mouse=({screenPos.x:F0},{screenPos.y:F0}) screen={Screen.width}x{Screen.height} " +
                           $"pixelRect={cam.pixelRect} cam='{cam.name}' mask=0x{cam.cullingMask:X8} reversedZ={SystemInfo.usesReversedZBuffer}");

            var hits = new List<KeyValuePair<float, string>>();
            foreach (EditTarget target in EditState.AllTargets())
                foreach (Transform top in target.TopNodes)
                {
                    if (top == null) continue;
                    foreach (Renderer r in top.GetComponentsInChildren<Renderer>(true))
                    {
                        float d;
                        if (!r.bounds.IntersectRay(ray, out d)) continue;
                        bool typeOk = r is MeshRenderer || r is SkinnedMeshRenderer;
                        bool layerOk = (cam.cullingMask & (1 << r.gameObject.layer)) != 0;
                        bool contains = target.Contains(r.transform);
                        Material[] mats = r.sharedMaterials;
                        string shader = mats.Length > 0 && mats[0] != null && mats[0].shader != null ? mats[0].shader.name : "?";
                        string why = !r.gameObject.activeInHierarchy ? "非アクティブ" : !typeOk ? $"種類 {r.GetType().Name}" : !r.enabled ? "無効"
                                   : !layerOk ? $"レイヤー {r.gameObject.layer} がカメラに写らない" : !contains ? "対象の中身でない" : "描く";
                        Vector3 sz = r.bounds.size;
                        hits.Add(new KeyValuePair<float, string>(d,
                            $"  d={d:F2} '{target.PathText(r.transform)}' {r.GetType().Name} layer={r.gameObject.layer} " +
                            $"size=({sz.x:F2},{sz.y:F2},{sz.z:F2}) visible={r.isVisible} shadow={r.shadowCastingMode} " +
                            $"subs={mats.Length} shader='{shader}' → {why}"));
                    }
                }
            log.AppendLine($"[SME-PICK] レイが通る箱 {hits.Count} 個（手前から、最大 15）:");
            foreach (KeyValuePair<float, string> h in hits.OrderBy(h => h.Key).Take(15)) log.AppendLine(h.Value);

            log.AppendLine("[SME-PICK] GPU の判定（手前から、奥へ剥がして最大 5）:");
            var ex = new HashSet<Renderer>();
            for (int i = 0; i < 5; i++)
            {
                Candidate c = PickFront(screenPos, ex);
                if (c == null) { log.AppendLine("  （これより奥は無い）"); break; }
                float d;
                c.renderer.bounds.IntersectRay(ray, out d);
                log.AppendLine($"  {i + 1}. '{c.target.PathText(c.t)}' boxDist={d:F2}");
                ex.Add(c.renderer);
            }
            Plugin.Logger.LogInfo(log.ToString().TrimEnd());
        }

        /// <summary>番号 id を色にしたマテリアル（24bit を RGB に詰める）。深度は普段どおり手前が勝つ</summary>
        private static Material IdMaterial(int id, bool twoSided)
        {
            List<Material> pool = idMaterials[twoSided ? 1 : 0];
            while (pool.Count < id)
            {
                int n = pool.Count + 1;
                var m = new Material(idShader) { hideFlags = HideFlags.HideAndDontSave };
                m.SetColor("_Color", new Color32((byte)(n & 0xFF), (byte)((n >> 8) & 0xFF), (byte)((n >> 16) & 0xFF), 255));
                m.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                m.SetInt("_ZWrite", 1);
                m.SetInt("_Cull", (int)(twoSided ? UnityEngine.Rendering.CullMode.Off : UnityEngine.Rendering.CullMode.Back));
                pool.Add(m);
            }
            return pool[id - 1];
        }

        // ==================== 代用：描画範囲の箱 ====================

        private const int MaxTrianglesPerMesh = 200000;

        /// <summary>
        /// Renderer.bounds（ワールドの軸平行な箱）とレイの当たりで候補を手前から並べる。メッシュが読めるものは三角形まで見る。
        /// GPU ピッキングが使えないときの代用
        /// </summary>
        public static List<Candidate> PickByBounds(Vector2 screenPos)
        {
            var list = new List<Candidate>();
            Camera cam = Camera.main;
            if (cam == null) return list;
            Ray ray = cam.ScreenPointToRay(screenPos);

            foreach (EditTarget target in EditState.AllTargets())
            {
                foreach (Transform top in target.TopNodes)
                {
                    if (top == null) continue;
                    foreach (Renderer r in top.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || !r.enabled) continue;
                        if (!target.Contains(r.transform)) continue;   // アイテムにぶら下がった別のスタジオオブジェクト

                        Bounds b = r.bounds;
                        float d;
                        if (!b.IntersectRay(ray, out d)) continue;

                        var c = new Candidate
                        {
                            t = r.transform,
                            renderer = r,
                            target = target,
                            dist = d,
                            inside = b.Contains(ray.origin),
                            volume = b.size.x * b.size.y * b.size.z
                        };

                        float exactDist;
                        int tri = TryMeshHit(r, ray, out exactDist);
                        if (tri == 0) continue;                       // メッシュが読めて、当たらなかった
                        if (tri > 0) { c.exact = true; c.dist = exactDist; c.inside = false; }

                        list.Add(c);
                    }
                }
            }

            // 三角形で当たったもの → 箱の外から当たったもの → カメラが中にいる箱、の順。同じ組の中は手前から、
            // 同じくらいの距離なら小さいものを先に（大きな床や部屋の箱に負けないように）
            return list.OrderBy(c => c.exact ? 0 : c.inside ? 2 : 1)
                       .ThenBy(c => Mathf.Round(c.dist * 20f) / 20f)
                       .ThenBy(c => c.volume)
                       .ToList();
        }

        /// <summary>1: 当たった / 0: 読めて外れた / -1: 読めない（箱の結果を使う）</summary>
        private static int TryMeshHit(Renderer r, Ray ray, out float dist)
        {
            dist = float.MaxValue;
            if (r.isPartOfStaticBatch) return -1;   // 結合メッシュになっていて、自分の範囲が分からない

            Mesh mesh = null;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null) mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable) return -1;
            if (r is SkinnedMeshRenderer) return -1;   // 骨で変形した後の形は sharedMesh と違う

            int[] tris = mesh.triangles;
            if (tris.Length / 3 > MaxTrianglesPerMesh) return -1;
            Vector3[] v = mesh.vertices;

            // レイをメッシュのローカル空間へ持ち込む（頂点を全部ワールドへ変換するより安い）
            Matrix4x4 w2l = r.transform.worldToLocalMatrix;
            Vector3 o = w2l.MultiplyPoint3x4(ray.origin);
            Vector3 dir = w2l.MultiplyVector(ray.direction);

            bool hit = false;
            float best = float.MaxValue;
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                float t;
                if (RayTriangle(o, dir, v[tris[i]], v[tris[i + 1]], v[tris[i + 2]], out t) && t < best) { best = t; hit = true; }
            }
            if (!hit) return 0;

            Vector3 hitWorld = r.transform.localToWorldMatrix.MultiplyPoint3x4(o + dir * best);
            dist = Vector3.Distance(ray.origin, hitWorld);
            return 1;
        }

        /// <summary>Möller–Trumbore。両面で当てる</summary>
        private static bool RayTriangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (det > -1e-8f && det < 1e-8f) return false;
            float inv = 1f / det;
            Vector3 s = o - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(d, q) * inv;
            if (w < 0f || u + w > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t > 0f;
        }


        // ==================== 選んだノードの枠線 ====================
        // 選んだもの全部に、ノードの下の Renderer 全部を包む箱を描く。主の選択は黄色、ほかは橙。
        // マップのルートを選ぶと Renderer が数千になるので、選択が変わったときと 15 フレームごとにだけ測る。

        public class Highlighted
        {
            public Transform t;
            public EditTarget target;
            public bool primary;
        }

        private static Material lineMat;
        private static bool hooked;
        private static List<Highlighted> highlights = new List<Highlighted>();
        private static int highlightVersion, cachedVersion = -1, cachedFrame;
        private static readonly List<KeyValuePair<Bounds, Color>> cachedBoxes = new List<KeyValuePair<Bounds, Color>>();

        public static void SetHighlights(List<Highlighted> list)
        {
            highlights = list ?? new List<Highlighted>();
            highlightVersion++;
        }

        public static void Hook()
        {
            if (hooked) return;
            hooked = true;
            Camera.onPostRender += OnPostRender;
        }

        private static void OnPostRender(Camera cam)
        {
            if (highlights.Count == 0 || cam != Camera.main) return;

            if (cachedVersion != highlightVersion || Time.frameCount - cachedFrame >= 15)
            {
                cachedVersion = highlightVersion;
                cachedFrame = Time.frameCount;
                cachedBoxes.Clear();
                foreach (Highlighted h in highlights)
                {
                    if (h.t == null) continue;
                    bool any = false;
                    Bounds b = new Bounds(h.t.position, Vector3.one * 0.1f);
                    foreach (Renderer r in h.t.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                        if (h.target != null && !h.target.Contains(r.transform)) continue;
                        if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                    }
                    Color c = !any ? new Color(0.4f, 0.8f, 1f)   // Renderer の無いノード（空のグループ）
                            : h.primary ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.5f, 0.15f);
                    cachedBoxes.Add(new KeyValuePair<Bounds, Color>(b, c));
                }
            }

            if (lineMat == null)
            {
                Shader sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null) return;
                lineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                lineMat.SetInt("_ZWrite", 0);
                lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            }

            int[] e = { 0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7 };
            lineMat.SetPass(0);
            GL.PushMatrix();
            GL.Begin(GL.LINES);
            foreach (KeyValuePair<Bounds, Color> box in cachedBoxes)
            {
                Vector3 mn = box.Key.min, mx = box.Key.max;
                Vector3[] p =
                {
                    new Vector3(mn.x, mn.y, mn.z), new Vector3(mx.x, mn.y, mn.z), new Vector3(mx.x, mn.y, mx.z), new Vector3(mn.x, mn.y, mx.z),
                    new Vector3(mn.x, mx.y, mn.z), new Vector3(mx.x, mx.y, mn.z), new Vector3(mx.x, mx.y, mx.z), new Vector3(mn.x, mx.y, mx.z)
                };
                GL.Color(box.Value);
                for (int i = 0; i < e.Length; i++) GL.Vertex(p[e[i]]);
            }
            GL.End();
            GL.PopMatrix();
        }
    }
}
