using System.Collections.Generic;
using UnityEngine;

namespace Map
{
    /// <summary>
    /// HS2 の Map.MapVisibleList のスタブ。**ビルド用であって、中身は実装しない。**
    /// 理屈と出典は HPoint.cs の冒頭を参照。**名前空間 Map が必要。**
    ///
    /// Manager.BaseMap.Reserve が mapRoot.GetComponent&lt;Map.MapVisibleList&gt;() で引く。
    /// null でも落ちないが、動作実績のあるマップMODは全部持っているので合わせる。
    /// 空マップなので _list は空でよい。
    /// </summary>
    public class MapVisibleList : MonoBehaviour
    {
        [SerializeField] private List<GameObject> _list = new List<GameObject>();

        [SerializeField] private int offButton;

        [SerializeField] private int onButton;

        public List<GameObject> list { get { return _list; } }
    }
}
