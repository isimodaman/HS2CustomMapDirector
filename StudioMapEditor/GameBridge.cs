using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HS2MapEdit;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// 本編で CMD から呼ぶ窓口（v0.8.1.0）。CMD は型名 HS2StudioMapEditor.GameBridge を実行時に探して呼ぶ
    /// （アセンブリ参照も BepInDependency も無い。エディタが無ければ CMD が自分で当てる）。
    /// **型名とメソッドの形は配布後に変えない。** 受け渡す値は MapEditFormat.ToData の辞書（素の型だけ）。
    ///
    /// 対象は H シーンの元のマップだけ（2026-10-27 作者 の方針）。編集は CMD の設定（.json）に入る
    /// </summary>
    public static class GameBridge
    {
        /// <summary>今のマップの編集の数（ノードの編集＋複製）。マップが無ければ 0。CMD の保存ボタンの判定に使う</summary>
        public static int MapEditCount()
        {
            if (Plugin.InStudio) return 0;
            MapTarget m = EditState.CurrentMap();
            if (m == null) return 0;
            return EditState.CountEdits(m) + EditState.CountClones(m) + (m.info.noLightmap ? 1 : 0);
        }

        /// <summary>今のマップの編集を保存形式の辞書にする。編集が無ければ null</summary>
        public static Dictionary<string, object> ExportMapEdit()
        {
            if (Plugin.InStudio) return null;
            MapTarget m = EditState.CurrentMap();
            if (m == null) return null;
            var warnings = new List<string>();
            List<MapEditEntry> entries = EditState.BuildEntries(warnings).Where(e => e.itemKey < 0).ToList();
            List<MapEditClone> clones = EditState.BuildClones(m, warnings);
            foreach (string w in warnings.Take(20)) Plugin.Logger.LogWarning($"[SME-SAVE] {w}");
            if (entries.Count == 0 && clones.Count == 0 && !m.info.noLightmap) return null;
            Plugin.Logger.LogInfo($"[SME-SAVE] CMD の設定へ: マップ {m.info} の編集 {entries.Count} 件" +
                                  (clones.Count > 0 ? $"、複製 {clones.Count} 個" : "") + (m.info.noLightmap ? "、焼き込み照明を外す" : ""));
            return MapEditFormat.ToData(m.info, entries, clones);
        }

        /// <summary>
        /// CMD の設定を読み込んだ。今のマップの編集をやめて、設定の編集で置き換える（data が null なら編集なしにする）。
        /// 当てるのはマップが揃ってから（Update）。複製があれば静的バッチの準備の決着も待つ
        /// </summary>
        public static void ImportMapEdit(int version, IDictionary data)
        {
            if (Plugin.InStudio) return;
            pendingSet = true;
            pendingVersion = version;
            pendingData = data;
            pendingSince = Time.frameCount;
        }

        private static bool pendingSet;
        private static int pendingVersion;
        private static IDictionary pendingData;
        private static int pendingSince;

        /// <summary>Plugin.Update から毎フレーム（本編だけ）</summary>
        internal static void Update()
        {
            if (!pendingSet) return;
            // v0.9.1.0: Blank Stage ではエディタを使わない。CMD の設定のマップの編集も当てない
            if (MapTarget.OnBlankStage())
            {
                if (pendingData != null) Plugin.Logger.LogInfo("[SME-LOAD] Blank Stage なので、CMD の設定のマップの編集は当てない");
                pendingSet = false;
                return;
            }
            MapTarget m = EditState.CurrentMap();
            if (m == null)
            {
                if (Time.frameCount - pendingSince > 600)
                {
                    Plugin.Logger.LogWarning("[SME-LOAD] H シーンのマップが無い。CMD の設定のマップの編集は当てない");
                    pendingSet = false;
                }
                return;
            }

            MapEditMapInfo info = null;
            List<MapEditEntry> entries = null;
            List<MapEditClone> clones = new List<MapEditClone>();
            var errors = new List<string>();
            if (pendingData != null)
            {
                if (!MapEditFormat.FromData(pendingVersion, pendingData, out info, out entries, errors))
                {
                    foreach (string e in errors) Plugin.Logger.LogWarning($"[SME-LOAD] {e}。CMD の設定のマップの編集は読まない");
                    pendingSet = false;
                    return;
                }
                clones = MapEditFormat.ClonesFromData(pendingData, errors);
                if (clones.Count > 0 && !Unbatcher.IsSettledFor(m)) return;   // 元が静的バッチなら外してから複製する
            }
            pendingSet = false;
            foreach (string e in errors) Plugin.Logger.LogWarning($"[SME-LOAD] 壊れたエントリを飛ばした: {e}");

            EditState.DiscardMap(m);
            if (info == null)
            {
                Plugin.Logger.LogInfo("[SME-LOAD] CMD の設定にマップの編集なし。今のマップの編集をやめた");
                return;
            }
            if (!info.SameMap(m.info))
            {
                Plugin.Logger.LogWarning($"[SME-LOAD] マップが違う。保存時 {info}、今 {m.info}。CMD の設定のマップの編集は当てない");
                return;
            }

            m.info.noLightmap = info.noLightmap;   // Unbatcher.Update が実際に外す
            var warnings = new List<string>();
            int made = EditState.CreateSavedClones(m, clones, warnings);
            int applied = EditState.ApplyEntries(m, entries, warnings);
            foreach (string w in warnings.Take(20)) Plugin.Logger.LogWarning($"[SME-LOAD] {w}");
            if (warnings.Count > 20) Plugin.Logger.LogWarning($"[SME-LOAD] ほか {warnings.Count - 20} 件");
            Plugin.Logger.LogInfo($"[SME-LOAD] CMD の設定から マップ {m.info}: {applied}/{entries.Count} 件を適用" +
                                  (clones.Count > 0 ? $"、複製 {made}/{clones.Count} 個" : ""));
        }
    }
}
