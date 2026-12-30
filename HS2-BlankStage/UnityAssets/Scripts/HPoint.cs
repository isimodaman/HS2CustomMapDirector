using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// HS2 の HPoint のスタブ。**ビルド用であって、中身は実装しない。**
/// 名前空間を付けないこと。クラス名・フィールド名を変えないこと。
///
/// hooh's ModdingTool の同名スタブから、直列化に関係する部分だけを移植した
/// （2026-10-04）。本家は MyBox / ObiCollider / RootMotion に依存するので丸写しは通らない。
///   出典: github.com/hooh-hooah/ModdingTool
///         Assets/Modding Tool Runtime/Scripts/HS2/Scripts/HPoint.cs
///
/// **フィールドの宣言順は変えないこと。** AssetBundle の TypeTree に順序が載る。
/// 動作実績のある他MOD（Fouetty 等）と同じ並びにしてある。
///
/// 実行時の挙動（Assembly-CSharp.dll の IL で確認）:
///   - Init は冒頭で this.data = new HpointData() と**無条件に作り直す**。
///     したがって data が直列化されていなくても無害。
///   - id は HResourceTables.loadHPointDatas の引き当てにしか使われない。
///     **表に無い番号 ＝ モーション除外ゼロ。**
///   - colHide / colShow（ObiCollider 辞書）と nowUsing は直列化されないので省略。
///   - 本物には showerMasturbation (bool) もあるが、hooh のスタブは static にして
///     直列化していない。動作実績に合わせて省略する。
/// </summary>
public class HPoint : MonoBehaviour
{
    // ---- ここから直列化される。順序厳守 ----

    /// <summary>モーション除外表。Init が作り直すので値は問わない</summary>
    [SerializeField] private HpointData data = new HpointData();

    /// <summary>このhpointが有効な間だけ隠すオブジェクト</summary>
    [SerializeField] private GameObject[] hideObj = new GameObject[0];

    /// <summary>シャワーイベントで隠すオブジェクト</summary>
    [SerializeField] private GameObject[] hideShower = new GameObject[0];

    /// <summary>除外表のキー。**表に無い番号にすると全モーションが使える**</summary>
    [Tooltip("Registered ID")] public int id;

    /// <summary>このhpointが有効な間だけ出すオブジェクト</summary>
    [SerializeField] private GameObject[] showObj = new GameObject[0];

    // ---- ここまで ----

    public HpointData Data
    {
        get { return data; }
        set { data = value; }
    }

    [Serializable]
    public struct NotMotionInfo
    {
        [HideInInspector] public List<int> motionID;
    }

    [Serializable]
    public class HpointData
    {
        public NotMotionInfo[] notMotion = new NotMotionInfo[6];

        public HpointData()
        {
            notMotion = new NotMotionInfo[6];
            for (var i = 0; i < notMotion.Length; i++) notMotion[i].motionID = new List<int>();
        }
    }
}
