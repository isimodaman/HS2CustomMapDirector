using BepInEx.Configuration;
using System;
using UnityEngine;
using HS2MapEdit;
using static HS2MapEdit.UiText;   // v0.40.0.0: 画面の文字の訳

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.36.0.0: 明るさ補正（パネルの「環境光」「ライト」の倍率）を止める2つのボタン（2026-12-22 作者）。
    /// 設定画面の明るさ補正の右に、「DHHライト軸線固定」と縦に並べる。
    ///
    /// ・「ADV中は補正オフ」（既定オン。cfg に残す、Configuration Manager には出さない）
    ///   H の前後の ADV で露光過多になる、という報告から。作者 の選択は「明るさ補正の倍率を ×1 に」
    ///   （DHH の .dhs の当て直しは止めない）。CMD の倍率が ADV で効くのは、Blank Stage の事後 ADV に配置を持ち越したとき
    ///   （AdvCarryOver.cs）だけなので、そこで倍率を外す。持ち越した環境光の色と、シーン内のライトの強さが対象。
    ///
    /// ・「CMD補正」（起動すると ON。一時的な切り替えなので cfg に残さない）
    ///   OFF の間は明るさ補正を ×1 として扱う（作者「単純に CMD の補正をオフに」「保存する設定には影響しない」）。
    ///   スライダーの値はそのまま残り、OFF のまま保存しても、設定にはスライダーの値と、その倍率を掛けた環境光の色を書く
    ///   （SaveConfig の EnvColorsForSave を参照）。
    ///
    /// 倍率を使う所は、すべて EffectiveAmbientScale / EffectiveLightScale を通す。
    /// ただし設定の環境光3色を元の色へ割り戻すとき（RebaseSceneAmbientFromConfig）は、保存した倍率そのもので割る。
    /// </summary>
    public partial class HS2_ImporterCore
    {
        private static ConfigEntry<bool> AdvCorrectionOff;
        private static bool cmdCorrectionOn = true;

        private void BindCorrectionToggleConfig()
        {
            AdvCorrectionOff = Config.Bind("Scene", "ADV 中は明るさ補正を外す", true,
                new ConfigDescription("CMD のパネルの設定画面で切り替える（ここには出さない）。"
                    + "H の前後の ADV の間、明るさ補正（環境光・ライトの倍率）を ×1 として扱う。"
                    + "効くのは Blank Stage の事後 ADV に配置を持ち越したときだけ",
                    null, new ConfigurationManagerAttributes { Browsable = false }));
        }

        private static bool InAdvScene()
        {
            try { return global::Manager.Scene.NowSceneNames.Contains("ADV"); }
            catch { return false; }
        }

        /// <summary>明るさ補正を今効かせるか。CMD補正が OFF、または ADV 中で「ADV中は補正オフ」が ON なら効かせない</summary>
        private static bool CorrectionActive()
        {
            if (!cmdCorrectionOn) return false;
            if (AdvCorrectionOff != null && AdvCorrectionOff.Value && InAdvScene()) return false;
            return true;
        }

        private static float EffectiveAmbientScale()
        {
            return (CorrectionActive() && AmbientScale != null) ? AmbientScale.Value : 1f;
        }

        private static float EffectiveLightScale()
        {
            return (CorrectionActive() && LightScale != null) ? LightScale.Value : 1f;
        }

        /// <summary>
        /// 環境光に CMD の倍率が掛かっているか。シーンの環境光を当てる設定がオンで、元の色を持っているときだけ。
        /// 掛かっていないなら、色を倍率で割ったり掛けたりしない
        /// </summary>
        private bool AmbientScaledByCmd()
        {
            return ApplySceneAmbientLight != null && ApplySceneAmbientLight.Value && lastSceneAmbientValid;
        }

        /// <summary>
        /// 保存する環境光3色。今の色は「元の色 × 今効いている倍率」なので、CMD補正が OFF の間に保存しても、
        /// スライダーの倍率を掛けた色に直して書く（設定の値が CMD補正の ON/OFF で変わらないように）
        /// </summary>
        private void EnvColorsForSave(ScreenEffectData d)
        {
            if (d == null || !AmbientScaledByCmd() || AmbientScale == null) return;
            float eff = EffectiveAmbientScale();
            if (eff < 0.01f || Mathf.Abs(eff - AmbientScale.Value) < 0.0001f) return;
            float ratio = AmbientScale.Value / eff;
            d.envSky = ScaleColor(d.envSky, ratio);
            d.envEquator = ScaleColor(d.envEquator, ratio);
            d.envGround = ScaleColor(d.envGround, ratio);
            Logger.LogInfo($"[CONFIG] CMD補正 OFF の間の保存: 環境光の色はスライダーの倍率（×{AmbientScale.Value:F2}）を掛けた色で書く");
        }

        /// <summary>CMD補正・ADV の切り替えで、今の倍率を当て直す。H の中だけ（ほかの場面では元の色が古いことがある）</summary>
        private void ReapplyCorrectionNow(string reason)
        {
            if (!isInHScene) return;
            ApplyBrightnessScale();
            ApplyShadowStrengthNow();   // v0.37.0.0
            Logger.LogInfo($"[LIGHT] 明るさ補正を当て直した（{reason}）: 環境光×{EffectiveAmbientScale():F2}・ライト×{EffectiveLightScale():F2}・影×{EffectiveShadowScale():F2}");
        }

        /// <summary>設定画面の右側のボタン。上から「DHHライト軸線固定」「ADV中は補正オフ」「CMD補正」</summary>
        private void DrawLightingToggleButtons()
        {
            const float W = 200f, H = 26f;

            DrawDhhLightPinButton(W, H);

            if (AdvCorrectionOff != null)
            {
                bool cur = AdvCorrectionOff.Value;
                bool next = GUILayout.Toggle(cur, F("ADV中は補正オフ: {0}", cur ? "ON" : "OFF"), GUI.skin.button,
                    GUILayout.Width(W), GUILayout.Height(H));
                if (next != cur)
                {
                    AdvCorrectionOff.Value = next;
                    Logger.LogInfo($"[LIGHT] ADV中は補正オフ: {(next ? "ON" : "OFF")}（パネルから）");
                }
            }

            {
                bool cur = cmdCorrectionOn;
                bool next = GUILayout.Toggle(cur, F("CMD補正: {0}", cur ? "ON" : "OFF"), GUI.skin.button,
                    GUILayout.Width(W), GUILayout.Height(H));
                if (next != cur)
                {
                    cmdCorrectionOn = next;
                    Logger.LogInfo($"[LIGHT] CMD補正: {(next ? "ON" : "OFF")}（パネルから。保存する値は変わらない）");
                    ReapplyCorrectionNow(next ? "CMD補正 ON" : "CMD補正 OFF");
                }
            }
        }
    }
}
