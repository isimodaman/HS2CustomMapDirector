using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// 座標操作 UI の絵（v0.5.0.0）。DLL に埋め込んだ PNG（Assets/）を読む。
    /// 素材は 作者 作の 座標操作UI_素材.png を tools/make_ui_assets.py で切り出したもの。
    /// 形は白で、色は描くときに GUI.color で付ける。
    /// </summary>
    internal static class UiAssets
    {
        private static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        /// <summary>Assets/{name}.png。無ければ null（描かずに済ませる）</summary>
        public static Texture2D Get(string name)
        {
            Texture2D t;
            if (cache.TryGetValue(name, out t) && t != null) return t;

            Assembly asm = typeof(UiAssets).Assembly;
            using (Stream s = asm.GetManifestResourceStream("HS2StudioMapEditor.Assets." + name + ".png"))
            {
                if (s == null) { cache[name] = null; return null; }
                var buf = new byte[s.Length];
                int at = 0;
                while (at < buf.Length) { int n = s.Read(buf, at, buf.Length - at); if (n <= 0) break; at += n; }
                t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                t.LoadImage(buf);
            }
            cache[name] = t;
            return t;
        }

        /// <summary>
        /// パッドの絵の中心（絵の左上原点、px）。tools/make_ui_assets.py が書き出す pads.txt と同じ値。
        /// 絵を描き直したらここも合わせる
        /// </summary>
        public static Vector2 PadCenter(string mode)
        {
            switch (mode)
            {
                case "rotate": return new Vector2(117.0f, 109.0f);
                case "scale": return new Vector2(106.0f, 119.0f);   // v0.6.5.0: 色付きの別素材（MapControler_UI_scale.png）
                default: return new Vector2(107.5f, 118.5f);
            }
        }
    }
}
