using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// HS2 の HPointList のスタブ。**ビルド用であって、中身は実装しない。**
/// 理屈と出典は HPoint.cs の冒頭を参照。
///
/// 実行時の Init() は IL で確認済み:
///   foreach (var g in HpointGroup) {
///       if (g.HPoints == null) continue;
///       HPoints = g.HPoints.GetComponentsInChildren&lt;HPoint&gt;();
///       lst.Add(g.Place, HPoints.ToList());   // ← Add なので Place 重複で例外
///   }
///
/// **1つの点を全 Place で共有しても通る。** Place が重複しなければよい。
/// GetComponentsInChildren は自分自身を含むので、HPoints と Start が
/// 同一オブジェクトでも index 0 で一致する。
///
/// HPoints（HPoint[]）は Init のループ内で使い回される作業変数。
/// hooh のスタブも private にして直列化していない。合わせてある。
/// lst は Dictionary なので Unity は直列化しない。
/// </summary>
public class HPointList : MonoBehaviour
{
    /// <summary>
    /// 場所カテゴリの宣言。**ここに無い Place の体位は一切選べない。**
    /// GetStartPoint が lst.ContainsKey(place) で弾くため。
    /// </summary>
    [SerializeField] private PlaceInfo[] HpointGroup;

    private HPoint[] HPoints;

    public Dictionary<int, List<HPoint>> lst;

    /// <summary>
    /// **Place は任意のスロット番号ではなく、面・家具の種別。**
    /// hooh のツールは Place = HPoint.id と代入している（出典のソース参照）。
    /// 0=床 / 2=壁 / 3=椅子(厚4.07) / 4=机(厚6) / 9=カウンター(厚9.05) / 10=階段。
    ///
    /// Blank Stage では id と Place を**意図的に分離**している。
    /// Place は全種別を宣言して体位の制約をゼロにし、
    /// id は除外表に無い番号にしてモーション除外もゼロにする。
    /// 机・椅子・カウンターの体位は面がある前提で作られているので、
    /// 動くがキャラは浮く。見え方の一致は目的ではないので許容。
    /// </summary>
    [Serializable]
    public class PlaceInfo
    {
        [Header("Hポイントグループ")] public GameObject HPoints;
        [Header("場所")] public int Place;
        [Header("開始ポイント")] public GameObject Start;
    }

    [Serializable]
    public class LoadInfo
    {
        public string Manifest;
        public string Name;
        public string Path;
    }

#if UNITY_EDITOR
    // HpointGroup は本物と同じく private。ビルダーからはこの口で触る
    public void EditorSetHpointGroup(PlaceInfo[] groups) { HpointGroup = groups; }
    public PlaceInfo[] EditorGetHpointGroup() { return HpointGroup; }
#endif
}
