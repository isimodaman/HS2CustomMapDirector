using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// v0.22.1.0: ゲームの画面のうち、モニターに実際に見えている範囲（2027-01-01 作者。パネルの下端が画面の外へ出て、
    /// 右下の角をつまめなくなった）。ウィンドウ表示では、ゲームの窓がモニターより大きいとタイトルバーの分だけ下がはみ出し、
    /// タスクバーにも隠れる。Screen.width/height はそれを知らないので、Windows から窓とモニターの作業領域を取って重ねる。
    /// 返すのは Screen と同じ px・左上原点（GUI の座標）。取れないとき（窓が見つからない・最小化など）は Fallback
    /// </summary>
    internal static class ScreenArea
    {
        private const float RefreshInterval = 0.5f;   // 窓の移動に追いつく間隔（秒）。OnGUI は1フレームに何度も呼ばれるので毎回は取らない
        private const int MinVisible = 100;           // 見えている幅・高さがこれより小さければ当てにしない（最小化の途中など）
        // v0.22.2.0: Windows から取れないときの控え（ウィンドウ表示だけ）。100% の表示でタイトルバーと枠が約31px、タスクバーが約48px
        private const int FallbackFrameH = 40, FallbackTaskbarH = 48, FallbackFrameW = 16;

        private static Rect cached;
        private static float nextRefresh = -1f;
        private static IntPtr window = IntPtr.Zero;
        private static bool warned;

        /// <summary>v0.22.2.0: 次の Visible で取り直す（窓も探し直す）。パネルを開き直したときに呼ぶ</summary>
        internal static void Refresh()
        {
            nextRefresh = -1f;
            window = IntPtr.Zero;
        }

        internal static Rect Visible()
        {
            if (Time.unscaledTime < nextRefresh && cached.width > 0f) return cached;
            nextRefresh = Time.unscaledTime + RefreshInterval;
            cached = Measure();
            return cached;
        }

        private static Rect Measure()
        {
            Rect full = Fallback();
            if (Application.platform != RuntimePlatform.WindowsPlayer) return full;
            try
            {
                if (window == IntPtr.Zero || !IsWindow(window)) window = FindGameWindow();
                if (window == IntPtr.Zero) return full;

                RECT c;
                if (!GetClientRect(window, out c)) return full;
                int cw = c.Right - c.Left, ch = c.Bottom - c.Top;
                if (cw <= 0 || ch <= 0) return full;
                POINT o = new POINT();
                if (!ClientToScreen(window, ref o)) return full;

                IntPtr mon = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
                MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) return full;
                // 全画面ならゲームがタスクバーの上に出るのでモニター全体、ウィンドウ表示ならタスクバーを除いた作業領域
                RECT a = Screen.fullScreen ? mi.rcMonitor : mi.rcWork;

                int l = Math.Max(0, a.Left - o.X), t = Math.Max(0, a.Top - o.Y);
                int r = Math.Min(cw, a.Right - o.X), b = Math.Min(ch, a.Bottom - o.Y);
                if (r - l < MinVisible || b - t < MinVisible) return full;
                // 窓の px と Screen の px が違うとき（DPI の仮想化など）は比で直す
                float sx = Screen.width / (float)cw, sy = Screen.height / (float)ch;
                return new Rect(l * sx, t * sy, (r - l) * sx, (b - t) * sy);
            }
            catch (Exception e)
            {
                if (!warned) Plugin.Logger.LogWarning($"[SME] 画面の見えている範囲を取れない。控えめな範囲を使う: {e.Message}");
                warned = true;
                nextRefresh = float.MaxValue;   // 失敗したら、パネルを開き直すまで取り直さない（ログは1回だけ）
                return full;
            }
        }

        /// <summary>
        /// v0.22.2.0: Windows から取れないときの範囲。全画面なら画面全体。ウィンドウ表示で、ゲームの窓がデスクトップから
        /// タイトルバー・タスクバーの分を引いた大きさより大きければ、その分を下と右から控える（窓の位置は分からないので左上に寄せる）
        /// </summary>
        private static Rect Fallback()
        {
            Rect full = new Rect(0f, 0f, Screen.width, Screen.height);
            if (Screen.fullScreen) return full;
            Resolution d = Screen.currentResolution;   // ウィンドウ表示ではデスクトップの解像度
            if (d.width <= 0 || d.height <= 0) return full;
            float w = Mathf.Min(Screen.width, d.width - FallbackFrameW);
            float h = Mathf.Min(Screen.height, d.height - FallbackFrameH - FallbackTaskbarH);
            if (w < MinVisible || h < MinVisible) return full;
            return new Rect(0f, 0f, w, h);
        }

        /// <summary>このプロセスの Unity の窓（UnityWndClass）。見つからなければ Zero</summary>
        private static IntPtr FindGameWindow()
        {
            uint pid = GetCurrentProcessId();
            IntPtr found = IntPtr.Zero;
            var name = new StringBuilder(64);
            EnumWindowsProc cb = (h, _) =>
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p != pid || !IsWindowVisible(h)) return true;
                name.Length = 0;
                GetClassName(h, name, name.Capacity);
                if (name.ToString() != "UnityWndClass") return true;
                found = h;
                return false;
            };
            EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return found;
        }

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
    }
}
