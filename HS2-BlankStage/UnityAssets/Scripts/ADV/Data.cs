using System;
using UnityEngine;

namespace ADV.EventCG
{
    /// <summary>
    /// HS2 の ADV.EventCG.Data のスタブ。**ビルド用であって、中身は実装しない。**
    /// 理屈は HPoint.cs の冒頭を参照。**名前空間 ADV.EventCG が必要。** ファイル名はクラス名と同じにすること（Unity の決まり）。
    ///
    /// ストーリーのイベント（待ち合わせ等）でキャラとカメラを置く位置。
    /// adv/eventcg/&lt;マップ番号&gt;.unity3d に「&lt;マップ名&gt;_EventNN」のプレハブとして入れる。
    /// 読み込みに失敗しても HS2_ChicksDigMapModdersPlugin が代わりのものを作るので、無くても進行は止まらない。
    /// </summary>
    public class Data : MonoBehaviour
    {
        public string mapName;
        public Scene[] scenes = new Scene[0];

        [Serializable]
        public class Scene
        {
            public Chara[] charas = new Chara[0];

            [Serializable]
            public class Chara
            {
                public int no;
            }
        }
    }
}
