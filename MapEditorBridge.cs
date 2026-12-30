using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HS2MapEdit;
using UnityEngine;

namespace HS2_ImporterCore
{
    /// <summary>
    /// 本編のエディタ（HS2 Studio Map Editor）との受け渡し（v0.28.0.0）。
    /// エディタは型名 HS2StudioMapEditor.GameBridge を実行時に探して呼ぶ（アセンブリ参照も BepInDependency も無い。
    /// CD が CMD を探すのと同じやり方）。受け渡す値はエディタの保存形式（MapEditFormat.ToData の辞書）。
    ///
    /// 対象は H シーンの元のマップだけ（2026-10-27 作者 の方針）。CMD が出したもの（名前が HS2Importer_ で始まる）は
    /// エディタも数えないので、ここで当てるときも同じ規則で数える。
    /// エディタが入っていなければ、読み込んだ編集は CMD が自分で当てる（いじることはできない。静的バッチのものは動かない）
    /// </summary>
    internal static class MapEditorBridge
    {
        internal static ManualLogSource Log;

        private const string BridgeTypeName = "HS2StudioMapEditor.GameBridge";
        private const string CmdObjectPrefix = "HS2Importer_";

        private static bool resolved;
        private static MethodInfo countMethod, exportMethod, importMethod;

        private static bool Resolve()
        {
            if (resolved) return exportMethod != null;
            resolved = true;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t;
                try { t = a.GetType(BridgeTypeName, false); }
                catch { continue; }
                if (t == null) continue;
                countMethod = t.GetMethod("MapEditCount", BindingFlags.Public | BindingFlags.Static);
                exportMethod = t.GetMethod("ExportMapEdit", BindingFlags.Public | BindingFlags.Static);
                importMethod = t.GetMethod("ImportMapEdit", BindingFlags.Public | BindingFlags.Static);
                break;
            }
            if (countMethod == null || exportMethod == null || importMethod == null)
            {
                countMethod = exportMethod = importMethod = null;
                Log?.LogInfo("[MAPEDIT] 本編のエディタは無い。設定のマップの編集は CMD が当てる");
                return false;
            }
            Log?.LogInfo("[MAPEDIT] 本編のエディタとつないだ");
            return true;
        }

        /// <summary>エディタでいじった元のマップの編集の数。エディタが無ければ 0</summary>
        public static int Count()
        {
            if (!Resolve()) return 0;
            try { return (int)countMethod.Invoke(null, null); }
            catch (Exception ex) { Log?.LogWarning($"[MAPEDIT] エディタの編集の数を取れない: {ex.InnerException?.Message ?? ex.Message}"); return 0; }
        }

        /// <summary>保存する編集。無ければ null</summary>
        public static Dictionary<string, object> Export()
        {
            if (!Resolve()) return null;
            try { return exportMethod.Invoke(null, null) as Dictionary<string, object>; }
            catch (Exception ex) { Log?.LogWarning($"[MAPEDIT] エディタの編集を取れない: {ex.InnerException?.Message ?? ex.Message}"); return null; }
        }

        /// <summary>設定を読み込んだ。data が null なら「編集なし」（エディタは今いじっている分をやめる）</summary>
        public static void Import(int version, Dictionary<string, object> data)
        {
            if (Resolve())
            {
                try { importMethod.Invoke(null, new object[] { version, data }); }
                catch (Exception ex) { Log?.LogWarning($"[MAPEDIT] エディタに編集を渡せない: {ex.InnerException?.Message ?? ex.Message}"); }
                return;
            }
            if (data != null) ApplyByCmd(version, data);
        }

        private static bool IsCmdObject(Transform t)
        {
            return t != null && t.name.StartsWith(CmdObjectPrefix, StringComparison.Ordinal);
        }

        /// <summary>エディタが無いとき。元のマップに編集を当てるだけ（元に戻すことはできない）</summary>
        private static void ApplyByCmd(int version, IDictionary data)
        {
            var errors = new List<string>();
            MapEditMapInfo saved;
            List<MapEditEntry> entries;
            if (!MapEditFormat.FromData(version, data, out saved, out entries, errors))
            {
                foreach (string e in errors) Log?.LogWarning($"[MAPEDIT] {e}。設定のマップの編集は読まない");
                return;
            }
            List<MapEditClone> clones = MapEditFormat.ClonesFromData(data, errors);
            foreach (string e in errors) Log?.LogWarning($"[MAPEDIT] 壊れたエントリを飛ばした: {e}");

            GameObject root = global::Manager.BaseMap.mapRoot;
            if (!global::Manager.HSceneManager.isHScene || root == null)
            {
                Log?.LogWarning("[MAPEDIT] H シーンのマップが無い。設定のマップの編集は当てない");
                return;
            }
            var here = new MapEditMapInfo { no = global::Manager.BaseMap.no };
            MapInfo.Param p = global::Manager.BaseMap.Info;
            if (p != null)
            {
                here.name = p.MapNames != null && p.MapNames.Count > 0 ? p.MapNames[0] ?? "" : "";
                here.bundle = p.AssetBundleName ?? "";
                here.asset = p.AssetName ?? "";
            }
            if (!saved.SameMap(here))
            {
                Log?.LogWarning($"[MAPEDIT] マップが違う。保存時 {saved}、今 {here}。設定のマップの編集は当てない");
                return;
            }

            List<Transform> roots = root.scene.GetRootGameObjects().Select(g => g.transform).Where(t => !IsCmdObject(t)).ToList();
            Func<Transform, bool> exclude = IsCmdObject;
            int made = 0, applied = 0, missed = 0;
            foreach (MapEditClone c in clones)
            {
                Transform src;
                string err;
                if (MapEditFormat.CreateClone(roots, c, exclude, null, out src, out err) != null) made++;
                else Log?.LogWarning($"[MAPEDIT] 複製 '{c.name}' を作れない: {err}");
            }
            foreach (MapEditEntry e in entries.Where(x => x.itemKey < 0))
            {
                int failedAt;
                Transform t = MapEditFormat.ResolveFromRoots(roots, e.names, e.dups, exclude, out failedAt);
                if (t == null)
                {
                    if (++missed <= 10) Log?.LogWarning($"[MAPEDIT] マップの中に見つからない: {e.PathText}（{failedAt + 1} 段目）");
                    continue;
                }
                MapEditFormat.Apply(t, e);
                // v0.39.0.0: SME のライトのオン・オフ（Light の部品だけ）
                if ((e.flags & EditFlags.Light) != 0) Log?.LogInfo($"[MAPEDIT] マップのライトを{(e.lightOn ? "点けた" : "消した")}: {e.PathText}");
                applied++;
            }
            if (saved.noLightmap)
            {
                HS2MapEdit.Unbatch.LightmapToggle.Forget();
                HS2MapEdit.Unbatch.LightmapToggle.Disable(roots);
            }
            Log?.LogInfo($"[MAPEDIT] 設定のマップの編集を CMD が当てた（エディタ無し） {here}: {applied}/{entries.Count} 件" +
                         (clones.Count > 0 ? $"、複製 {made}/{clones.Count} 個" : "") + (saved.noLightmap ? "、焼き込み照明を外した" : ""));
        }
    }
}
