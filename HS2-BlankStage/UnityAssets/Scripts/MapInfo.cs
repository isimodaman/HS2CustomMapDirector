using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// HS2 の MapInfo のスタブ。**ビルド用であって、中身は実装しない。**
/// 理屈と出典は HPoint.cs の冒頭を参照。名前空間を付けないこと。
///
/// 本編（Hシーン）のマップ一覧は Manager.BaseMap.infoTable から引かれ、
/// その中身は abdata/map/list/mapinfo/*.unity3d の MapInfo から来る。
/// **スタジオ用の Map_*.csv とは別系統。**
///
/// Manager.BaseMap.LoadMapInfo が
///   GetAllAssets&lt;MapInfo&gt;(...).Select(x =&gt; x.param) を辿って
///   dict[param.No] = param  （set_Item なので重複キーでも例外にはならない）
/// を組む。**No が衝突すると無言で上書きされる。**
///
/// 既定値は hooh's ModdingTool の MapInfo.cs に合わせた（2026-10-04）。
/// 導入済みMOD 87件の実測分布とも一致する（Draw は 87/87 が 2、State は 1 が多数）。
/// </summary>
public class MapInfo : ScriptableObject
{
    public List<Param> param = new List<Param>();

    [Serializable]
    public class Param
    {
        /// <summary>
        /// ILLUSION が使用済みのスロット（hooh のソースより）。バニラの実測と一致。
        /// **static なので直列化されない。**
        /// </summary>
        public static readonly int[] ReservedMapSlots =
            { 0, 1, 2, 3, 4, 100, 101, 102, 103, 5, 6, 7, 8, 9, 10, 12, 13, 14, 15, 50, 51, 52, 53, 16, 500 };

        /// <summary>
        /// hooh のツールが入れる Events の既定値。17要素。
        /// -1 を含むとロビーから選べる。0 以降はストーリーイベントのカテゴリ。
        /// </summary>
        public static readonly int[] DefaultADVEventCategories =
            { -1, 0, 1, 2, 10, 11, 16, 18, 19, 20, 21, 23, 24, 25, 26, 27, 33 };

        // ---- ここから直列化される。順序は本物の宣言順に合わせてある ----

        /// <summary>和名・英名の2要素。1要素目が MapKey になる</summary>
        public List<string> MapNames = new List<string> { "Japanese Name", "English Name" };

        /// <summary>マップID。**10000 を超えると ChicksDig のランダムプールに入る**</summary>
        public int No = -1;

        /// <summary>シーンバンドルのパス</summary>
        public string AssetBundleName;

        /// <summary>バンドル内のシーン名（拡張子・パスなし）</summary>
        public string AssetName;

        /// <summary>Assembly-CSharp 全体から参照されていない。1 でよい</summary>
        public int State = 1;

        public bool isOutdoors;

        /// <summary>
        /// マップ選択UIのフィルタ。**-1 は一覧から隠す意味。**
        ///   MapSelectUI       : Draw == 0 || Draw == 2 で表示
        ///   FurRoom / Lobby   : Draw != -1 で表示
        /// バニラは 2=通常 / 1=DLC枠 / -1=隠し。MODは実測 87/87 が 2。
        /// </summary>
        public int Draw = 2;

        /// <summary>ロビー一覧は Events.Contains(-1) を要求する</summary>
        public int[] Events = DefaultADVEventCategories;

        public string ThumbnailManifest_L;
        public string ThumbnailBundle_L;
        public string ThumbnailAsset_L;
        public string ThumbnailManifest_S;
        public string ThumbnailBundle_S;
        public string ThumbnailAsset_S;

        /// <summary>イベント専用マップのフラグ</summary>
        public bool isADV;
    }
}
