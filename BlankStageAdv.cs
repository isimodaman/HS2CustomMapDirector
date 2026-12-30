using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.32.0.0: フリーH（ロビー）で Blank Stage を選んだとき、冒頭の ADV を飛ばして直接 H へ入る（2026-12-20 作者）。
    /// 冒頭の時点では CMD の配置がまだ無く、空っぽの舞台で ADV が流れてしまうため。
    ///
    /// 仕組み（逆コンパイルで確認）:
    ///   ロビーのマップ決定（HS2.LobbyMapSelectUI の開始ボタン）は、女の子に予定のイベントが無ければ
    ///   `GlobalHS2Calc.GetGeneralEventNo(状態, マップ番号)` で eventNo を決め、**-1 なら ADV を通らず HScene を直接読む**
    ///   （バニラにもある道。覗きの続きなどで使われている）。
    ///   GetGeneralEventNo が -1 以外を返すのは、壊れた・依存の初回（22・23）、isADV のマップへの初回（25）、
    ///   状態ごとの初回の汎用ボイス（26）のとき。
    ///   この関数を呼んでいるのはロビーのこの1か所だけ（Assembly-CSharp 全体を検索）。
    ///
    /// ここで Blank Stage のときだけ -1 に差し替える。
    ///   ・H の終わり方は変わらない。HScene.EndProcADV は eventNo -1 を 0/1/21〜26 と同じ「普通の H」に数え、
    ///     パラメータの計算も事後の ADV（イベント 27）の準備も同じ道を通る
    ///   ・H の開始時のボイスは、ADV を通らないときの決まりどおり H 側が鳴らす（HScene.SetStartVoice）
    ///   ・飛ばした初回イベント（22・23・26）は消化されないので、別のマップを選んだときに流れる
    ///   ・【訂正 2026-12-21】「予定のイベントがある女の子は Blank Stage が一覧に出ない」は誤り。その子と初めての H（イベント 24）は選べて、冒頭の ADV が流れた
    ///
    /// v0.33.1.0: 初めての H（イベント 24）も飛ばす。H の後は初対面の別れ際を残す（2026-12-21 作者「別れ際を残して飛ばす」）。
    ///   ・24 は `GlobalHS2Calc.GetEventNo` が hCount 0（その子と初めての H）かチュートリアル中に付け、ロビーに入ったときに
    ///     `LobbySceneManager.eventNos` に入る。ロビーの開始は eventNos が -1 のときだけ GetGeneralEventNo を呼ぶので、上の Postfix を通らない
    ///   ・開始の確認で「はい」を押したときの処理（LobbyMapSelectUI の中のラムダ。中身に GetGeneralEventNo の呼び出しがあるもので探す）の前に、
    ///     24 を -1 にして GetGeneralEventNo を呼ばせ、そこでマップを見る。Blank Stage なら -1（ADV を通らず直接 H）、ほかのマップなら 24 を返す（バニラと同じ）
    ///   ・H の間は -1 のまま（開始ボイスは -1 のときだけ鳴る。服の扱いも 22・26 を飛ばしたときと同じ。ADV 側の 24 の処理は着替えと BGM だけで 22〜26 と同じ）
    ///   ・HScene.EndProcADV の前に 24 に戻す。EndProcADV は 24 でも状態の変化の計算は普通の H と同じで、事後の ADV が `Set("2", 性格, 24)`（初対面の別れ際）になる
    ///   ・チュートリアル中の 24 は触らない
    /// </summary>
    public partial class HS2_ImporterCore
    {
        private static ConfigEntry<bool> SkipBlankStageAdv;

        private void BindBlankStageAdvConfig()
        {
            SkipBlankStageAdv = Config.Bind("Scene", "Blank Stage では冒頭の ADV を飛ばす", true,
                HS2MapEdit.UiText.Describe("Blank Stage では冒頭の ADV を飛ばす",   // v0.40.0.0: 画面の名前と説明を訳す
                "フリーH（ロビー）で Blank Stage を選んだとき、冒頭の ADV を流さずに直接 H へ入る。"
                + "冒頭の時点ではまだ配置が無く、空の舞台で ADV が流れるため。H の終わりの流れは変わらない"));
        }

        /// <summary>マップ番号が Blank Stage か。MapKey（MapInfo の表示名）で見る。番号は Sideloader が振り直しうるので使わない</summary>
        private static bool IsBlankStageMap(int mapID)
        {
            try
            {
                var table = global::Manager.BaseMap.infoTable;
                MapInfo.Param param;
                return table != null && table.TryGetValue(mapID, out param) && param != null && param.MapNames != null
                       && param.MapNames.FirstOrDefault() == AutoOpenMapKey;
            }
            catch { return false; }
        }

        [HarmonyPatch(typeof(global::HS2.GlobalHS2Calc), "GetGeneralEventNo")]
        [HarmonyPostfix]
        private static void Postfix_GetGeneralEventNo(int _mapID, ref int __result)
        {
            bool pending24 = _event24Pending;   // v0.33.1.0: ロビーの開始で 24 を -1 にして、ここへ来させた
            _event24Pending = false;
            try
            {
                if (pending24)
                {
                    if (EnablePlugin != null && EnablePlugin.Value && SkipBlankStageAdv != null && SkipBlankStageAdv.Value && IsBlankStageMap(_mapID))
                    {
                        Logger.LogInfo("[ADV] Blank Stage なので、初めての H（イベント 24）の冒頭の ADV を飛ばして直接 H へ入る。H の後は初対面の別れ際を流す");
                        __result = -1;
                        _restoreEvent24File = _event24File ?? "";
                    }
                    else __result = 24;   // Blank Stage 以外はバニラと同じ 24
                    return;
                }
                if (__result == -1) return;
                if (EnablePlugin == null || !EnablePlugin.Value || SkipBlankStageAdv == null || !SkipBlankStageAdv.Value) return;
                if (!IsBlankStageMap(_mapID)) return;
                Logger.LogInfo($"[ADV] Blank Stage なので冒頭の ADV（イベント {__result}）を飛ばして直接 H へ入る");
                __result = -1;
            }
            catch (Exception ex)
            {
                if (pending24) __result = 24;
                Logger.LogWarning($"[ADV] 冒頭の ADV の判定に失敗（バニラのまま）: {ex.Message}");
            }
        }

        // ==================== v0.33.1.0: 初めての H（イベント 24） ====================

        private static bool _event24Pending;          // ロビーの開始で 24 を -1 にした。次の GetGeneralEventNo で決める
        private static int _event24Idx = -1;          // -1 にした LobbySceneManager.eventNos の位置（開始の処理の後で 24 に戻す）
        private static string _event24File;           // その子のカードのファイル名
        private static string _restoreEvent24File;    // H の終わりで 24 に戻す子（null なら戻さない）

        /// <summary>ロビーの開始の確認で「はい」を押したときの処理に Prefix/Postfix を付ける。見つからなければ v0.32.0.0 のまま（24 は飛ばさない）</summary>
        private void PatchLobbyStartForEvent24(Harmony harmony)
        {
            try
            {
                MethodInfo target = FindLobbyStartLambda();
                if (target == null)
                {
                    Logger.LogWarning("[ADV] ロビーの開始の処理が見つからない。初めての H（イベント 24）の冒頭の ADV は飛ばさない");
                    return;
                }
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(HS2_ImporterCore).GetMethod(nameof(Prefix_LobbyStart), BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(HS2_ImporterCore).GetMethod(nameof(Postfix_LobbyStart), BindingFlags.Static | BindingFlags.NonPublic)));
                Logger.LogInfo($"[ADV] ロビーの開始の処理にパッチ: {target.DeclaringType?.Name}.{target.Name}");
            }
            catch (Exception ex) { Logger.LogWarning($"[ADV] ロビーの開始の処理へのパッチに失敗（24 は飛ばさない）: {ex.Message}"); }
        }

        /// <summary>LobbyMapSelectUI とその入れ子の型のうち、GetGeneralEventNo を呼んでいるメソッド。ラムダの名前はコンパイラが付けるので中身で探す。ちょうど 1 つのときだけ返す</summary>
        private static MethodInfo FindLobbyStartLambda()
        {
            Type ui = typeof(global::HS2.LobbyMapSelectUI);
            var types = new List<Type> { ui };
            types.AddRange(ui.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            var found = new List<MethodInfo>();
            foreach (Type t in types)
            {
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (m.IsAbstract || m.ContainsGenericParameters) continue;
                    try
                    {
                        if (PatchProcessor.GetOriginalInstructions(m).Any(ci => ci.operand is MethodInfo mi
                                && mi.Name == "GetGeneralEventNo" && mi.DeclaringType == typeof(global::HS2.GlobalHS2Calc)))
                            found.Add(m);
                    }
                    catch { }
                }
            }
            if (found.Count != 1) Logger.LogWarning($"[ADV] GetGeneralEventNo を呼ぶロビーの処理が {found.Count} 個（1 個のはず）");
            return found.Count == 1 ? found[0] : null;
        }

        private static void Prefix_LobbyStart()
        {
            _event24Pending = false;
            _event24Idx = -1;
            _event24File = null;
            _restoreEvent24File = null;
            try
            {
                if (EnablePlugin == null || !EnablePlugin.Value || SkipBlankStageAdv == null || !SkipBlankStageAdv.Value) return;
                var game = Singleton<global::Manager.Game>.Instance;
                if (game == null || game.saveData == null || game.saveData.TutorialNo != -1) return;   // チュートリアルの 24 は触らない
                var lm = Singleton<global::Manager.LobbySceneManager>.Instance;
                if (lm == null || lm.eventNos == null || lm.heroineRommListIdx == null) return;
                int idx = lm.heroineRommListIdx[0];
                if (idx < 0 || idx >= lm.eventNos.Length || lm.eventNos[idx] != 24) return;
                // 24 のままだとゲームは GetGeneralEventNo を呼ばない。-1 にして呼ばせ、Postfix_GetGeneralEventNo でマップを見て決める
                lm.eventNos[idx] = -1;
                _event24Idx = idx;
                _event24Pending = true;
                var heroine = lm.heroines != null && lm.heroines.Length > 0 ? lm.heroines[0] : null;
                _event24File = heroine?.chaFile?.charaFileName;
            }
            catch (Exception ex) { Logger.LogWarning($"[ADV] 初めての H の判定に失敗（バニラのまま）: {ex.Message}"); }
        }

        private static void Postfix_LobbyStart()
        {
            try
            {
                var lm = Singleton<global::Manager.LobbySceneManager>.Instance;
                if (_event24Idx >= 0 && lm != null && lm.eventNos != null && _event24Idx < lm.eventNos.Length && lm.eventNos[_event24Idx] == -1)
                    lm.eventNos[_event24Idx] = 24;   // ロビーの表は元に戻す（ゲームの eventNo はもう決まっている）
            }
            catch { }
            _event24Pending = false;
            _event24Idx = -1;
        }

        /// <summary>H の終わりの処理の前に、飛ばした初めての H を 24 に戻す。事後の ADV が初対面の別れ際になる</summary>
        [HarmonyPatch(typeof(global::HScene), "EndProcADV")]
        [HarmonyPrefix]
        private static void Prefix_EndProcADV_Event24()
        {
            string file = _restoreEvent24File;
            _restoreEvent24File = null;
            if (file == null) return;
            try
            {
                var game = Singleton<global::Manager.Game>.Instance;
                if (game == null || game.eventNo != -1) return;
                var hm = Singleton<global::Manager.HSceneManager>.Instance;
                var female = hm != null && hm.females != null && hm.females.Length > 0 ? hm.females[0] : null;
                string now = female?.chaFile?.charaFileName;
                if (file.Length > 0 && !string.IsNullOrEmpty(now)
                    && !string.Equals(Path.GetFileNameWithoutExtension(now), Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase))
                {
                    Logger.LogInfo("[ADV] H の相手が初めての H の子と違うので、事後はそのまま");
                    return;
                }
                game.eventNo = 24;
                Logger.LogInfo("[ADV] 初めての H を終えた。事後は初対面の別れ際（イベント 24）を流す");
            }
            catch (Exception ex) { Logger.LogWarning($"[ADV] 事後をイベント 24 に戻すのに失敗: {ex.Message}"); }
        }
    }
}
