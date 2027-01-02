using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using KKAPI;
using KKAPI.Studio.SaveLoad;
using UnityEngine;
using HS2MapEdit;   // v0.21.0.0: 画面の文字の訳（UiText）

[assembly: AssemblyTitle("HS2 Studio Map Editor")]
[assembly: AssemblyCompany("isimodaman")]
[assembly: AssemblyProduct("HS2 Studio Map Editor")]
[assembly: AssemblyCopyright("Copyright © 2026 isimodaman")]
[assembly: AssemblyVersion(HS2StudioMapEditor.Plugin.Version)]
[assembly: AssemblyFileVersion(HS2StudioMapEditor.Plugin.Version)]

namespace HS2StudioMapEditor
{
    /// <summary>
    /// スタジオで、マップを構成するオブジェクト（スタジオのマップの中身と、アイテム形式のマップの中身）を
    /// 編集してシーンに保存する。本編への再現は HS2 Custom Map Director（CMD）が受け持つ。
    /// 両者をつなぐのは保存形式（Shared/MapEditFormat.cs）だけ。
    ///
    /// Map Controller（mikke.MapController）は外してある前提（2026-10-12 決定）。
    ///
    /// v0.8.0.0: 本編でも動く（2026-10-27 作者 の方針。本編のマップを「ちょっといじる」ため）。
    /// 本編では H シーンの元のマップだけが対象で、保存・読み込みは CMD の設定が受け持つ。
    /// 本編とスタジオの Assembly-CSharp は別物だが、エディタが使う型はどちらにもある（2026-10-27 Cecil で確認）
    /// </summary>
    [BepInPlugin(GUID, PluginName, Version)]
    [BepInProcess(KoikatuAPI.StudioProcessName)]
    [BepInProcess(KoikatuAPI.GameProcessName)]
    [BepInDependency(KoikatuAPI.GUID)]
    public class Plugin : BaseUnityPlugin
    {
        public const string GUID = HS2MapEdit.MapEditFormat.ExtendedDataId;   // com.isimodaman.hs2.studiomapeditor
        public const string PluginName = "HS2-Studio Map Editor";
        public const string Version = "0.22.3.0";

        internal static new ManualLogSource Logger;
        internal static Plugin Instance;

        /// <summary>スタジオなら true、本編なら false（v0.8.0.0）</summary>
        internal static bool InStudio { get; private set; }

        internal static ConfigEntry<KeyboardShortcut> CfgHotkey;
        internal static ConfigEntry<float> CfgScale;
        internal static ConfigEntry<Vector2> CfgWindowPosition;
        internal static ConfigEntry<Vector2> CfgWindowSize;
        internal static ConfigEntry<bool> CfgShowHelp;   // v0.22.0.0: 説明文の表示（パネルのボタンで切り替える。CM には出さない）
        // v0.6.1.0: 座標操作のマウス感度（モードごとの最小・最大）。押した位置で最小〜最大を選ぶ
        // （パッドは中心〜外側、くさびは左端〜右端）。[0]=移動 [1]=回転 [2]=拡縮
        internal static ConfigEntry<float>[] CfgSensMin = new ConfigEntry<float>[3];
        internal static ConfigEntry<float>[] CfgSensMax = new ConfigEntry<float>[3];
        internal static ConfigEntry<bool> CfgPickDiagnosis;

        private EditorPanel panel;
        private KKAPI.Studio.UI.Toolbars.SimpleToolbarToggle toolbarToggle;   // v0.13.3.0: スタジオの左ツールバーの開閉ボタン

        private void Awake()
        {
            Logger = base.Logger;
            Instance = this;
            InStudio = KKAPI.Studio.StudioAPI.InsideStudio;

            // v0.21.0.0: 表示の言語（日本語 / English、既定は日本語。2026-12-30 作者）。**ほかの Bind より先に。**
            // 画面の名前と説明は UiText.Describe で訳す（日英を並べて書いていた説明は、選んだ言語だけになる）。
            // cfg の見出しと項目名は変えない（変えると別の項目になり値が戻る）。並びは Describe が作った順に固定する
            UiText.Init(Config, "1. General", msg => Logger.LogWarning(msg));
            // ホットキーの既定は無し（2026-10-12 作者 判断）。ConfigurationManager で割り当てる
            CfgHotkey = Config.Bind("1. General", "Panel Hotkey", KeyboardShortcut.Empty,
                UiText.Describe("パネルのホットキー", "エディタのパネルを開閉する"));
            CfgScale = Config.Bind("1. General", "Panel Scale", 1f,
                UiText.Describe("パネルの拡大率", "パネルの拡大率", new AcceptableValueRange<float>(0.5f, 3f)));
            CfgWindowPosition = Config.Bind("1. General", "Panel Position", new Vector2(-1f, -1f),
                UiText.Describe("パネルの位置", "パネルの位置。負の値なら右下"));
            // v0.12.0.0: パネルの大きさ。角のドラッグで変える（高さは 1080 と画面の高さまで）
            CfgWindowSize = Config.Bind("1. General", "Panel Size", new Vector2(460f, 860f),
                UiText.Describe("パネルの大きさ", "パネルの大きさ（右下の角をドラッグして変える）"));
            // v0.22.0.0: 説明文（操作の説明）を出すか。パネルの上の「説明文表示」で切り替え、状態だけをここに覚える。
            // 切り替えはパネルでするので CM には出さない（2027-01-01 作者。慣れたら消して、リストの面積を広く取る）
            CfgShowHelp = Config.Bind("1. General", "Show Help", true, new ConfigDescription(
                "Show the help text in the panel. Switched with the button at the top of the panel / パネルの説明文を出す。パネルの上のボタンで切り替える",
                null, new ConfigurationManagerAttributes { Browsable = false }));
            // v0.6.1.0: 旧 "2. Step"（< > ボタンの刻み）は、ボタンを外した v0.5.0.0 から使われていないので廃止。
            // 既定値は 作者 が触って決めた値（2026-10-26。移動を 0.002〜0.1 に。回転・拡縮は最初の値のまま）。
            // 項目名の頭の数字は設定画面の並び順のためだった（v0.21.0.0 から並びは Describe が決めるので、画面の名前には付けない）
            CfgSensMin[0] = Config.Bind("2. Mouse Sensitivity", "1 Move Min", 0.002f, UiText.Describe("移動の感度 最小", "移動: パッドの中心・くさびの左端の感度（1px あたり m）"));
            CfgSensMax[0] = Config.Bind("2. Mouse Sensitivity", "2 Move Max", 0.1f, UiText.Describe("移動の感度 最大", "移動: パッドの外側・くさびの右端の感度（1px あたり m）"));
            CfgSensMin[1] = Config.Bind("2. Mouse Sensitivity", "3 Rotate Min", 0.02f, UiText.Describe("回転の感度 最小", "回転: 中心・左端の感度（1px あたり 度）"));
            CfgSensMax[1] = Config.Bind("2. Mouse Sensitivity", "4 Rotate Max", 1.0f, UiText.Describe("回転の感度 最大", "回転: 外側・右端の感度（1px あたり 度）"));
            CfgSensMin[2] = Config.Bind("2. Mouse Sensitivity", "5 Scale Min", 0.0002f, UiText.Describe("拡縮の感度 最小", "拡縮: 中心・左端の感度（1px あたりの比率）"));
            CfgSensMax[2] = Config.Bind("2. Mouse Sensitivity", "6 Scale Max", 0.01f, UiText.Describe("拡縮の感度 最大", "拡縮: 外側・右端の感度（1px あたりの比率）"));
            // v0.3.1.0: 細いものが選べず後ろの大きなものが選ばれる件の切り分け用。手直しは保留中（2026-10-12）なので既定はオフ
            CfgPickDiagnosis = Config.Bind("9. Debug", "Pick Diagnosis Log", false,
                UiText.Describe("選択の判定のログ", "Ctrl+クリックの判定の中身をログに出す"));
        }

        private void Start()
        {
            // KKAPI の推奨どおり Start で登録する。遅いと最初のシーン読込を取りこぼす
            // v0.8.0.0: シーンへの保存はスタジオだけ（本編の保存は CMD の設定）
            if (InStudio) StudioSaveLoadApi.RegisterExtraBehaviour<SceneController>(GUID);
            panel = new EditorPanel();
            // v0.13.3.0: スタジオの左ツールバーにパネルの開閉ボタン（2026-11-08 作者。他のプラグインと同じ）。
            // 絵は design/toolbar_icons の C 案（拡縮のパッドの色の立方体＋SME。2026-11-08 作者 が選んだ）
            if (InStudio)
            {
                toolbarToggle = new KKAPI.Studio.UI.Toolbars.SimpleToolbarToggle(GUID + ".panel", "Studio Map Editor",
                    () => UiAssets.Get("toolbar_icon"), false, this, v => panel.Visible = v);
                KKAPI.Studio.UI.Toolbars.ToolbarManager.AddLeftToolbarControl(toolbarToggle);
            }
            Picker.Hook();   // 選んだノードの枠線
            if (InStudio) LightGuide.Hook();   // v0.13.4.0: ドラッグ中のライトの範囲の線
            StudioUndo.Hook();                 // v0.18.0.0: 削除の取り消し用。シーンの初期化の前に、隠した物をバニラに片付けさせる（スタジオだけ）
            Logger.LogInfo($"{PluginName} v{Version} loaded（{(InStudio ? "スタジオ" : "本編")}）");
        }

        private void Update()
        {
            // v0.9.1.0: 本編では H シーンの中でだけ開ける。H シーンを出たら閉じる（2026-10-28 作者）
            bool canOpen = InStudio || Manager.HSceneManager.isHScene;
            if (!canOpen) panel.Visible = false;
            else if (CfgHotkey.Value.IsDown()) panel.Visible = !panel.Visible;
            Unbatcher.Update();                 // 静的バッチの準備と差し替え、焼き込み照明（v0.4.0.0）
            if (InStudio) SceneController.ProcessPending();   // マップの編集はマップのロードを待って当てる
            if (InStudio) StudioUndo.Update();                // v0.18.0.0: 取り消せなくなった削除を確定する
            else GameBridge.Update();                         // v0.8.1.0: CMD の設定から受け取った編集も同じく待って当てる
            panel.Update();
            if (InStudio) HideVanillaGuide(panel.Visible);
            // × やホットキーで開け閉めしたときも、ボタンの見た目を合わせる
            if (toolbarToggle != null && toolbarToggle.Toggled.Value != panel.Visible) toolbarToggle.Toggled.OnNext(panel.Visible);
        }

        private void OnGUI()
        {
            panel.OnGUI();
        }

        // v0.13.3.0: SME を開いている間は、バニラの操作ガイド（移動・回転・拡縮の3軸）を隠す（2026-11-08 作者。
        // SME の軸の表示と重なって紛らわしい）。workInfo.visibleAxis（バニラの設定・保存される）は触らない。
        // v0.14.0.2: 隠し方を変えた。v0.13.3.0 はガイドのサブカメラの cullingMask から Studio/Col・Studio/Select を外していたが、
        // ライトの白い矢印（OCILight の 'Model'）も Studio/Select の層にいるので一緒に消えていた
        // （2026-11-10 v0.14.0.1 の診断ログで確定: Model layer=Studio/Select、サブカメラの mask=[Studio/Route]）。
        // 今は層は触らず、選んでいる物のガイドの3軸の部品（GuideObject.roots）だけを毎フレーム消す。
        // バニラは選び直しやモードの切り替えのたびに roots を出し直すので毎フレーム。閉じたら SetMode で元に戻す。
        // 選んでいない物の選択用の箱（Studio/Col）はバニラのまま出る
        private readonly System.Collections.Generic.HashSet<Studio.GuideObject> guidesHidden = new System.Collections.Generic.HashSet<Studio.GuideObject>();
        private static readonly FieldInfo rootsField = typeof(Studio.GuideObject).GetField("roots", BindingFlags.Instance | BindingFlags.NonPublic);

        private void HideVanillaGuide(bool hide)
        {
            Studio.GuideObjectManager gm = Singleton<Studio.GuideObjectManager>.Instance;
            if (hide && gm != null && rootsField != null)
            {
                Studio.GuideObject[] sel = gm.selectObjects;
                if (sel != null)
                    foreach (Studio.GuideObject g in sel)
                    {
                        if (g == null) continue;
                        GameObject[] roots = rootsField.GetValue(g) as GameObject[];
                        if (roots == null) continue;
                        foreach (GameObject r in roots) if (r != null && r.activeSelf) r.SetActive(false);
                        guidesHidden.Add(g);
                    }
                return;
            }
            if (guidesHidden.Count == 0) return;
            int mode = Studio.GuideObjectManager.GetMode();
            foreach (Studio.GuideObject g in guidesHidden) if (g != null) g.SetMode(mode, false);
            guidesHidden.Clear();
        }

        internal void TogglePanel() { panel.Visible = !panel.Visible && (InStudio || Manager.HSceneManager.isHScene); }
    }
}
