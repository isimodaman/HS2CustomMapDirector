using BepInEx.Configuration;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using HS2MapEdit;
using static HS2MapEdit.UiText;   // v0.40.0.0: 画面の文字の訳

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.37.0.0: 明るさ補正の3行目「影」（2026-12-22 作者）。影を落とすライトの影の強さ（shadowStrength）に 0〜1 の倍率を掛ける。
    ///
    /// きっかけ: バニラのセルフシャドウ（画面効果のドロップシャドウ）をオンにすると、本編の影がスタジオより強すぎる。
    /// バニラはオン・オフしかない。影の出どころはマップ MOD に最初から入っている Directional light で、SME でも触れない
    /// （12-22 の学校屋上。DHH を切っても、DHH のスライダーを動かしても変わらなかった）。
    ///
    /// ・対象: H の中の、影ありのライトすべて。ただし DHH ライトと、
    ///   DHH がメインライトとして影の強さを毎フレーム書いているライト（名前に Key を含む H のキャラライト）は除く（DHH が持ち主）。
    /// ・初めて見たときの強さを元の値として控え、「元の値 × 倍率」を当てる。倍率 1 で元どおり。
    /// ・倍率は明るさ補正と同じく、CMD の設定ごとに保存・復元（shadowScale）。CMD補正 OFF と、「ADV中は補正オフ」の ADV の間は ×1。
    /// ・H を抜けたら、生きているライトを元の値に戻して控えを捨てる。事後 ADV に持ち越したライトも元の強さ（×1）になる
    ///   （「ADV中は補正オフ」の既定と同じ。ADV ではバニラの ADV のライトまで巻き込まないよう、H の外では当てない）。
    /// </summary>
    public partial class HS2_ImporterCore
    {
        private static ConfigEntry<float> ShadowScale;
        private static readonly Dictionary<Light, float> shadowBase = new Dictionary<Light, float>();
        private static float shadowScanAt = -99f;
        private static Light[] shadowScanCache = new Light[0];
        private static FieldInfo dhhMainLightField;
        private static bool dhhLightFieldsTried;

        /// <summary>DHH_Main の MainLight（private）を一度だけ引く。DHHLight は DhhLightPin.cs が引く</summary>
        private static void EnsureDhhLightFields()
        {
            if (dhhLightFieldsTried) return;
            dhhLightFieldsTried = true;
            ResolveDHH();
            if (dhhMainType == null) return;
            dhhMainLightField = dhhMainType.GetField("MainLight", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static string LightPath(Component c)
        {
            if (c == null) return "(なし)";
            Transform t = c.transform;
            string path = t.name;
            while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }
            return path;
        }

        private void BindShadowScaleConfig()
        {
            ShadowScale = Config.Bind("Scene", "影の強さの倍率", 1.0f,
                new ConfigDescription("CMD のパネルの明るさ補正（影）で動かす（ここには出さない）。"
                    + "影を落とすライト（DHH ライトと DHH のメインライトを除く）の影の強さに掛ける倍率。"
                    + "CMD の設定ごとに保存され、読み込むとその値になる",
                    new AcceptableValueRange<float>(0f, 1f), new ConfigurationManagerAttributes { Browsable = false }));
        }

        private static float EffectiveShadowScale()
        {
            return (CorrectionActive() && ShadowScale != null) ? ShadowScale.Value : 1f;
        }

        /// <summary>DHH ライトと、DHH がメインライトとして拾っているライト（どちらも DHH が影の強さを毎フレーム書く）</summary>
        private static void GetDhhOwnedLights(out Light dhhLight, out Light dhhMain)
        {
            dhhLight = null; dhhMain = null;
            try
            {
                EnsureDhhLightFields();
                if (dhhMainType == null) return;
                UnityEngine.Object inst = UnityEngine.Object.FindObjectOfType(dhhMainType);
                if (inst == null) return;
                if (dhhLightField != null) dhhLight = dhhLightField.GetValue(inst) as Light;
                if (dhhMainLightField != null) dhhMain = dhhMainLightField.GetValue(inst) as Light;
            }
            catch { }
        }

        /// <summary>Update から。H の中だけ。0.25 秒ごとに当て直す（ライトの探し直しは 1 秒ごと）</summary>
        private void UpdateShadowStrength()
        {
            if (!isInHScene)
            {
                if (shadowBase.Count > 0) RestoreShadowStrength("H を抜けた");
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (now - shadowScanAt < 0.25f) return;
            bool rescan = now - shadowScanAt >= 1f || shadowScanCache.Length == 0;
            shadowScanAt = now;
            try
            {
                if (rescan)
                {
                    shadowScanCache = UnityEngine.Object.FindObjectsOfType<Light>();
                    // 消えたライト（配置の初期化など）の控えを捨てる
                    var dead = new List<Light>();
                    foreach (Light key in shadowBase.Keys) if (key == null) dead.Add(key);
                    foreach (Light key in dead) shadowBase.Remove(key);
                }
                ApplyShadowStrength(shadowScanCache);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[SHADOW] 影の強さの適用に失敗: {ex.GetType().Name}: {ex.Message}");
                shadowScanAt = now + 30f;
            }
        }

        private static void ApplyShadowStrength(Light[] lights)
        {
            float k = EffectiveShadowScale();
            Light dhhLight, dhhMain;
            GetDhhOwnedLights(out dhhLight, out dhhMain);

            foreach (Light l in lights)
            {
                if (l == null || l.shadows == LightShadows.None) continue;
                if (l == dhhLight || l == dhhMain) continue;
                float b;
                if (!shadowBase.TryGetValue(l, out b))
                {
                    b = l.shadowStrength;
                    shadowBase[l] = b;
                    Logger.LogInfo($"[SHADOW] 影の強さを預かる: '{LightPath(l)}' 元={b:F2}（倍率 ×{k:F2}）");
                }
                float v = Mathf.Clamp01(b * k);
                if (Mathf.Abs(l.shadowStrength - v) > 0.0001f) l.shadowStrength = v;
            }
        }

        /// <summary>預かったライトを元の強さに戻して、控えを捨てる（破棄済みのライトは飛ばす）</summary>
        private static void RestoreShadowStrength(string reason)
        {
            int n = 0;
            foreach (var kv in shadowBase)
            {
                if (kv.Key == null) continue;
                kv.Key.shadowStrength = kv.Value;
                n++;
            }
            shadowBase.Clear();
            shadowScanCache = new Light[0];
            if (n > 0) Logger.LogInfo($"[SHADOW] 影の強さを元に戻した（{reason}）: {n} 個");
        }

        /// <summary>スライダー・CMD補正の切り替えのあと、次のフレームを待たずに当てる</summary>
        private void ApplyShadowStrengthNow()
        {
            if (!isInHScene) return;
            shadowScanAt = -99f;
            UpdateShadowStrength();
        }

        /// <summary>明るさ補正の3行目。0〜1。def で 1（元どおり）</summary>
        private void DrawShadowRow()
        {
            if (ShadowScale == null) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label(L("影"), GUILayout.Width(60));
            float cur = ShadowScale.Value;
            float slid = GUILayout.HorizontalSlider(cur, 0f, 1f, GUILayout.Width(300));
            GUILayout.Label($"×{slid:F2}", GUILayout.Width(56));
            if (GUILayout.Button("def", GUILayout.Width(44), GUILayout.Height(20))) slid = 1f;
            if (Math.Abs(slid - cur) > 0.001f)
            {
                ShadowScale.Value = slid;
                ApplyShadowStrengthNow();
            }
            GUILayout.EndHorizontal();
        }
    }
}
