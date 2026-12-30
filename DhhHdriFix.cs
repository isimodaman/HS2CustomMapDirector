using HarmonyLib;
using System;
using System.Reflection;

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.38.0.0: DHH の HDRI ボタンでファイラーが開かない件の回避（2026-12-22 作者、A 案）。
    ///
    /// 症状: DHH で背景の HDRI を選ぼうとすると、ファイラーが開かずに「Custom HDRI pic loaded.」と出て、HDRI はオフのまま。
    ///
    /// 原因（DHH_Main を逆コンパイルして確認。DHH 自身の作り）:
    ///   HDRI ボタンの処理は
    ///     if (SkyboxID == 0 || CusHDRI == "") { SkyboxID = 0; CusHDRI = OpenFile(...); }
    ///     if (CusHDRI != "") LoadCusHDRI();
    ///   で、ファイラーを開くのは「今すでに HDRI を選んでいる」か「覚えている HDRI のパスが空」のときだけ。
    ///   HDRI 以外の背景を選んでいて、前に使った HDRI のパスを覚えている（.dhs の CusHDRI に残っている）と、
    ///   ファイラーを開かずに前の画像を読み直すだけで（そのとき出るのが ModText[80] の「Custom HDRI pic loaded.」）、
    ///   **SkyboxID を 0 に切り替えない**。何度押しても HDRI にならない。
    ///   DHH は保存のとき CusHDRI を背景の種類に関係なく書くので、一度 HDRI を使うと以後の .dhs に残り続ける
    ///   （12-22 の学校外.dhs・GraphicSetting.dhs は SkyboxID 6 で wide_street_01.jpg を覚えていた）。CMD が無くても起きる。
    ///
    /// やること: ApplyGraphicSetting()（DHH の LateUpdate から毎フレーム）の Postfix で、
    ///   **HDRI を選んでいない（SkyboxID != 0）のにパスを覚えていたら、パスを消す。**
    ///   → HDRI ボタンを押すと、いつもファイラーが開く。
    ///   HDRI を選んでいる間（SkyboxID == 0）は触らない。.dhs を読んで HDRI だった場合も、DHH は読んだ直後に画像を読み始めるので影響しない。
    ///   パスが使われるのは SkyboxID が 0 のときだけ（読み込み・ボタン）なので、消して失うものは「同じ画像へワンクリックで戻る」こと（それも DHH の不具合で効いていなかった）。
    ///   消したあとに保存した .dhs には、HDRI のパスが空で入る。
    ///
    /// 「DHH 連携」がオフのときは何もしない。DHH の作りが読めなければ黙って何もしない（ResolveDHH と同じ考え方）。
    /// </summary>
    public partial class HS2_ImporterCore
    {
        private static FieldInfo dhhSkyboxIdField;   // DHH_Main.SkyboxID (int、0 が HDRI)
        private static FieldInfo dhhCusHdriField;    // DHH_Main.CusHDRI (string、HDRI 画像のフルパス)
        private static bool dhhHdriFixTried;
        private static bool dhhHdriFixOff;           // 例外が出たら以降は何もしない

        /// <summary>Update から毎フレーム呼ぶ。最初の 1 回だけ DHH にパッチを当てる</summary>
        private void PatchDhhHdriFixOnce()
        {
            if (dhhHdriFixTried) return;
            dhhHdriFixTried = true;

            ResolveDHH();
            if (dhhMainType == null) return;   // DHH が無い（ResolveDHH がログ済み）

            try
            {
                const BindingFlags IB = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo apply = dhhMainType.GetMethod("ApplyGraphicSetting", IB, null, Type.EmptyTypes, null);
                dhhSkyboxIdField = dhhMainType.GetField("SkyboxID", IB);
                dhhCusHdriField = dhhMainType.GetField("CusHDRI", IB);
                if (apply == null || dhhSkyboxIdField == null || dhhCusHdriField == null
                    || dhhSkyboxIdField.FieldType != typeof(int) || dhhCusHdriField.FieldType != typeof(string))
                {
                    Logger.LogInfo($"[DHH] DHH の HDRI の作りが読めない。HDRI ボタンの回避はしない"
                        + $"（ApplyGraphicSetting={(apply != null)} SkyboxID={(dhhSkyboxIdField != null)} CusHDRI={(dhhCusHdriField != null)}）");
                    return;
                }

                new Harmony(GUID).Patch(apply,
                    postfix: new HarmonyMethod(typeof(HS2_ImporterCore).GetMethod(nameof(Postfix_DhhHdriFix), BindingFlags.Static | BindingFlags.NonPublic)));
                Logger.LogInfo("[DHH] HDRI ボタンの回避のパッチを当てた（HDRI を選んでいない間は、覚えている HDRI のパスを消す）");
            }
            catch (Exception ex) { Logger.LogWarning($"[DHH] HDRI ボタンの回避のパッチに失敗（回避はしない）: {ex.Message}"); }
        }

        /// <summary>DHH の LateUpdate から毎フレーム来る。HDRI 以外の背景なのにパスを覚えていたら消す</summary>
        private static void Postfix_DhhHdriFix(object __instance)
        {
            if (dhhHdriFixOff || LinkDHH == null || !LinkDHH.Value) return;
            try
            {
                if ((int)dhhSkyboxIdField.GetValue(__instance) == 0) return;
                string path = dhhCusHdriField.GetValue(__instance) as string;
                if (string.IsNullOrEmpty(path)) return;

                dhhCusHdriField.SetValue(__instance, "");
                Logger.LogInfo($"[DHH] HDRI を選んでいないので、DHH が覚えていた HDRI のパスを消した（HDRI ボタンでファイラーが開くように）: '{path}'");
            }
            catch (Exception ex)
            {
                dhhHdriFixOff = true;
                Logger.LogWarning($"[DHH] HDRI ボタンの回避に失敗。以降はしない: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
