using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using UnityEngine;

// HS2 Studio Map Editor と HS2 Custom Map Director が共有する。両方の csproj からリンクする。
// 依存は UnityEngine / System と AssetsTools.NET 3.0（netstandard2.0。netstandard.dll ファサードを同梱）。
namespace HS2MapEdit.Unbatch
{
    /// <summary>
    /// マップ1つぶんの「元のバンドル」。静的バッチのオブジェクトを、元のバンドルから自分の区画を切り出した
    /// メッシュに差し替え、静的バッチから外す（2026-10-20 決定の案②。ファイルは作り変えない）。
    ///
    /// 静的バッチは、ビルド時に複数のメッシュを1本の結合メッシュにまとめ、頂点をワールドで焼き込む。
    /// 結合メッシュは実行時に CPU から読めない（m_IsReadable=False）ので、zipmod の中のバンドルを読む。
    ///   区画     = MeshRenderer.m_StaticBatchInfo {firstSubMesh, subMeshCount}
    ///   頂点     = ワールドで焼き込み済み → ファイルの Transform から求めたワールド行列の逆で戻す
    ///   ライトマップの位置 = UV1 に焼き込み済み → lightmapScaleOffset を (1,1,0,0) に
    ///   外し方   = MeshFilter.sharedMesh を差し替えて、internal の Renderer.SetStaticBatchInfo(0, 0)
    /// 手順は tools/unbatch_map.py（検証用）と同じ。
    ///
    /// 読み方（2026-10-20 実測）:
    ///   マップ MOD のデータブロックは LZMA で、AssetsTools.NET の C# 展開はスタジオで 38MB に 200 秒かかる。
    ///   Unity の AssetBundle.RecompressAssetBundleAsync で無圧縮にして BepInEx/cache に置き（Cafe 2 秒、
    ///   Tiny Room 300MB で 20 秒、2回目からは不要）、目次は自前で読んで、中のファイルはディスクの範囲として渡す。
    ///   zipmod の場所は Sideloader の内部表（Zipmods → BundleInfos）から引く。
    ///   バニラのマップは abdata のバンドルをそのまま読む（全部 LZ4HC。2026-10-28）。
    /// </summary>
    public class MapBundleSource : IDisposable
    {
        public enum State { Preparing, Ready, Failed }

        public State Status { get; private set; }
        public string Message { get; private set; }
        public readonly string BundlePath;
        public readonly string AssetName;

        private readonly Action<string> log;
        private string archive;
        private long offset;
        private string cache;

        private FileStream fs;
        private AssetsManager am;
        private List<AssetsFileInstance> files;
        private AssetsFileInstance scene;

        // ファイルの中の階層（シーン側）
        private class Tr
        {
            public long go, father;
            public long[] children;
            public int rootOrder;
            public Vector3 pos, scl;
            public Quaternion rot;
        }
        private Dictionary<long, Tr> tr;
        private Dictionary<long, string> goName;
        private Dictionary<long, long> trOfGo;
        private List<long> roots;
        private Dictionary<long, int[]> batchOfGo;          // firstSubMesh, subMeshCount
        private Dictionary<long, AssetTypeValueField> meshRefOfGo;
        private readonly Dictionary<string, CombinedMesh> meshes = new Dictionary<string, CombinedMesh>();

        private static readonly MethodInfo SetStaticBatchInfo =
            typeof(Renderer).GetMethod("SetStaticBatchInfo", BindingFlags.Instance | BindingFlags.NonPublic);

        private MapBundleSource(string bundlePath, string assetName, Action<string> log)
        {
            BundlePath = bundlePath;
            AssetName = assetName ?? "";
            this.log = log ?? (s => { });
            Status = State.Preparing;
            Message = "準備中";
        }

        // ==================== 作る・準備する ====================

        /// <summary>
        /// Sideloader の zipmod に入ったマップ、またはゲームの abdata に置かれたバニラのマップなら作る。
        /// 無ければ null と理由（圧縮されたエントリ、どちらにも見つからない等）。
        /// zipmod を先に探す（Sideloader はバニラのバンドルを上書きできるので、読まれているのはそちら）
        /// </summary>
        public static MapBundleSource Create(string bundlePath, string assetName, Action<string> log, out string why)
        {
            why = null;
            var s = new MapBundleSource(bundlePath, assetName, log);
            string slWhy;
            if (FindInSideloader(bundlePath, out s.archive, out s.offset, out slWhy))
            {
                if (s.offset <= 0) { why = "zipmod の中で圧縮されたエントリ（未対応）"; return null; }
            }
            else if (!FindInAbdata(bundlePath, out s.archive, out s.offset))
            {
                why = slWhy + "。abdata にも無い";
                return null;
            }

            var fi = new FileInfo(s.archive);
            string key = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{bundlePath}";
            string dir = Path.Combine(Path.Combine(Path.Combine(Application.dataPath, ".."), "BepInEx"), Path.Combine("cache", "HS2MapEdit_Unbatch"));
            Directory.CreateDirectory(dir);
            s.cache = Path.Combine(dir, Hash(key) + ".unity3d");
            return s;
        }

        /// <summary>Unity の再圧縮をこれ以上は待たない（本編で止まったことがある。2026-10-20）</summary>
        private const float RecompressTimeout = 300f;

        /// <summary>コルーチン。キャッシュが無ければ作り、開いて目録を作る。終わると Status が Ready か Failed になる</summary>
        public IEnumerator Prepare()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool ok = true;
            if (!File.Exists(cache))
            {
                CleanStale();
                // スタジオと本編が同時に作っても衝突しないよう、一時ファイルはプロセスごとに分ける
                string pid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
                string tmp = cache + "." + pid + ".tmp";

                bool lzma = true;
                try
                {
                    using (var f = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        f.Position = offset;
                        lzma = FastBundle.Read(f).hasLzma;
                    }
                }
                catch (Exception e) { Fail("バンドルの目次が読めない: " + e.Message); ok = false; }

                if (ok && !lzma)
                {
                    // LZ4（と無圧縮）は自前で展開する。大きいので別スレッドで（メインスレッドが固まらないように）
                    Message = "キャッシュを作っている（初回だけ）";
                    Exception err = null;
                    bool done = false;
                    var th = new System.Threading.Thread(() =>
                    {
                        try
                        {
                            using (var src = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                            {
                                src.Position = offset;
                                FastBundle.UnpackLz4To(src, dst);
                            }
                        }
                        catch (Exception e) { err = e; }
                        finally { done = true; }
                    }) { IsBackground = true, Name = "HS2MapEdit.Unbatch" };
                    th.Start();
                    while (!done) yield return null;
                    if (err != null) { Fail("LZ4 の展開に失敗: " + err.Message); TryDelete(tmp); ok = false; }
                    else ok = Commit(tmp);
                    if (ok) log($"キャッシュを作った（LZ4 を展開）{sw.ElapsedMilliseconds}ms: {Path.GetFileName(cache)}");
                }
                else if (ok)
                {
                    // LZMA は Unity の再圧縮で無圧縮にする（C# の展開は遅すぎる）
                    string src = cache + "." + pid + ".src";
                    AssetBundleRecompressOperation op = null;
                    try
                    {
                        Message = "キャッシュを作っている（初回だけ）";
                        CopyOut(src);
                        op = AssetBundle.RecompressAssetBundleAsync(src, tmp, BuildCompression.UncompressedRuntime, 0, UnityEngine.ThreadPriority.High);
                    }
                    catch (Exception e) { Fail("切り出しに失敗: " + e.Message); ok = false; }
                    if (op != null)
                    {
                        float t0 = Time.realtimeSinceStartup, nextLog = 15f;
                        while (!op.isDone)
                        {
                            float el = Time.realtimeSinceStartup - t0;
                            if (el > RecompressTimeout)
                            {
                                Fail($"Unity の再圧縮が {RecompressTimeout:0} 秒で終わらない（進み具合 {op.progress:P0}）。静的バッチのものは動かさない");
                                ok = false;
                                break;
                            }
                            if (el > nextLog) { log($"Unity の再圧縮を待っている {el:0} 秒（進み具合 {op.progress:P0}）"); nextLog += 15f; }
                            yield return null;
                        }
                        if (ok)
                        {
                            TryDelete(src);
                            if (!op.success) { Fail("Unity の再圧縮に失敗: " + op.humanReadableResult); TryDelete(tmp); ok = false; }
                            else ok = Commit(tmp);
                        }
                    }
                    if (ok) log($"キャッシュを作った（Unity の再圧縮）{sw.ElapsedMilliseconds}ms: {Path.GetFileName(cache)}");
                }
            }
            if (!ok) yield break;

            try
            {
                Open();
                Status = State.Ready;
                Message = "準備完了";
                log($"準備完了 {sw.ElapsedMilliseconds}ms（静的バッチ {batchOfGo.Count} 個、結合メッシュ {meshRefOfGo.Values.Select(m => m["m_PathID"].AsLong).Distinct().Count()} 本）");
            }
            catch (Exception e) { Fail("読み込みに失敗: " + e); Dispose(); }
        }

        /// <summary>一時ファイルをキャッシュとして確定する。ほかのプロセスが先に作っていれば自分のは捨てる</summary>
        private bool Commit(string tmp)
        {
            try
            {
                if (File.Exists(cache)) TryDelete(tmp);
                else File.Move(tmp, cache);
                return true;
            }
            catch (Exception e) { Fail("キャッシュの保存に失敗: " + e.Message); return false; }
        }

        /// <summary>途中で止まった一時ファイル（30 分以上前のもの）を消す</summary>
        private void CleanStale()
        {
            try
            {
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(cache)))
                {
                    if (!(f.EndsWith(".src") || f.EndsWith(".tmp"))) continue;
                    if ((DateTime.Now - File.GetLastWriteTime(f)).TotalMinutes < 30) continue;
                    TryDelete(f);
                    log("古い一時ファイルを消した: " + Path.GetFileName(f));
                }
            }
            catch { }
        }

        private void Fail(string msg)
        {
            Status = State.Failed;
            Message = msg;
            log(msg);
        }

        private void CopyOut(string dst)
        {
            using (var f = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                f.Position = offset;
                long size = FastBundle.ReadTotalSize(f);
                f.Position = offset;
                using (var o = new FileStream(dst, FileMode.Create, FileAccess.Write))
                {
                    var buf = new byte[1 << 20];
                    for (long left = size; left > 0;)
                    {
                        int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) throw new EndOfStreamException();
                        o.Write(buf, 0, n);
                        left -= n;
                    }
                }
            }
        }

        private void Open()
        {
            fs = new FileStream(cache, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            FastBundle.Info bi = FastBundle.Read(fs);
            if (!bi.uncompressed) throw new InvalidDataException("キャッシュが無圧縮になっていない");
            am = new AssetsManager();
            files = new List<AssetsFileInstance>();
            foreach (FastBundle.Node n in bi.nodes.Where(n => n.IsSerializedFile))
                files.Add(am.LoadAssetsFile(new Slice(fs, bi.dataStart + n.offset, n.size), n.name, false));

            // シーンのファイル。名前は BuildPlayer-<シーン名>（sharedAssets は資産の置き場）
            scene = files.FirstOrDefault(f => string.Equals(f.name, "BuildPlayer-" + AssetName, StringComparison.OrdinalIgnoreCase))
                 ?? files.First(f => !f.name.EndsWith(".sharedAssets", StringComparison.OrdinalIgnoreCase));

            goName = new Dictionary<long, string>();
            foreach (AssetFileInfo info in scene.file.GetAssetsOfType(AssetClassID.GameObject))
                goName[info.PathId] = am.GetBaseField(scene, info)["m_Name"].AsString;

            tr = new Dictionary<long, Tr>();
            trOfGo = new Dictionary<long, long>();
            foreach (AssetFileInfo info in scene.file.GetAssetsOfType(AssetClassID.Transform))
            {
                AssetTypeValueField f = am.GetBaseField(scene, info);
                var t = new Tr
                {
                    go = f["m_GameObject"]["m_PathID"].AsLong,
                    father = f["m_Father"]["m_PathID"].AsLong,
                    children = f["m_Children"]["Array"].Children.Select(c => c["m_PathID"].AsLong).ToArray(),
                    rootOrder = f["m_RootOrder"].IsDummy ? 0 : f["m_RootOrder"].AsInt,
                    pos = V3(f["m_LocalPosition"]),
                    rot = Q(f["m_LocalRotation"]),
                    scl = V3(f["m_LocalScale"])
                };
                tr[info.PathId] = t;
                trOfGo[t.go] = info.PathId;
            }
            roots = tr.Where(kv => kv.Value.father == 0).OrderBy(kv => kv.Value.rootOrder).ThenBy(kv => kv.Key).Select(kv => kv.Key).ToList();

            batchOfGo = new Dictionary<long, int[]>();
            foreach (AssetFileInfo info in scene.file.GetAssetsOfType(AssetClassID.MeshRenderer))
            {
                AssetTypeValueField f = am.GetBaseField(scene, info);
                int count = f["m_StaticBatchInfo"]["subMeshCount"].AsInt;
                if (count > 0) batchOfGo[f["m_GameObject"]["m_PathID"].AsLong] = new[] { f["m_StaticBatchInfo"]["firstSubMesh"].AsInt, count };
            }
            meshRefOfGo = new Dictionary<long, AssetTypeValueField>();
            foreach (AssetFileInfo info in scene.file.GetAssetsOfType(AssetClassID.MeshFilter))
            {
                AssetTypeValueField f = am.GetBaseField(scene, info);
                long go = f["m_GameObject"]["m_PathID"].AsLong;
                if (batchOfGo.ContainsKey(go)) meshRefOfGo[go] = f["m_Mesh"];
            }
        }

        public void Dispose()
        {
            meshes.Clear();
            try { if (am != null) am.UnloadAll(true); } catch { }
            am = null;
            if (fs != null) { fs.Dispose(); fs = null; }
            if (Status == State.Ready) { Status = State.Failed; Message = "閉じた"; }
        }

        // ==================== 差し替え ====================

        /// <summary>
        /// t とその配下の、静的バッチの MeshRenderer を全部差し替える。差し替えた数を返す。
        /// 親（グループ）を動かしたときも中身が付いてくるように、配下まで見る。
        /// roots はマップのシーンのルート（保存形式のパスの起点）、exclude は照合から外すもの（スタジオでは他のスタジオオブジェクト）
        /// </summary>
        public int UnbatchSubtree(Transform t, IList<Transform> rootsRuntime, Func<Transform, bool> exclude, List<string> errors)
        {
            if (Status != State.Ready || t == null) return 0;
            int n = 0;
            foreach (MeshRenderer r in t.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.isPartOfStaticBatch) continue;
                string err;
                if (Unbatch(r, rootsRuntime, exclude, out err)) n++;
                else errors?.Add($"{r.name}: {err}");
            }
            return n;
        }

        public bool Unbatch(MeshRenderer r, IList<Transform> rootsRuntime, Func<Transform, bool> exclude, out string error)
        {
            error = null;
            try
            {
                if (Status != State.Ready) { error = "準備ができていない"; return false; }
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null) { error = "MeshFilter が無い"; return false; }

                // 実行時のパス（マップのルートから）→ ファイルの中の同じオブジェクト
                string[] names; int[] dups;
                if (!MapEditFormat.TryBuildPathFromRoots(rootsRuntime, r.transform, exclude, out names, out dups))
                { error = "マップのルートの下として辿れない"; return false; }
                long trId = Find(names, dups);
                if (trId == 0) { error = "ファイルの中に同じパスが無い: " + string.Join("/", names); return false; }
                long go = tr[trId].go;
                int[] batch;
                AssetTypeValueField meshRef;
                if (!batchOfGo.TryGetValue(go, out batch) || !meshRefOfGo.TryGetValue(go, out meshRef))
                { error = "ファイルの上では静的バッチではない"; return false; }

                CombinedMesh cm = LoadCombined(meshRef);
                Matrix4x4 W = WorldOf(trId);
                Mesh m = cm.Build(batch[0], batch[1], W);
                m.name = r.name + " (unbatched)";

                mf.sharedMesh = m;
                SetStaticBatchInfo.Invoke(r, new object[] { 0, 0 });
                int lm = r.lightmapIndex;
                if (lm >= 0 && lm < 0xFFFE) r.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
                LightmapToggle.OnUnbatched(r);
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private long Find(string[] names, int[] dups)
        {
            if (names.Length == 0) return 0;
            long cur = Pick(roots, names[0], dups.Length > 0 ? dups[0] : 0);
            for (int i = 1; i < names.Length && cur != 0; i++)
                cur = Pick(tr[cur].children, names[i], dups.Length > i ? dups[i] : 0);
            return cur;
        }

        private long Pick(IEnumerable<long> ids, string name, int dup)
        {
            int n = 0;
            foreach (long id in ids)
            {
                Tr t;
                string nm;
                if (!tr.TryGetValue(id, out t) || !goName.TryGetValue(t.go, out nm) || nm != name) continue;
                if (n++ == dup) return id;
            }
            return 0;
        }

        private Matrix4x4 WorldOf(long trId)
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (long cur = trId; cur != 0 && tr.ContainsKey(cur); cur = tr[cur].father)
            {
                Tr t = tr[cur];
                m = Matrix4x4.TRS(t.pos, t.rot, t.scl) * m;
            }
            return m;
        }

        private CombinedMesh LoadCombined(AssetTypeValueField meshRef)
        {
            int fid = meshRef["m_FileID"].AsInt;
            long pid = meshRef["m_PathID"].AsLong;
            AssetsFileInstance file = fid == 0 ? scene
                : files.First(f => scene.file.Metadata.Externals[fid - 1].PathName.ToLowerInvariant().EndsWith(f.name.ToLowerInvariant()));
            string key = file.name + "#" + pid;
            CombinedMesh cm;
            if (!meshes.TryGetValue(key, out cm))
                meshes[key] = cm = new CombinedMesh(am.GetBaseField(file, file.file.GetAssetInfo(pid)));
            return cm;
        }

        private static Vector3 V3(AssetTypeValueField f) { return new Vector3(f["x"].AsFloat, f["y"].AsFloat, f["z"].AsFloat); }
        private static Quaternion Q(AssetTypeValueField f) { return new Quaternion(f["x"].AsFloat, f["y"].AsFloat, f["z"].AsFloat, f["w"].AsFloat); }

        // ==================== Sideloader ====================

        private static bool FindInSideloader(string bundlePath, out string archive, out long offset, out string why)
        {
            archive = null; offset = -1; why = null;
            try
            {
                Type sl = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Sideloader.Sideloader", false)).FirstOrDefault(t => t != null);
                if (sl == null) { why = "Sideloader が見つからない"; return false; }
                var zipmods = sl.GetField("Zipmods", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null) as IDictionary;
                if (zipmods == null) { why = "Sideloader の内部表が読めない"; return false; }
                foreach (DictionaryEntry kv in zipmods)
                {
                    var infos = kv.Value.GetType().GetField("BundleInfos")?.GetValue(kv.Value) as IEnumerable;
                    if (infos == null) continue;
                    foreach (object bi in infos)
                    {
                        Type bt = bi.GetType();
                        string trimmed = (string)bt.GetProperty("BundleTrimmedPath").GetValue(bi, null);
                        if (!string.Equals(trimmed, bundlePath, StringComparison.OrdinalIgnoreCase)) continue;
                        archive = (string)bt.GetProperty("ArchiveFilename").GetValue(bi, null);
                        offset = (long)bt.GetProperty("StreamOffset").GetValue(bi, null);
                        return true;
                    }
                }
                why = "Sideloader の表に無い（バニラのマップ？）";
                return false;
            }
            catch (Exception e) { why = "Sideloader の内部表の読み取りに失敗: " + e.Message; return false; }
        }

        /// <summary>
        /// バニラのマップ。ゲーム（スタジオ）のフォルダの abdata にあるバンドルそのもの（2026-10-28、段取り③）。
        /// バニラは全部 LZ4HC なので、zipmod と同じく自前で展開してキャッシュにする
        /// </summary>
        private static bool FindInAbdata(string bundlePath, out string archive, out long offset)
        {
            archive = null; offset = -1;
            if (string.IsNullOrEmpty(bundlePath)) return false;
            try
            {
                string p = Path.GetFullPath(Path.Combine(Path.Combine(Path.Combine(Application.dataPath, ".."), "abdata"), bundlePath));
                if (!File.Exists(p)) return false;
                archive = p;
                offset = 0;
                return true;
            }
            catch { return false; }
        }

        private static string Hash(string s)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
        }

        private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

        /// <summary>シーンに静的バッチのものがあるか（準備を始めるかの判断）</summary>
        public static bool HasStaticBatched(IEnumerable<Transform> rootsRuntime)
        {
            foreach (Transform t in rootsRuntime)
                if (t != null && t.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.isPartOfStaticBatch)) return true;
            return false;
        }
    }

    /// <summary>結合メッシュ1本。頂点と索引をバイト列のまま持ち、区画ごとに普通のメッシュを組み立てる</summary>
    internal class CombinedMesh
    {
        private readonly byte[] data, ib;
        private readonly int vcount, stride;
        private readonly bool idx32;
        private readonly List<int[]> chans = new List<int[]>();   // offset, format, dim（stream 0 のみ）
        private readonly List<int[]> subs = new List<int[]>();    // firstByte, indexCount, baseVertex, topology

        public CombinedMesh(AssetTypeValueField mesh)
        {
            if (mesh["m_MeshCompression"].AsInt != 0) throw new NotSupportedException("圧縮メッシュ");
            AssetTypeValueField sd = mesh["m_StreamData"];
            if (!sd.IsDummy && !string.IsNullOrEmpty(sd["path"].AsString)) throw new NotSupportedException(".resS の頂点");
            AssetTypeValueField vd = mesh["m_VertexData"];
            vcount = (int)vd["m_VertexCount"].AsUInt;
            data = vd["m_DataSize"].AsByteArray;
            stride = vcount > 0 ? data.Length / vcount : 0;
            foreach (AssetTypeValueField c in vd["m_Channels"]["Array"].Children)
            {
                int dim = c["dimension"].AsInt & 0xF;
                if (dim > 0 && c["stream"].AsInt != 0) throw new NotSupportedException("複数ストリームの頂点");
                chans.Add(new[] { c["offset"].AsInt, c["format"].AsInt, dim });
            }
            ib = mesh["m_IndexBuffer"]["Array"].AsByteArray;
            idx32 = mesh["m_IndexFormat"].AsInt == 1;
            foreach (AssetTypeValueField s in mesh["m_SubMeshes"]["Array"].Children)
                subs.Add(new[] { (int)s["firstByte"].AsUInt, (int)s["indexCount"].AsUInt, (int)s["baseVertex"].AsUInt, s["topology"].AsInt });
        }

        /// <summary>区画 [first, first+count) を、W の逆で元の位置基準へ戻したメッシュにする</summary>
        public Mesh Build(int first, int count, Matrix4x4 W)
        {
            Matrix4x4 Winv = W.inverse, WT = W.transpose;
            var tris = new List<int[]>();
            for (int k = first; k < first + count; k++)
            {
                int[] s = subs[k];
                if (s[3] != 0) throw new NotSupportedException("三角形以外のトポロジ");
                var t = new int[s[1]];
                for (int i = 0; i < s[1]; i++)
                    t[i] = (idx32 ? (int)BitConverter.ToUInt32(ib, s[0] + i * 4) : BitConverter.ToUInt16(ib, s[0] + i * 2)) + s[2];
                tris.Add(t);
            }
            int[] used = tris.SelectMany(t => t).Distinct().OrderBy(v => v).ToArray();
            var remap = new Dictionary<int, int>(used.Length);
            for (int i = 0; i < used.Length; i++) remap[used[i]] = i;

            var m = new Mesh();
            if (used.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            var pos = new List<Vector3>(used.Length);
            foreach (int v in used) pos.Add(Winv.MultiplyPoint3x4(Vec3(v, 0)));
            m.SetVertices(pos);
            if (Has(1))
            {
                // 焼き込みは n_w ∝ (L^-1)^T n_l なので n_l ∝ L^T n_w
                var nrm = new List<Vector3>(used.Length);
                foreach (int v in used) nrm.Add(WT.MultiplyVector(Vec3(v, 1)).normalized);
                m.SetNormals(nrm);
            }
            if (Has(2))
            {
                // t_w = L t_l なので t_l = L^-1 t_w（w は符号なのでそのまま）
                var tan = new List<Vector4>(used.Length);
                foreach (int v in used)
                {
                    Vector4 t = Vec4(v, 2);
                    Vector3 t3 = Winv.MultiplyVector(new Vector3(t.x, t.y, t.z)).normalized;
                    tan.Add(new Vector4(t3.x, t3.y, t3.z, t.w));
                }
                m.SetTangents(tan);
            }
            if (Has(3))
            {
                var col = new List<Color>(used.Length);
                foreach (int v in used) { Vector4 c = Vec4(v, 3); col.Add(new Color(c.x, c.y, c.z, c.w)); }
                m.SetColors(col);
            }
            for (int u = 0; u < 4; u++)   // UV0..UV3（2018 のチャンネル 4..7）
            {
                if (!Has(4 + u)) continue;
                var uv = new List<Vector4>(used.Length);
                foreach (int v in used) uv.Add(Vec4(v, 4 + u));
                m.SetUVs(u, uv);
            }

            m.subMeshCount = tris.Count;
            for (int i = 0; i < tris.Count; i++)
                m.SetTriangles(tris[i].Select(v => remap[v]).ToArray(), i, true);
            m.RecalculateBounds();
            return m;
        }

        private bool Has(int ch) { return chans.Count > ch && chans[ch][2] > 0; }

        private Vector3 Vec3(int v, int ch) { Vector4 x = Vec4(v, ch); return new Vector3(x.x, x.y, x.z); }

        private Vector4 Vec4(int v, int ch)
        {
            int[] c = chans[ch];
            int at = v * stride + c[0], sz = CompSize(c[1]);
            var r = new Vector4(0, 0, 0, 0);
            for (int i = 0; i < c[2] && i < 4; i++) r[i] = Comp(at + i * sz, c[1]);
            return r;
        }

        // 2018 の VertexFormat: 0=Float 1=Float16 2=Color(UNorm8x4) 3=UNorm8 4=SNorm8 5=UNorm16 6=SNorm16
        private float Comp(int at, int fmt)
        {
            switch (fmt)
            {
                case 0: return BitConverter.ToSingle(data, at);
                case 1: return Mathf.HalfToFloat(BitConverter.ToUInt16(data, at));
                case 2:
                case 3: return data[at] / 255f;
                case 4: return Math.Max((sbyte)data[at] / 127f, -1f);
                case 5: return BitConverter.ToUInt16(data, at) / 65535f;
                case 6: return Math.Max(BitConverter.ToInt16(data, at) / 32767f, -1f);
                default: throw new NotSupportedException("頂点の形式 " + fmt);
            }
        }

        private static int CompSize(int fmt) { switch (fmt) { case 0: return 4; case 1: case 5: case 6: return 2; default: return 1; } }
    }
}
