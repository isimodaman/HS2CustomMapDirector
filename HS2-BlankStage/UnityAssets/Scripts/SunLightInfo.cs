using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// HS2 の SunLightInfo のスタブ。**ビルド用であって、中身は実装しない。**
/// 理屈と出典は HPoint.cs の冒頭を参照。hooh のスタブから移植（ButtonMethod は除去）。
///
/// **マップのルートに付ける。** Manager.BaseMap.sunLightInfo は
/// GetComponentCache&lt;SunLightInfo&gt;(mapRoot) で引くので、ルート以外では見つからない。
///
/// 無くても BaseMap.MapVisible は emptyMapObject に落ちるので落ちない（IL確認済み）。
/// だが**キャラクターライトとフォグの設定がここにある**ので、
/// 無いと本編のキャラ照明が入らない。動作実績のあるマップMODは全部持っている。
///
/// rootObjectMaps が Mキー（Manager.Config.GraphicData.Map）で
/// SetActiveIfDifferent される対象。空マップなので空リストでよい。
/// environmentLightObjects は別系統で、MapVisible では消えない。
/// </summary>
public class SunLightInfo : MonoBehaviour
{
    [SerializeField] private Info _info = new Info();
    [SerializeField] private List<GameObject> environmentLightObjects = new List<GameObject>();
    [SerializeField] private List<GameObject> rootObjectMaps = new List<GameObject>();

    public Info info { get { return _info; } }

    public List<GameObject> RootObjectMaps
    {
        get { return rootObjectMaps; }
        set { rootObjectMaps = value; }
    }

    public List<GameObject> EnvironmentLightObjects { get { return environmentLightObjects; } }

    /// <summary>**宣言順は hooh のスタブに合わせてある。変えないこと。**</summary>
    [Serializable]
    public class Info
    {
        [Header("Back Color")] public Color charaLightADVBackColor = Color.white;
        [Header("Back Strength")] public float charaLightADVBackintensity = 0.1f;

        [Header("Adv Character Light Setting")]
        public Color charaLightADVFrontColor = Color.white;

        [Header("Front (Key) Strength")] public float charaLightADVFrontintensity = 1f;
        [Header("Back Color")] public Color charaLightBackColor = Color.gray;
        [Header("Back Strength")] public float charaLightBackintensity = 0.1f;
        [Header("H Character Light Setting")] public Color charaLightFrontColor = Color.white;
        [Header("Front (Key) Strength")] public float charaLightFrontintensity = 1f;
        [Header("Aperture")] public float dofAperture;
        [Header("Focal Width")] public float dofFocalSize;
        [Header("Setting The Depth Of Field")] public bool dofUse;
        [Header("Color")] public Color fogColor;
        [Header("Fog Strength")] public float fogDensity;
        [Header("Background Fog")] public bool fogExcludeFarPixels;
        [Header("Fog Height")] public float fogHeight;
        [Header("Fog Height Density")] public float fogHeightDensity;
        [Header("Fog Settings")] public bool fogUse;
        [Header("Strength")] public float reflectProbeintensity;
        [Header("Reflect Probe Settings")] public Texture reflectProbeTexture;
        [Header("Growth")] public float sunShaftsBlurSize;
        [Header("Color")] public Color sunShaftsColor;
        [Header("Strength")] public float sunShaftsIntensity;
        [Header("Range")] public float sunShaftsMaxRadius;
        [Header("Threshold Color")] public Color sunShaftsThresholdColor;
        [Header("Shafts Caster")] public Transform sunShaftsTransform;
        [Header("Camera Sun Shafts Settings")] public bool sunShaftsUse;
        [Header("Display Object Settings")] public List<GameObject> visibleList = new List<GameObject>();
    }
}
