using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// v0.13.4.0: SME のパッドでドラッグしている間、選んでいるライトの範囲の線（スポットの円錐・ポイントの球）を SME が描く
    /// （2026-11-09 作者。ドラッグ中はバニラの線が消えて、どれだけ回ったか見えなかった）。
    /// 描くのはバニラの関数（Studio.LightLine.DrawLine）そのものなので、見た目はバニラと同じ。毎フレーム描く。
    /// バニラの線が消える原因は突き止めていない（A 案。バニラの線も出ているときは同じ線が重なるだけ）。
    /// ライトごとの「線を表示」（lightInfo.drawTarget）と、バニラの線の表示切り替え（DrawLightLine.enabled）には従う
    /// </summary>
    internal static class LightGuide
    {
        private static readonly List<OCILight> lights = new List<OCILight>();
        private static bool hooked;

        public static void Hook()
        {
            if (hooked) return;
            hooked = true;
            Camera.onPostRender += OnPostRender;
        }

        /// <summary>EditorPanel.Update から毎フレーム。ドラッグ中でなければ空にする</summary>
        public static void Set(IEnumerable<OCILight> list)
        {
            lights.Clear();
            if (list != null) lights.AddRange(list);
        }

        private static void OnPostRender(Camera cam)
        {
            if (lights.Count == 0 || cam != Camera.main) return;
            GuideObjectManager gm = Singleton<GuideObjectManager>.Instance;
            if (gm == null || gm.drawLightLine == null || !gm.drawLightLine.enabled) return;
            foreach (OCILight o in lights)
            {
                Light l = o != null ? o.light : null;
                if (l == null || (l.type != LightType.Spot && l.type != LightType.Point)) continue;
                if (o.lightInfo != null && !o.lightInfo.drawTarget) continue;
                LightLine.DrawLine(l);
            }
        }
    }
}
