using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Reflection;
using UnityEngine;
using HS2MapEdit;
using static HS2MapEdit.UiText;   // v0.40.0.0: 画面の文字の訳

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.34.0.0: DHH ライトをワールドに固定する（2026-12-21 作者「光源が視点と一緒に動くほうがおかしい。光源ベクトルは完全に固定で」
    /// 「普通に遊ぶだけでも DHH ライトがマウスに追従するのがだるい。スポットライトじゃないんだから」）。
    /// オン・オフは CMD のパネルの設定画面の「DHHライト軸線固定」ボタン（明るさ補正の右）。既定オフ。
    /// v0.34.0.0 では Configuration Manager の項目（既定オン）だったが、v0.34.1.0 でパネルへ移した
    /// （2026-12-22 作者「Config じゃなく UI パネルの設定画面上で扱うのが適切。規定はオフで」）。
    /// 値は cfg に残す（Configuration Manager には出さない）。全シーン共通で、CMD の設定ごとには保存しない。
    /// オフ、または「DHH 連携」がオフのときは、外したライトをカメラの子に戻す（DHH 本来の動き）。
    ///
    /// DHH の作り（逆コンパイルで確認。DHH_AI4.DHH_Main）:
    ///   ・ApplyGraphicSetting() の中で、DHH ライト（private の DHHLight）を **Camera.main の子**として作る
    ///   ・LateUpdate が毎フレーム ApplyGraphicSetting() を呼び、
    ///     `DHHLight.transform.localEulerAngles = (GraphicColor[2].x, GraphicColor[2].y, 0)` と書き直す
    ///   → 向きがカメラ基準なので、マウスでカメラを回すと光も一緒に回る
    ///
    /// やること: ApplyGraphicSetting() の Postfix で、ライトがカメラの子ならカメラから外す。
    ///   親が無くなると、DHH が毎フレーム書く localEulerAngles がそのままワールドの向きになる。
    ///   **DHH の光の向きのスライダー（x・y）は、そのまま「ワールド基準の向き」として効く。**
    ///   作った直後のフレームは DHH が向きを書かないので、こちらでも同じ値を書く。
    ///
    /// 外した瞬間の向きを x・y に換算することはしない。外し直すたびに（シーン移動・DHH の初期化など）
    /// その時のカメラ次第で x・y が書き換わり、.dhs に保存される値が定まらなくなるため。
    /// その代わり、カメラ基準のつもりで作った古い .dhs は、読むと光の向きが変わる（スライダーで合わせ直して保存し直す）。
    ///
    /// 外したライトは、カメラがいたシーンにそのまま残る（親を外しても所属シーンは変わらない）ので、寿命はカメラの子だったときと同じ。
    /// DHH がライトを消す（ライトのチェックを外す・設定の初期化）のも、外したままで効く。
    ///
    /// DHH は他人のプラグインなので、**型・フィールドが見つからなければ黙って何もしない**（ResolveDHH と同じ考え方）。
    /// DHH のアセンブリは CMD の Awake の時点ではまだ読まれていないことがあるので、パッチは最初の Update で当てる。
    /// </summary>
    public partial class HS2_ImporterCore
    {
        private static FieldInfo dhhLightField;        // DHH_Main.DHHLight (Light)
        private static FieldInfo dhhGraphicColorField; // DHH_Main.GraphicColor (Vector3[]、[2] が光の向き x・y)
        private static bool dhhLightPinTried;
        private static bool dhhLightPinOff;            // 例外が出たら以降は何もしない
        private static Light dhhLightPinnedLast;       // 最後に外したライト（ログを 1 回に絞る）
        private static ConfigEntry<bool> PinDhhLight;

        private void BindDhhLightPinConfig()
        {
            PinDhhLight = Config.Bind("Link", "DHH ライト軸線固定", false,
                new ConfigDescription("CMD のパネルの設定画面で切り替える（ここには出さない）。"
                    + "DHH ライトの向きをワールドに固定し、カメラを回しても光が一緒に回らないようにする。"
                    + "DHH の光の向きのスライダー (x・y) はワールド基準の向きになる。オフで DHH 本来の動き",
                    null, new ConfigurationManagerAttributes { Browsable = false }));
        }

        /// <summary>
        /// 設定画面の「DHHライト軸線固定」ボタン（明るさ補正の右）。押すたびにオン・オフ。
        /// DHH が無い・DHH の作りが読めない・「DHH 連携」がオフのときは押せない
        /// </summary>
        private void DrawDhhLightPinButton(float width, float height)
        {
            if (PinDhhLight == null) return;
            bool can = dhhLightField != null && !dhhLightPinOff && LinkDHH != null && LinkDHH.Value;
            bool cur = PinDhhLight.Value;

            GUI.enabled = can;
            bool next = GUILayout.Toggle(cur, F("DHHライト軸線固定: {0}", cur ? "ON" : "OFF"), GUI.skin.button,
                GUILayout.Width(width), GUILayout.Height(height));
            GUI.enabled = true;

            if (can && next != cur)
            {
                PinDhhLight.Value = next;
                Logger.LogInfo($"[DHH] DHHライト軸線固定: {(next ? "ON" : "OFF")}（パネルから）");
            }
        }

        /// <summary>Update から毎フレーム呼ぶ。最初の 1 回だけ DHH にパッチを当てる</summary>
        private void PatchDhhLightPinOnce()
        {
            if (dhhLightPinTried) return;
            dhhLightPinTried = true;

            ResolveDHH();
            if (dhhMainType == null) return;   // DHH が無い（ResolveDHH がログ済み）

            try
            {
                const BindingFlags IB = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo apply = dhhMainType.GetMethod("ApplyGraphicSetting", IB, null, Type.EmptyTypes, null);
                dhhLightField = dhhMainType.GetField("DHHLight", IB);
                dhhGraphicColorField = dhhMainType.GetField("GraphicColor", IB);
                if (apply == null || dhhLightField == null || dhhGraphicColorField == null
                    || !typeof(Light).IsAssignableFrom(dhhLightField.FieldType)
                    || dhhGraphicColorField.FieldType != typeof(Vector3[]))
                {
                    Logger.LogInfo($"[DHH] DHH ライトの作りが読めない。固定はしない"
                        + $"（ApplyGraphicSetting={(apply != null)} DHHLight={(dhhLightField != null)} GraphicColor={(dhhGraphicColorField != null)}）");
                    return;
                }

                new Harmony(GUID).Patch(apply,
                    postfix: new HarmonyMethod(typeof(HS2_ImporterCore).GetMethod(nameof(Postfix_DhhApplyGraphicSetting), BindingFlags.Static | BindingFlags.NonPublic)));
                Logger.LogInfo($"[DHH] DHH ライトの固定のパッチを当てた（ApplyGraphicSetting。DHHライト軸線固定: {(PinDhhLight != null && PinDhhLight.Value ? "ON" : "OFF")}）");
            }
            catch (Exception ex) { Logger.LogWarning($"[DHH] DHH ライトの固定のパッチに失敗（固定はしない）: {ex.Message}"); }
        }

        /// <summary>DHH の LateUpdate から毎フレーム来る。固定がオンならライトをカメラから外して向きをワールドで当て、オフならカメラの子に戻す</summary>
        private static void Postfix_DhhApplyGraphicSetting(object __instance)
        {
            if (dhhLightPinOff) return;
            try
            {
                Light light = dhhLightField.GetValue(__instance) as Light;
                if (light == null) return;   // ライトのチェックが外れている・消された後（Unity の偽 null も含む）

                Transform t = light.transform;
                bool pin = PinDhhLight != null && PinDhhLight.Value && LinkDHH != null && LinkDHH.Value;
                if (!pin)
                {
                    // 外したままのライトだけ戻す（DHH は必ずカメラの子として作るので、親が無いのはこちらが外したもの）。
                    // 戻した後は DHH が書く localEulerAngles がまたカメラ基準になる
                    if (t.parent == null && Camera.main != null)
                    {
                        t.SetParent(Camera.main.transform, false);
                        t.localPosition = Vector3.zero;
                        dhhLightPinnedLast = null;
                        Logger.LogInfo("[DHH] DHH ライトの固定をやめた（カメラの子に戻した）");
                    }
                    return;
                }

                if (t.parent != null)
                {
                    string parent = t.parent.name;
                    t.SetParent(null, false);
                    if (!ReferenceEquals(light, dhhLightPinnedLast))
                    {
                        dhhLightPinnedLast = light;
                        Logger.LogInfo($"[DHH] DHH ライトを '{parent}' から外して固定した（シーン '{t.gameObject.scene.name}'）");
                    }
                }

                Vector3[] gc = dhhGraphicColorField.GetValue(__instance) as Vector3[];
                if (gc != null && gc.Length > 2)
                    t.rotation = Quaternion.Euler(gc[2].x, gc[2].y, 0f);
            }
            catch (Exception ex)
            {
                dhhLightPinOff = true;
                Logger.LogWarning($"[DHH] DHH ライトの固定に失敗。以降は固定しない: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
