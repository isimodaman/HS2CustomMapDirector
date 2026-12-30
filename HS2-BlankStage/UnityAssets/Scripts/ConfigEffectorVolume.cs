using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace CameraEffector
{
    /// <summary>
    /// HS2 の CameraEffector.ConfigEffectorVolume のスタブ。**ビルド用であって、中身は実装しない。**
    /// 理屈は HPoint.cs の冒頭を参照。**名前空間 CameraEffector が必要。**
    ///
    /// 本物は毎フレーム、ゲームの画質設定とHシーンの画面効果パネルの値で
    /// postProcessVolume の各効果の active と rp（映り込みのプローブ）の enabled を書き直す。
    /// 画面効果パネルのオンオフが効くのはこれがあるから（2026-10-12 実測、CMD 引継書14 §3.1）。
    /// 動作実績のあるマップ（Fouetty 系・バニラ）は PostProcessVolume (default) と (user) の2つに付けている。
    /// 前回の自作版（2026-10-06）には無かった。
    ///
    /// フィールドの並びは Assembly-CSharp.dll の宣言順（2026-10-28 Cecil で確認）。
    /// </summary>
    public class ConfigEffectorVolume : MonoBehaviour
    {
        public PostProcessVolume postProcessVolume;
        public bool isBloom = true;
        public bool isAo = true;
        public bool isSsr = true;
        public bool isVignette = true;
        public ReflectionProbe rp;
        public bool isHSceneSettingUse = true;
        public ParticleSystem particle;
    }
}
