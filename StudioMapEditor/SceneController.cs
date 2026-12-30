using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ExtensibleSaveFormat;
using HS2MapEdit;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// シーンへの保存と読込。HS2API（KKAPI）が ESF の読み書きと、取り込み（Import）時の
    /// キーの振り直しを面倒見てくれる。loadedItems のキーは**保存時のキー**で、取り込みでも変わらない。
    ///
    /// マップの編集は**保留してから当てる。** スタジオのマップは Manager.Scene.LoadBaseScene で別のシーンとして
    /// 読み込まれ、シーン本体の読込より遅れて終わることがある（Studio.Map.isLoading）。
    /// </summary>
    internal class SceneController : SceneCustomFunctionController
    {
        private static List<MapEditEntry> pendingMap;
        private static List<MapEditClone> pendingClones;
        private static MapEditMapInfo pendingMapInfo;
        private static int pendingSince;

        protected override void OnSceneSave()
        {
            var warnings = new List<string>();
            List<MapEditEntry> entries = EditState.BuildEntries(warnings);
            foreach (string w in warnings) Plugin.Logger.LogWarning($"[SME-SAVE] {w}");

            MapTarget map = EditState.CurrentMap();
            var cloneWarnings = new List<string>();
            List<MapEditClone> clones = EditState.BuildClones(map, cloneWarnings);
            foreach (string w in cloneWarnings) Plugin.Logger.LogWarning($"[SME-SAVE] {w}");
            bool noLightmap = map != null && map.info.noLightmap;
            Dictionary<int, string> names = StudioOrganize.BuildItemNames();
            int[] folderKeys;
            float[] folderScales;
            StudioGroup.Build(out folderKeys, out folderScales);
            var layout = new Dictionary<string, object>();   // v0.14.0.0: マップの物の仮のフォルダ
            bool hasLayout = MapLayout.Build(map, layout);
            if (entries.Count == 0 && clones.Count == 0 && !noLightmap && names.Count == 0 && folderKeys.Length == 0 && !hasLayout)
            {
                SetExtendedData(null);   // 編集も設定も無ければキーごと書かない
                Plugin.Logger.LogInfo("[SME-SAVE] 編集なし");
                return;
            }

            var data = new PluginData { version = MapEditFormat.Version };
            foreach (KeyValuePair<string, object> kv in MapEditFormat.ToData(map != null ? map.info : new MapEditMapInfo(), entries, clones))
                data.data[kv.Key] = kv.Value;
            // v0.11.0.0: アイテムの名前（バニラは保存しない。v0.17.0.0 からキャラも）。キーと名前を別の配列で持つ（ESF の辞書はキーの型が崩れるため）
            if (names.Count > 0)
            {
                data.data[ItemNameKeys] = names.Keys.ToArray();
                data.data[ItemNameValues] = names.Values.ToArray();
            }
            // v0.13.0.0: フォルダの拡縮の値（バニラのフォルダは拡縮を持たない。中身の値はバニラのシーンに入っている）
            if (folderKeys.Length > 0)
            {
                data.data[StudioGroup.SaveKeys] = folderKeys;
                data.data[StudioGroup.SaveValues] = folderScales;
            }
            foreach (KeyValuePair<string, object> kv in layout) data.data[kv.Key] = kv.Value;
            SetExtendedData(data);

            int mapCount = entries.Count(e => e.itemKey < 0);
            int itemCount = entries.Where(e => e.itemKey >= 0).Select(e => e.itemKey).Distinct().Count();
            Plugin.Logger.LogInfo($"[SME-SAVE] {entries.Count} 件を保存（マップ {mapCount} 件 {(map != null ? map.info.ToString() : "")}、" +
                                  $"アイテム {itemCount} 個に {entries.Count - mapCount} 件）" + (clones.Count > 0 ? $"。複製 {clones.Count} 個" : "")
                                  + (noLightmap ? "。焼き込み照明を外す" : "")
                                  + (names.Count > 0 ? $"。アイテム・キャラの名前 {names.Count} 個" : "")
                                  + (folderKeys.Length > 0 ? $"。フォルダの拡縮 {folderKeys.Length} 個" : "")
                                  + (hasLayout ? $"。studioフォルダ {MapLayout.FolderCount} 個（物 {MapLayout.MemberCount} 個）" : ""));
        }

        private const string ItemNameKeys = "itemNameKeys";
        private const string ItemNameValues = "itemNames";

        private static Dictionary<int, string> ReadItemNames(IDictionary data)
        {
            var result = new Dictionary<int, string>();
            IList keys = data.Contains(ItemNameKeys) ? data[ItemNameKeys] as IList : null;
            IList values = data.Contains(ItemNameValues) ? data[ItemNameValues] as IList : null;
            if (keys == null || values == null || keys.Count != values.Count) return result;
            for (int i = 0; i < keys.Count; i++)
            {
                try { result[Convert.ToInt32(keys[i])] = values[i] as string ?? ""; }
                catch (Exception) { }
            }
            return result;
        }

        protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            // 読み直し・初期化では前の編集を捨てる（オブジェクトは作り直されている）。取り込みでは足す
            if (operation != SceneOperationKind.Import)
            {
                EditState.Clear();
                StudioOrganize.Clear();
                StudioGroup.Clear();
                MapLayout.Clear();
                pendingMap = null;
            }
            if (operation == SceneOperationKind.Clear) return;

            PluginData data = GetExtendedData();
            if (data == null) return;

            // v0.11.0.0: アイテムの名前。マップの編集の形式より先に（形式が読めなくても名前は当てる）
            int named = StudioOrganize.ApplyItemNames(ReadItemNames(data.data), loadedItems);
            if (named > 0) Plugin.Logger.LogInfo($"[SME-LOAD] {operation}: アイテム・キャラの名前 {named} 個を当てた");
            int scaled = StudioGroup.Apply(data.data, loadedItems);
            if (scaled > 0) Plugin.Logger.LogInfo($"[SME-LOAD] {operation}: フォルダの拡縮 {scaled} 個を当てた");
            // v0.14.0.0: 仮のフォルダ。取り込みではマップは替わらないので読まない（今の整理を残す）
            if (operation != SceneOperationKind.Import)
            {
                int vf = MapLayout.Apply(data.data);
                if (vf > 0) Plugin.Logger.LogInfo($"[SME-LOAD] {operation}: studioフォルダ {vf} 個（物 {MapLayout.MemberCount} 個）");
            }

            var errors = new List<string>();
            MapEditMapInfo mapInfo;
            List<MapEditEntry> entries;
            if (!MapEditFormat.FromData(data.version, data.data, out mapInfo, out entries, errors))
            {
                foreach (string e in errors) Plugin.Logger.LogWarning($"[SME-LOAD] {e}。このシーンの編集は読まない");
                return;
            }
            errors.Clear();
            List<MapEditClone> clones = MapEditFormat.ClonesFromData(data.data, errors);
            foreach (string e in errors) Plugin.Logger.LogWarning($"[SME-LOAD] 壊れたエントリを飛ばした: {e}");

            // アイテム：保存時のキーで引く
            var warnings = new List<string>();
            int applied = 0, itemEntries = 0;
            foreach (IGrouping<int, MapEditEntry> g in entries.Where(e => e.itemKey >= 0).GroupBy(e => e.itemKey))
            {
                itemEntries += g.Count();
                ObjectCtrlInfo oci;
                OCIItem item = loadedItems != null && loadedItems.TryGetValue(g.Key, out oci) ? oci as OCIItem : null;
                if (item == null) { warnings.Add($"キー {g.Key} のアイテムが無い（{g.Count()} 件）"); continue; }
                applied += EditState.ApplyEntries(EditState.TargetOf(item), g, warnings);
            }
            Log(warnings);
            if (itemEntries > 0) Plugin.Logger.LogInfo($"[SME-LOAD] {operation}: アイテム {applied}/{itemEntries} 件を適用");

            // マップ：ロードが終わるまで保留する
            List<MapEditEntry> mapEntries = entries.Where(e => e.itemKey < 0).ToList();
            if (mapEntries.Count > 0 || clones.Count > 0 || mapInfo.noLightmap)   // 焼き込み照明の設定だけでもマップを待つ
            {
                pendingMap = mapEntries;
                pendingClones = clones;
                pendingMapInfo = mapInfo;
                pendingSince = Time.frameCount;
                Plugin.Logger.LogInfo($"[SME-LOAD] {operation}: マップ {mapEntries.Count} 件" + (clones.Count > 0 ? $"・複製 {clones.Count} 個" : "")
                                      + $"はマップのロードを待って当てる（{mapInfo}）");
            }
        }

        /// <summary>保留中のマップの編集を、マップのロードが終わっていれば当てる。Plugin.Update から毎フレーム呼ぶ</summary>
        public static void ProcessPending()
        {
            if (pendingMap == null) return;
            Studio.Map map = Singleton<Studio.Map>.Instance;
            if (map == null || map.isLoading) return;

            // ロードが終わってもマップが無い（マップ無しのシーン）。数フレーム待ってから諦める
            if (map.MapRoot == null)
            {
                if (Time.frameCount - pendingSince < 30) return;
                Plugin.Logger.LogWarning($"[SME-LOAD] マップが読み込まれていない。マップの編集 {pendingMap.Count} 件は当てない");
                pendingMap = null;
                return;
            }

            MapTarget target = EditState.CurrentMap();
            if (target == null) return;
            if (!pendingMapInfo.SameMap(target.info))
            {
                // 読込完了の通知が、マップのロードが始まる前に来ることがある（前のマップがまだ残っている）。
                // しばらく待ってから諦める
                if (Time.frameCount - pendingSince < 300) return;
                Plugin.Logger.LogWarning($"[SME-LOAD] マップが違う。保存時 {pendingMapInfo}、今 {target.info}。" +
                                         $"マップの編集 {pendingMap.Count} 件は当てない");
                pendingMap = null;
                return;
            }

            // v0.7.0.0: 複製は静的バッチの元を外してから作るので、静的バッチの準備が決着するまで待つ（初回はキャッシュ作りで長い）
            if (pendingClones.Count > 0 && !Unbatcher.IsSettledFor(target)) return;

            List<MapEditEntry> entries = pendingMap;
            List<MapEditClone> clones = pendingClones;
            pendingMap = null;
            pendingClones = null;
            target.info.noLightmap = pendingMapInfo.noLightmap;   // Unbatcher.Update が実際に外す

            // 複製を先に作る（編集には複製の中のノードへのものもある）。元の物が未編集のうちに写す
            var warnings = new List<string>();
            int made = EditState.CreateSavedClones(target, clones, warnings);
            int applied = EditState.ApplyEntries(target, entries, warnings);
            Log(warnings);
            Plugin.Logger.LogInfo($"[SME-LOAD] マップ {target.info}: {applied}/{entries.Count} 件を適用" + (clones.Count > 0 ? $"、複製 {made}/{clones.Count} 個" : ""));
        }

        /// <summary>
        /// コピーされたアイテムは新しいプレハブの実体なので、編集が付いていない。元のアイテムの編集を同じパスで写す
        /// </summary>
        protected override void OnObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> copiedItems)
        {
            if (copiedItems == null) return;
            var warnings = new List<string>();
            List<MapEditEntry> all = EditState.BuildEntries(warnings);
            int copied = 0;
            foreach (KeyValuePair<int, ObjectCtrlInfo> kv in copiedItems)
            {
                StudioGroup.Copy(kv.Key, kv.Value as OCIFolder);
                StudioOrganize.CopyName(kv.Key, kv.Value);   // v0.17.0.0: キャラの名前も
                OCIItem dst = kv.Value as OCIItem;
                if (dst == null) continue;
                List<MapEditEntry> src = all.Where(e => e.itemKey == kv.Key).ToList();
                if (src.Count > 0) copied += EditState.ApplyEntries(EditState.TargetOf(dst), src, warnings);
            }
            if (copied > 0) Plugin.Logger.LogInfo($"[SME] コピーに編集を写した: {copied} 件");
            Log(warnings);
        }

        protected override void OnObjectDeleted(ObjectCtrlInfo objectCtrlInfo)
        {
            EditState.Forget(objectCtrlInfo as OCIItem);
            StudioOrganize.Forget(objectCtrlInfo);
            StudioGroup.Forget(objectCtrlInfo);
        }

        private static void Log(List<string> warnings)
        {
            foreach (string w in warnings.Take(20)) Plugin.Logger.LogWarning($"[SME-LOAD] {w}");
            if (warnings.Count > 20) Plugin.Logger.LogWarning($"[SME-LOAD] ほか {warnings.Count - 20} 件");
        }
    }
}
