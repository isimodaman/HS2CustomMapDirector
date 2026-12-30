using UnityEngine;

namespace Map
{
    /// <summary>
    /// HS2 の Map.MapEnvSetting のスタブ。**ビルド用であって、中身は実装しない。**
    /// 理屈は HPoint.cs の冒頭を参照。**名前空間 Map が必要。**
    ///
    /// マップの環境音の持ち主。Blank Stage は音を持たないので空。
    /// 動作実績のあるマップに合わせて env_00 に付ける（env_00 は SunLightInfo.rootObjectMaps の唯一の要素）。
    /// </summary>
    public class MapEnvSetting : MonoBehaviour
    {
        public AudioSource[] audioSources = new AudioSource[0];
    }
}
