using System.Collections.Generic;
using System.Linq;
using HS2MapEdit;
using HS2MapEdit.Unbatch;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// 静的バッチのマップで、動かしたオブジェクトだけを静的バッチから外す（v0.4.0.0、案②）。
    /// と、マップの焼き込み照明の切り替え。
    ///
    /// マップが読み込まれたら、静的バッチがあれば裏で元のバンドルの準備（初回はキャッシュ作り）を始める。
    /// 位置・回転・拡縮を触ったノードは、準備ができていればその場で、まだなら準備が終わったときに差し替える。
    /// 表示/非表示だけなら差し替えない（静的バッチのままでも効く）。
    /// </summary>
    internal static class Unbatcher
    {
        private static GameObject mapRoot;
        private static MapBundleSource source;
        private static string unavailable;          // 使えない理由（バニラのマップ等）。null なら使える
        private static bool hasStatic;
        private static readonly List<Transform> queue = new List<Transform>();
        private static int unbatchedCount;

        public static bool HasStatic { get { return hasStatic; } }

        /// <summary>パネルに出す状態。静的バッチが無ければ空</summary>
        public static string StatusText
        {
            get
            {
                if (!hasStatic) return "";
                // v0.21.0.0: 理由と進み具合は MapBundleSource が作る文。決まった文（準備中など）だけ表で訳し、ほかは原文のまま
                if (unavailable != null) return UiText.F("静的バッチ: 動かせない（{0}）", UiText.LOpt(unavailable));
                if (source == null) return "";
                switch (source.Status)
                {
                    case MapBundleSource.State.Preparing: return UiText.F("静的バッチ: {0}…", UiText.LOpt(source.Message));
                    case MapBundleSource.State.Ready: return UiText.F("静的バッチ: 準備完了（外したもの {0} 個）", unbatchedCount);
                    default: return UiText.F("静的バッチ: 失敗（{0}）", UiText.LOpt(source.Message));
                }
            }
        }

        public static bool Ready { get { return source != null && source.Status == MapBundleSource.State.Ready; } }

        public static void Update()
        {
            MapTarget m = EditState.CurrentMap();
            GameObject root = m != null ? m.mapRoot : null;
            if (root != mapRoot)
            {
                Reset();
                mapRoot = root;
                if (m != null) Begin(m);
            }
            if (m == null) return;

            // 焼き込み照明: 設定（シーンに保存される値）に合わせる
            if (m.info.noLightmap != LightmapToggle.IsDisabled)
            {
                int n = m.info.noLightmap ? LightmapToggle.Disable(m.TopNodes) : LightmapToggle.Restore();
                Plugin.Logger.LogInfo($"[SME-LIGHTMAP] 焼き込み照明を{(m.info.noLightmap ? "外した" : "戻した")}（{n} 個）");
            }

            if (Ready && queue.Count > 0) Flush(m);
        }

        private static void Begin(MapTarget m)
        {
            hasStatic = MapBundleSource.HasStaticBatched(m.TopNodes);
            if (!hasStatic) return;
            string why;
            source = MapBundleSource.Create(m.info.bundle, m.info.asset, s => Plugin.Logger.LogInfo("[SME-UNBATCH] " + s), out why);
            if (source == null)
            {
                unavailable = why;
                Plugin.Logger.LogWarning($"[SME-UNBATCH] {m.info}: 静的バッチのものは動かせない（{why}）");
                return;
            }
            Plugin.Logger.LogInfo($"[SME-UNBATCH] {m.info}: 静的バッチあり。元のバンドルの準備を始める");
            Plugin.Instance.StartCoroutine(source.Prepare());
        }

        private static void Reset()
        {
            if (source != null) source.Dispose();
            source = null;
            unavailable = null;
            hasStatic = false;
            queue.Clear();
            unbatchedCount = 0;
            LightmapToggle.Forget();   // 前のマップのものは消えている
        }

        /// <summary>
        /// 位置・回転・拡縮を触ったノード。配下に静的バッチのものがあれば差し替えを予約する
        /// </summary>
        public static void Request(EditTarget target, Transform t)
        {
            if (!(target is MapTarget) || t == null || !hasStatic || source == null) return;
            if (!t.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.isPartOfStaticBatch)) return;
            if (!queue.Contains(t)) queue.Add(t);
            if (Ready) Flush((MapTarget)target);
        }

        /// <summary>
        /// 準備ができていれば、t の配下の静的バッチのものをその場で外す（複製の直前。v0.7.0.0）。
        /// 準備中・使えないなら何もしない（呼ぶ側が静的バッチの残りを見て複製をやめる）
        /// </summary>
        public static void UnbatchNow(MapTarget m, Transform t)
        {
            if (m == null || t == null || !Ready) return;
            if (!t.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.isPartOfStaticBatch)) return;
            queue.Remove(t);
            var errors = new List<string>();
            int n = source.UnbatchSubtree(t, m.TopNodes, EditState.Exclude, errors);
            unbatchedCount += n;
            if (n > 0) Plugin.Logger.LogInfo($"[SME-UNBATCH] 複製のために静的バッチから外した: {n} 個");
            foreach (string e in errors.Take(10)) Plugin.Logger.LogWarning("[SME-UNBATCH] " + e);
        }

        /// <summary>
        /// このマップの静的バッチの準備が決着したか（準備完了・失敗・使えない・静的バッチ無し）。
        /// 保存された複製を作るのは決着してから（静的バッチの元を外してからでないと複製できない）
        /// </summary>
        public static bool IsSettledFor(MapTarget m)
        {
            if (m == null || m.mapRoot != mapRoot) return false;   // まだこのマップを見ていない（Update が次のフレームで見る）
            return !hasStatic || source == null || source.Status != MapBundleSource.State.Preparing;
        }

        private static void Flush(MapTarget m)
        {
            var errors = new List<string>();
            int n = 0;
            foreach (Transform t in queue.ToList())
                if (t != null) n += source.UnbatchSubtree(t, m.TopNodes, EditState.Exclude, errors);
            queue.Clear();
            unbatchedCount += n;
            if (n > 0) Plugin.Logger.LogInfo($"[SME-UNBATCH] 静的バッチから外した: {n} 個");
            foreach (string e in errors.Take(10)) Plugin.Logger.LogWarning("[SME-UNBATCH] " + e);
            if (errors.Count > 10) Plugin.Logger.LogWarning($"[SME-UNBATCH] ほか {errors.Count - 10} 件");
        }
    }
}
