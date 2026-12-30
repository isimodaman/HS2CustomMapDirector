using System.Collections.Generic;
using UnityEngine;

// HS2 Studio Map Editor と HS2 Custom Map Director が共有する。両方の csproj からリンクする。
namespace HS2MapEdit.Unbatch
{
    /// <summary>
    /// マップの焼き込み照明（ライトマップ）を外す・戻す（2026-10-20 作者 決定）。
    ///
    /// ライトマップのマップは、家具を動かしたり消したりすると、焼き込みの影が床や壁に残る（影の地縛霊）。
    /// 実行時には焼き直せないので、マップ全体のライトマップを外す選択肢を用意する。既定はオフで、外すかはユーザー判断。
    /// 外したときのライティングは、スタジオのライト等でユーザーが設計する（README で補足）。
    ///
    /// 外し方は Renderer ごとに lightmapIndex = -1。LightmapSettings.lightmaps は触らない
    /// （マップ以外のものにも効いてしまうため）。元の値は控えておき、戻すときに書き戻す。
    /// </summary>
    public static class LightmapToggle
    {
        private struct Saved
        {
            public int index;
            public Vector4 scaleOffset;
        }

        private static readonly Dictionary<Renderer, Saved> saved = new Dictionary<Renderer, Saved>();

        public static bool IsDisabled { get; private set; }

        /// <summary>roots の配下の全 Renderer のライトマップを外す。外した数を返す</summary>
        public static int Disable(IEnumerable<Transform> roots)
        {
            int n = 0;
            foreach (Transform root in roots)
            {
                if (root == null) continue;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    int idx = r.lightmapIndex;
                    if (idx < 0 || idx >= 0xFFFE || saved.ContainsKey(r)) continue;
                    saved[r] = new Saved { index = idx, scaleOffset = r.lightmapScaleOffset };
                    r.lightmapIndex = -1;
                    n++;
                }
            }
            IsDisabled = true;
            return n;
        }

        /// <summary>外したものを元に戻す</summary>
        public static int Restore()
        {
            int n = 0;
            foreach (KeyValuePair<Renderer, Saved> kv in saved)
            {
                if (kv.Key == null) continue;
                kv.Key.lightmapIndex = kv.Value.index;
                kv.Key.lightmapScaleOffset = kv.Value.scaleOffset;
                n++;
            }
            saved.Clear();
            IsDisabled = false;
            return n;
        }

        /// <summary>
        /// 静的バッチから外したとき。ライトマップの位置は UV1 に焼き込まれているので、戻すときの値も (1,1,0,0) にする
        /// （控えた値は結合メッシュ用で、そのまま戻すと二重に掛かる）
        /// </summary>
        public static void OnUnbatched(Renderer r)
        {
            Saved s;
            if (r != null && saved.TryGetValue(r, out s))
            {
                s.scaleOffset = new Vector4(1f, 1f, 0f, 0f);
                saved[r] = s;
            }
        }

        /// <summary>
        /// マップの中の物を複製したとき（2026-10-27）。外している最中なら写しの値も外れた状態なので、
        /// 元の物の控えを写しにも持たせ、戻すときに一緒に戻す
        /// </summary>
        public static void OnCloned(Renderer source, Renderer clone)
        {
            Saved s;
            if (source != null && clone != null && saved.TryGetValue(source, out s)) saved[clone] = s;
        }

        /// <summary>控えを捨てる（戻さない）。マップが入れ替わったとき</summary>
        public static void Forget()
        {
            saved.Clear();
            IsDisabled = false;
        }
    }
}
