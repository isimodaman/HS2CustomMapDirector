using System;
using UnityEngine;

/// <summary>
/// HS2 の LightmapPrefab のスタブ。**ビルド用であって、中身は実装しない。**
/// 理屈は HPoint.cs の冒頭を参照。
///
/// 焼き込み照明の割り当てをプレハブ単位で持つためのもの。Blank Stage は焼き込み照明を持たないので空。
/// 動作実績のあるマップに合わせて、マップのルートに付けておく。
/// </summary>
public class LightmapPrefab : MonoBehaviour
{
    public LightmapParameter[] lightmapParameters = new LightmapParameter[0];

    [Serializable]
    public class LightmapParameter
    {
        public int lightmapIndex;
        public Vector4 scaleOffset;
        public Renderer renderer;
    }
}
