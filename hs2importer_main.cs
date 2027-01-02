using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using HS2MapEdit;   // v0.24.0.0: スタジオ用エディタと共有する保存形式（Shared/MapEditFormat.cs）
using static HS2MapEdit.UiText;   // v0.40.0.0: 画面の文字の訳（L・F。Shared/UiText.cs）
// v0.21.0.0: 画面効果の保存・復元で使う。**両方に DepthOfField があるので別名必須。**
// ScreenEffect.dof が指しているのはレガシー側 (IE.DepthOfField)。
using PP = UnityEngine.Rendering.PostProcessing;
using IE = UnityStandardAssets.ImageEffects;

namespace HS2_ImporterCore
{
    [BepInPlugin(GUID, PluginName, Version)]
    [BepInProcess("HoneySelect2.exe")]
    public partial class HS2_ImporterCore : BaseUnityPlugin
    {
        public const string GUID = "com.isimodaman.hs2.custommapdirector";
        public const string PluginName = "HS2-Custom Map Director";
        public const string Version = "0.40.0.2";

        // ==================== Config ====================
        private static ConfigEntry<bool> EnablePlugin;
        private static ConfigEntry<bool> ShowDebugInfo;
        private static ConfigEntry<KeyboardShortcut> UIHotkey;
        private static ConfigEntry<float> UIScale;
        // v0.37.1.0: 背景の透明度は設定をやめ 15% に固定（2026-12-22 作者「透過度が高すぎて見づらい。15% に固定」）
        private const int PanelBackgroundTransparency = 15;
        private static ConfigEntry<string> DefaultZipmodFolder;
        private static ConfigEntry<string> SceneFolder;
        private static ConfigEntry<bool> LinkDHH;
        private static ConfigEntry<bool> SaveDhhWithConfig;   // v0.31.0.0
        private static ConfigEntry<bool> SpawnSceneLights;
        private static ConfigEntry<bool> ApplySceneAmbientLight;
        private static ConfigEntry<float> AmbientScale;
        private static ConfigEntry<float> LightScale;
        private static ConfigEntry<bool> ApplySceneColorGrade;

        // ==================== State ====================
        private bool isInHScene = false;
        private bool showUI = false;

        // Studio items management
        private class StudioMapItem
        {
            public string zipmodFileName;
            // v0.6.7.0: 保存時に「どのMODか」を記録するための同一性情報
            public string guid;
            public string modName;
            // v0.9.0.0: シーンPNG取り込みか zipmod 直接読み込みかの区別。Config復元の分岐に使う
            public bool isScenePng;
            public string assetBundlePath;
            public AssetBundle loadedBundle;
            public Scene loadedScene;
            public List<GameObject> rootObjects = new List<GameObject>();
            // v0.6.6.0: 全rootObjectsを束ねる親コンテナ。Transformはこれにのみ適用する
            public GameObject containerObject;
            public Vector3 position = Vector3.zero;
            public float rotationY = 0f;
            public float scale = 1.0f;
            // v0.10.0.0: 座標調整モードの操作対象かどうか。選択単位は読み込んだファイル単位で、
            // シーン内部の個別オブジェクトは対象にしない（そこはStudioの領分）。
            public bool selected = false;
        }
        private List<StudioMapItem> loadedItems = new List<StudioMapItem>();

        // ---- v0.10.0.0: 一時グループコンテナ（複数選択時） ----
        private GameObject groupContainer = null;
        private readonly List<StudioMapItem> groupMembers = new List<StudioMapItem>();
        private Vector3 groupPosition = Vector3.zero;
        private float groupRotationY = 0f;
        private float groupScale = 1f;

        // ---- v0.10.0.0: UNDO（座標操作のみ） ----
        private class TransformSnapshot
        {
            public readonly List<StudioMapItem> items = new List<StudioMapItem>();
            public readonly List<Vector3> positions = new List<Vector3>();
            public readonly List<float> rotations = new List<float>();
            public readonly List<float> scales = new List<float>();
        }
        private readonly List<TransformSnapshot> undoStack = new List<TransformSnapshot>();
        private readonly List<TransformSnapshot> redoStack = new List<TransformSnapshot>();   // v0.30.2.0
        private const int UndoMax = 20;
        private bool undoPending = false;
        private int lastHotControl = 0;
        private float lastUndoPushTime = -99f;

        // IMGUIはLayoutパスとRepaintパスでコントロール数が一致していないと
        // "Mismatched LayoutGroup" で落ちる。削除とUNDOは loadedItems や
        // groupContainer を触ってコントロール数を変えるため、OnGUIの途中では実行せず
        // フラグだけ立てて Update で処理する。
        private bool pendingDeleteSelected = false;
        private bool pendingUndo = false;
        private bool pendingRedo = false;   // v0.30.2.0
        private bool pendingClearAll = false;
        // v0.28.0.1: 設定の「配置状況を初期化」から来たときだけ、元のマップの編集もやめる（座標調整モードの全削除はアイテムだけ）
        private bool pendingClearMapEdit = false;
        private bool clearRunning = false;
        // v0.6.7.0: Config復元中はバニラマップの自動トグルを個別ロード側で行わない
        private bool isConfigLoading = false;

        /// <summary>
        /// 設定の復元中で、その設定が画面効果を持っているときだけ true（v0.21.0.0）。
        /// シーンPNG由来の環境光・色調整の自動適用を抑える。
        /// **`isConfigLoading` だけでは足りない** ― 画面効果を持たない旧設定の復元では
        /// 従来どおりPNG由来を効かせたいので、二つの条件の論理積が要る。
        /// </summary>
        private bool suppressSceneGrading = false;
        /// <summary>
        /// 今の設定名（CurrentConfigName）の設定が画面効果・キャラライトを持っているか（v0.28.2.0）。
        /// 設定を読み込んだ／保存したあとにシーンPNGを追加で読み込んでも、**設定の値を優先**して
        /// PNG由来の値で上書きしない。持っていない項目だけ PNG の値を当てる（2026-10-30 作者）。
        /// 設定名と同じ所で立て・落とす
        /// </summary>
        private static bool configHasScreenEffect;
        private static bool configHasCharaLight;
        // v0.6.7.1(診断): Transformプローブのレート制限用
        private float lastProbeTime = 0f;

        // UI state
        // v0.10.0.0: 下端固定。x/y/height は OnGUI で毎フレーム決まるので初期値は仮。
        private Rect windowRect = new Rect(10, 0, 1260, 300);
        private List<string> zipmodList = new List<string>();
        private int selectedZipmodIndex = -1;
        private string filterText = "";

        // zipmod プルダウン
        private bool showZipmodDropdown = false;
        private Rect zipmodDropdownRect = new Rect(120, 80, 460, 560);
        private Vector2 zipmodDropdownScroll = Vector2.zero;

        // 読み込み済みアイテム一覧（旧実装は zipmod 一覧とスクロール位置を共用していて
        // 片方を動かすともう片方も動く不具合があった）
        private Vector2 loadedItemsScroll = Vector2.zero;

        // シーンPNG（v0.7.0.0時点ではUIのみ。解析は Phase 2 で実装）
        private class ScenePngEntry
        {
            public string path;
            public string fileName;
            public Texture2D thumbnail;
            public bool loadFailed;
        }
        private List<ScenePngEntry> scenePngList = new List<ScenePngEntry>();
        private int selectedScenePngIndex = -1;
        private Vector2 scenePngScroll = Vector2.zero;
        private string sceneFilterText = "";
        private int thumbnailsLoadedThisFrame = 0;

        // Config save/load
        private string configFolderPath;
        private int selectedConfigIndex = -1;
        private string configFileName = "config";

        // 座標調整の対象一覧（v0.30.0.0 でポップアップから常設へ。CmdPad.cs）
        private Vector2 targetPopupScroll = Vector2.zero;

        // 読み込みモードの「読み込み済み」リスト用。targetPopupScroll とは別に持つ。
        // 共用すると片方を動かしたときにもう片方の表示位置が飛ぶ
        private Vector2 loadedListScroll = Vector2.zero;
        private bool confirmClearAll = false;
        private Vector2 configScrollPosition = Vector2.zero;
        private List<string> existingConfigs = new List<string>();

        private new static ManualLogSource Logger;

        // ==================== Data Classes ====================
        // 設定ファイルのフォーマット版。旧ファイル(版表記なし)を読むと空文字になる
        // "3" (v0.21.0.0): 画面効果 (ScreenEffect) の保存・復元に対応
        // "4" (v0.23.0.0): キャラライト (charaLight) の保存・復元に対応
        // v0.28.0.0 以降、キーを足すだけなら版数は上げない（README の Data formats。読む側は知らないキーを無視する）。
        // mapEdit（v0.28.0.0）、ambientScale / lightScale（v0.35.0.0、明るさ補正）は "4" のまま足した
        private const string ConfigFormatVersion = "4";

        [Serializable]
        public class MapConfig
        {
            // v0.6.7.0: 「いつ・何を・いくつ」保存したかを設定ファイル自身に持たせる
            public string configVersion = "";
            public string pluginVersion = "";
            public string savedAt = "";
            public int itemCount = 0;
            // v0.10.0.0: バニラマップの表示状態。旧ファイルには無いので has〜 で有無を区別する
            public bool hasVanillaMapState = false;
            public bool vanillaMapVisible = true;
            // v0.13.0.0: 環境光。DHH/GraphicMod 併用時は切ったままにしたいので設定ごとに持つ
            public bool hasVanillaAmbientState = false;
            public bool vanillaAmbientLight = true;
            // v0.21.0.0: バニラの画面効果。これを持つ設定では、シーンPNG由来の
            // 環境光・色調整の自動適用を抑止する（保存値のほうが正本）
            public bool hasScreenEffect = false;
            public ScreenEffectData screenEffect = new ScreenEffectData();
            // v0.23.0.0: Hシーンの光源（キャラライト）。保存時に実体から取る。
            // 持つ設定では、シーンPNG由来のキャラライトより保存値を優先する
            public bool hasCharaLight = false;
            public CharaLightData charaLight = new CharaLightData();
            // v0.35.0.0: 明るさ補正（パネルの「環境光」「ライト」の倍率）。持たない旧設定では今の倍率のまま。
            // 画面効果の環境光3色（screenEffect.env*）は、この倍率を掛けた後の色で入っている
            public bool hasBrightness = false;
            public float ambientScale = 1f, lightScale = 1f;
            // v0.37.0.0: 明るさ補正の「影」（影を落とすライトの影の強さの倍率、0〜1）。持たない設定では今の値のまま
            public bool hasShadowScale = false;
            public float shadowScale = 1f;
            public List<MapItemData> loadedMaps = new List<MapItemData>();
            // v0.28.0.0: 本編でエディタ（HS2 Studio Map Editor）を使っていじった、H シーンの元のマップの編集。
            // 中身はエディタの保存形式（MapEditFormat.ToData の辞書）そのもの。無ければ null（キーごと書かない）
            public int mapEditVersion = MapEditFormat.Version;
            public Dictionary<string, object> mapEdit;
        }

        /// <summary>
        /// Hシーンの光源パネル（電球）が動かすキャラライト（v0.23.0.0）。
        ///
        /// **値はライトの実体から取る。** パネルのスライダーは正本にならない。
        /// シーンPNGのキャラライトは実体へ直接書いていてスライダーを動かさないし、
        /// スタジオの強度はパネルの範囲（minIntensity〜maxIntensity）を超えることがある。
        /// 向きも Euler に戻すと表現が揺れるので、回転をそのまま持つ。
        /// </summary>
        public class CharaLightData
        {
            public Color color = Color.white;
            public float intensity = 1f;
            public Quaternion rotation = Quaternion.identity;   // objCharaLight の localRotation
            public bool shadow = true;
            public bool subLight = true;                        // サブライトのトグル
        }

        /// <summary>
        /// バニラの `ScreenEffect` が持つ設定一式（v0.21.0.0）。
        ///
        /// **項目はバニラの `ScreenEffect/○○Value` と一対一**にしてある。
        /// 復元は `load○○Value` へ書き戻して public の `SetEffectSetting()` を1回呼ぶだけ。
        /// バニラ自身の適用経路に乗るので、
        ///   BloomValue.clamp → ParameterOverride.overrideState
        ///   ColorGradingValue.blend → PostProcessVolume(color).weight
        /// といった癖を自前で再現しなくて済む。
        ///
        /// 取得は逆に実体から読む。**バニラのUIは `load○○Value` を書かず実体を直接いじる**ので、
        /// 保存時に `load○○Value` を読んでも編集内容が入っていない。
        /// </summary>
        [Serializable]
        public class ScreenEffectData
        {
            // Bloom
            public bool bloomEnable; public float bloomIntensity, bloomThreshold, bloomSoftKnee;
            public bool bloomClamp; public float bloomDiffusion; public Color bloomColor = Color.white;
            // AmbientOcclusion
            public bool aoEnable; public float aoIntensity, aoThickness; public Color aoColor = Color.black;
            // DepthOfField（レガシー画像効果）
            public bool dofEnable; public float dofFocalSize, dofAperture;
            // ColorGrading。kind はLUT番号、blend は (color) ボリュームの weight
            public int cgKind; public float cgBlend, cgSaturation, cgBrightness, cgContrast;
            /// <summary>
            /// ColorGrading の active。**-1=記録なし / 0=false / 1=true。**
            ///
            /// バニラの `ColorGradingValue` には enable 欄が無く、`SetEffectSetting()` は
            /// `colorGrading.active` を触らない。マップが active=1 で焼かれている前提の作り。
            /// [CMD] Blank Stage は全効果 active=false なので、ここを別に持たないと
            /// 復元しても色調整が効かない（2026-10-05 実測）。
            /// 記録が無い設定では**触らない**。勝手に消さないため。
            /// </summary>
            public int cgActive = -1;
            // Fog（レガシー＋RenderSettings）
            public bool fogEnable, fogExcludeFarPixels;
            public float fogHeight, fogHeightDensity, fogDensity; public Color fogColor = Color.gray;
            // SunShafts（レガシー）
            public bool sunShaftsEnable; public Color sunThreshold = Color.gray, sunColor = Color.white;
            public float sunMaxRadius, sunBlurRadius, sunIntensity;
            // 環境光3色。ApplySceneAmbient と同じ RenderSettings.ambient*Color
            public Color envSky = Color.gray, envEquator = Color.gray, envGround = Color.gray;
            // ReflectionProbe
            public bool rpEnable; public int rpKind; public float rpIntensity;
            // Vignette
            public bool vignetteEnable; public float vignetteIntensity;
            // 単独のbool 2つ
            public bool ssr, selfShadow;
        }

        [Serializable]
        public class MapItemData
        {
            // v0.9.0.0: "zipmod" | "scenePng"。空なら旧形式とみなし "zipmod" 扱い
            public string type;
            // --- どのMODか ---
            public string zipmodFileName;
            public string guid;
            public string modName;
            // --- そのMODをどこに置いたか ---
            public float posX;
            public float posY;
            public float posZ;
            public float rotationY;
            public float scale;
        }

        // ==================== Initialization ====================

        private void Awake()
        {
            Logger = base.Logger;
            MapEditorBridge.Log = Logger;   // v0.28.0.0
            Logger.LogInfo($"=== {PluginName} v{Version} Initializing ===");

            // Config folder setup
            // v0.29.0.0: 保存先を UserData\setting_CustomMap Director に移した（2026-12-14 作者）。
            // 前はプラグインのフォルダの下（HS2_Importer\HS2Importer_save）で、プラグインを入れ替えると一緒に消えるおそれがあった。
            // 同時にプラグインのフォルダと DLL の名前も旧称から HS2CustomMapDirector に変えた（未公開なので移行の処理は入れない。型名・名前空間 HS2_ImporterCore は
            // ほかのプラグインが型名で引くので据え置き）
            configFolderPath = Path.Combine(Path.Combine(Paths.GameRootPath, "UserData"), "setting_CustomMap Director");

            if (!Directory.Exists(configFolderPath))
            {
                Directory.CreateDirectory(configFolderPath);
                Logger.LogInfo($"[CONFIG] Created config folder: {configFolderPath}");
            }

            // Config
            // v0.40.0.0: 表示の言語（日本語 / English、既定は日本語。2026-12-30 作者）。**ほかの Bind より先に。**
            // 画面の名前と説明は UiText.Describe で訳す。cfg の見出しと項目名は変えない（変えると別の項目になり値が戻る）
            UiText.Init(Config, "General", msg => Logger.LogWarning(msg));
            EnablePlugin = Config.Bind("General", "Enable Plugin", true, Describe("プラグインを有効にする", "プラグイン機能の有効/無効"));
            // 既定は false。配布物でデバッグ用のボタンとログが初期状態から出ているのは締まりが悪い。
            // **既に生成済みの .cfg には効かない**（値が保存済みのため）。手で書き換えるか消すこと
            ShowDebugInfo = Config.Bind("Debug", "Show Debug Info", false, Describe("デバッグ情報を出す",
                "デバッグ情報の表示。Parse Test ボタンと、素材・マップ候補などの詳細ログが出る"));
            // v0.7.0.0: 公開用ビルドのため既定値は空欄にする。
            // ホットキーもパスも環境依存なので、開発機固有の値を配布物に埋め込まない。
            UIHotkey = Config.Bind("UI", "UI Hotkey", KeyboardShortcut.Empty,
                Describe("UI のホットキー", "UI表示切り替えのホットキー", null, new ConfigurationManagerAttributes { Order = 40 }));
            // v0.21.1.0: パネルは横 1260px 固定。狭い画面や高DPIで収まらないとき縮める。
            // 寸法を個別に計算し直すのではなく GUI.matrix を掛けるので、見た目の比率は崩れない
            UIScale = Config.Bind("UI", "UI 表示倍率", 1.0f,
                Describe("UI 表示倍率", "UIパネル全体の拡大縮小。パネルが画面に収まらないときに下げる",
                    new AcceptableValueRange<float>(0.5f, 1.5f),
                    new ConfigurationManagerAttributes { Order = 30 }));
            // v0.25.3.0〜v0.37.0.0 の「背景の透明度」（既定 30%）は v0.37.1.0 でやめ、PanelBackgroundTransparency（15%）に固定した
            DefaultZipmodFolder = Config.Bind("Paths", "Zipmod Folder", "", Describe("zipmod のフォルダ", "Zipmod(.zipmod)フォルダのパス"));
            SceneFolder = Config.Bind("Paths", "Scene PNG Folder", "", Describe("シーン PNG のフォルダ", "シーンファイル(.png)フォルダのパス"));
            LinkDHH = Config.Bind("Link", "DHH 連携", true, Describe("DHH 連携",
                "MapKey と同名の .dhs が DHH_Data にあれば DHH へ自動適用する。"
                + "MapKey は、Importer の設定を読み込んでいればその設定名、"
                + "読み込んでいなければバニラのマップ名。"
                + "同名の .dhs が無ければ DHH の既定 (GraphicSetting.dhs) へ戻す。"
                + "Importer を使わずバニラで遊んでいる間も効く。DHH が無い環境では何も起きない"));
            // v0.31.0.0: CMD の設定を保存したら、今の DHH の見た目も同じ名前の .dhs に書き出す（2026-12-18 作者）。
            // 以前は保存で名前が変わると、同名の .dhs が無いため DHH を既定へ戻してしまい、詰めた設定が消えていた
            SaveDhhWithConfig = Config.Bind("Link", "DHH の設定も一緒に保存", true, Describe("DHH の設定も一緒に保存",
                "CMD の設定を保存したとき、今の DHH の設定を同じ名前の .dhs として DHH_Data に保存する。"
                + "同名の .dhs が既にあれば上書きし、前のものは .dhs.bak に1世代だけ残す。"
                + "「DHH 連携」がオフのときは何もしない"));
            SpawnSceneLights = Config.Bind("Scene", "シーン内ライトを再現", true, Describe("シーン内ライトを再現",
                "シーンデータPNGに含まれるスタジオのライトをHシーン内に生成する。"
                + "バニラの9種 (no=0〜8) のみ対応。"
                + "MOD由来のライトはHシーン側にランタイムが無いため生成しない"));
            ApplySceneAmbientLight = Config.Bind("Scene", "シーンの環境光を再現", true, Describe("シーンの環境光を再現",
                "シーンデータPNGが記録しているスタジオの環境光 (Sky/Equator/Ground の3色) を "
                + "RenderSettings へ適用する。配置を初期化するかHシーンを抜けると元に戻す"));

            // スタジオと本編ではレンダラの条件が揃わないため、同じシーンでも明るさが食い違う。
            // 以前は「校正値」として全シーン共通にしていたが、v0.35.0.0 で CMD の設定ごとに保存・復元するようにした
            // （2026-12-22 作者「構成機能でも、保存できなかったら毎回弄る羽目になる。それでは仕様的に寸足らず」）。
            // cfg に残るのは「今の値」。パネルで動かすので Configuration Manager には出さない（画面に出ないので説明は訳さない）
            AmbientScale = Config.Bind("Scene", "環境光の倍率", 1.0f,
                new ConfigDescription("CMD のパネルの明るさ補正で動かす（ここには出さない）。"
                    + "シーンから読み込んだ環境光3色に掛ける倍率。CMD の設定ごとに保存され、読み込むとその値になる",
                    new AcceptableValueRange<float>(0.1f, 3f), new ConfigurationManagerAttributes { Browsable = false }));
            LightScale = Config.Bind("Scene", "ライト強度の倍率", 1.0f,
                new ConfigDescription("CMD のパネルの明るさ補正で動かす（ここには出さない）。"
                    + "シーンから生成したライトの intensity に掛ける倍率。バニラのキャラライトには影響しない。"
                    + "CMD の設定ごとに保存され、読み込むとその値になる",
                    new AcceptableValueRange<float>(0.1f, 3f), new ConfigurationManagerAttributes { Browsable = false }));
            ApplySceneColorGrade = Config.Bind("Scene", "シーンの色調整を再現", true, Describe("シーンの色調整を再現",
                "シーンデータPNGが記録している色調整 (彩度/明度/コントラスト) を本編の "
                + "ColorGrading へ適用し、バニラマップ用のLUTを外す。"
                + "DHH を有効にしている場合は DHH 側が優先される"));
            BindPadConfig();   // v0.30.0.0: 座標調整のパッドの感度（CmdPad.cs）
            BindBlankStageAdvConfig();   // v0.32.0.0: Blank Stage の冒頭の ADV を飛ばす（BlankStageAdv.cs）
            BindAdvCarryConfig();        // v0.33.0.0: Blank Stage の事後の ADV に配置を持ち越す（AdvCarryOver.cs）
            BindDhhLightPinConfig();     // v0.34.0.0: DHH ライトをワールドに固定する（DhhLightPin.cs）
            BindCorrectionToggleConfig(); // v0.36.0.0: ADV中は補正オフ・CMD補正（CorrectionToggles.cs）
            BindShadowScaleConfig();      // v0.37.0.0: 明るさ補正の「影」（ShadowStrength.cs）

            Logger.LogInfo($"Plugin Enabled: {EnablePlugin.Value}");
            Logger.LogInfo($"Debug Info: {ShowDebugInfo.Value}");
            Logger.LogInfo($"UI Hotkey: {UIHotkey.Value}");
            Logger.LogInfo($"Zipmod Folder: {DefaultZipmodFolder.Value}");
            Logger.LogInfo($"Config Folder: {configFolderPath}");

            // Harmony
            var harmony = new Harmony(GUID);
            harmony.PatchAll(typeof(HS2_ImporterCore));
            PatchLobbyStartForEvent24(harmony);   // v0.33.1.0: 初めての H（イベント 24）も Blank Stage では冒頭の ADV を飛ばす（BlankStageAdv.cs）

            Logger.LogInfo($"=== {PluginName} Loaded Successfully ===");
        }

        // ==================== Update ====================
        private void Update()
        {
            if (!EnablePlugin.Value) return;
            WatchDhhInit();   // v0.29.2.0
            PatchDhhLightPinOnce(); // v0.34.0.0: DHH ライトをワールドに固定する（DhhLightPin.cs）。DHH が読まれた後に当てるので Update で
            PatchDhhHdriFixOnce();  // v0.38.0.0: DHH の HDRI ボタンでファイラーが開かない件の回避（DhhHdriFix.cs）
            UpdateAdvCarry(); // v0.33.0.0: 事後の ADV で配置を当て直す・見張る（AdvCarryOver.cs）
            UpdateShadowStrength(); // v0.37.0.0: 影を落とすライトの影の強さに倍率を掛ける（ShadowStrength.cs）

            // HScene detection
            if (!isInHScene && FindObjectOfType<HScene>() != null)
            {
                isInHScene = true;
                OnHSceneStart();
            }
            else if (isInHScene && FindObjectOfType<HScene>() == null)
            {
                isInHScene = false;
                OnHSceneEnd();
            }

            // スライダー操作中にゲーム側のカメラが回らないようにする
            UpdateCameraSuppression();

            // MAPKEY と バニラ照明の実測を更新
            if (isInHScene && Time.realtimeSinceStartup - lastMapKeyProbe > 1f)
            {
                lastMapKeyProbe = Time.realtimeSinceStartup;

                string key = ResolveMapKey();
                if (key != currentMapKey)
                {
                    currentMapKey = key;
                    Logger.LogInfo($"[MAP] MapKey: {currentMapKey}");
                }

                // CMD専用マップならUIを自動で開く。**Hシーンごとに一度だけ。**
                // キーが取れていない間は判定を消費しない（取れた最初のtickで決める）
                if (!autoOpenChecked && IsResolvedMapKey(key))
                {
                    autoOpenChecked = true;
                    if (key == AutoOpenMapKey && !showUI)
                    {
                        showUI = true;
                        currentMode = UIMode.None;   // 全モード折りたたみ
                        RefreshListsOnShow();
                        Logger.LogInfo($"[UI] 自動表示: MapKey が '{AutoOpenMapKey}' のため");
                    }
                }

                // 解決済みのキーを渡す。中で前回値と比べるので毎tick呼んでよい
                RefreshDhhPreset("マップを検出", key);

                string stat = ProbeVanillaLights();
                if (stat != vanillaLightStat)
                {
                    vanillaLightStat = stat;
                    Logger.LogInfo($"[MAP] バニラ照明の実測: {stat}");
                    DumpLightInventory();
                }

                // v0.29.1.0: マップ mod が残した AudioListener を止める
                SuppressStrayAudioListeners();
            }

            // OnGUIから遅延させた破壊的操作。グループ同期より先に片付ける。
            if (pendingDeleteSelected) { pendingDeleteSelected = false; DeleteSelectedItems(); }
            if (pendingUndo) { pendingUndo = false; PerformUndo(); }
            if (pendingRedo) { pendingRedo = false; PerformRedo(); }
            if (pendingClearAll) { pendingClearAll = false; StartCoroutine(ClearAllItemsRoutine(pendingClearMapEdit)); pendingClearMapEdit = false; }

            // 複数選択の一時グループを同期する。OnGUIから触るとLayoutとRepaintで
            // 二重に走るため Update で行う。
            if (isInHScene && showUI && currentMode == UIMode.Transform) SyncGroupContainer();
            else DestroyGroupContainer();
            UpdatePadDrag();   // v0.30.0.0

            // UI toggle
            if (isInHScene && UIHotkey.Value.IsDown())
            {
                showUI = !showUI;
                Logger.LogInfo($"[UI] GUI toggled: {showUI}");

                if (showUI) RefreshListsOnShow();
            }
        }

        /// <summary>
        /// 表示した直後に一覧を揃える。Refresh を押さなくても使えるように。
        /// ホットキーからも自動表示からも通る。
        /// </summary>
        private void RefreshListsOnShow()
        {
            if (zipmodList.Count == 0) RefreshZipmodList();
            if (scenePngList.Count == 0) RefreshScenePngList();
            RefreshConfigList();
        }

        /// <summary>
        /// MapKey が実際に引けたか。ResolveMapKey は取れないとき
        /// プレースホルダを返すので、それを本物と取り違えないための判定。
        /// </summary>
        private static bool IsResolvedMapKey(string key)
        {
            return !string.IsNullOrEmpty(key) && key != "(不明)" && key != "(未取得)";
        }

        // ==================== HScene Events ====================
        private void OnHSceneStart()
        {
            Logger.LogInfo("=== HScene STARTED ===");
            EndCarry("Hシーン開始");   // v0.33.0.0: 持ち越しが残っていたら先に片付ける（普通は ADV を抜けるときに片付いている）

            ClearConfigName("Hシーン開始");
            currentMapKey = "(未取得)";
            lastMapKeyProbe = -99f;

            // 自動表示はHシーンごとに一度だけ。判定は MapKey が取れてから
            autoOpenChecked = false;

            // DHH はHシーン開始時に自分で初期化する。こちらが「適用済み」のままだと
            // 呼び直さず初期状態で取り残されるので、必ず忘れさせる
            lastDhhKey = null;

            Logger.LogInfo(UIHotkey.Value.MainKey == KeyCode.None
                ? "[HScene] UI表示のホットキーが未設定。プラグイン設定で割り当てること"
                : $"[HScene] UI表示: {UIHotkey.Value}");
        }

        private void OnHSceneEnd()
        {
            Logger.LogInfo("=== HScene ENDED ===");

            showUI = false;
            showZipmodDropdown = false;
            currentMode = UIMode.None;
            undoStack.Clear();
            redoStack.Clear();
            DestroyGroupContainer();
            // v0.33.0.0: 事後の ADV へ持ち越している間は片付けない（AdvCarryOver.cs）。設定名も DHH のキーも残す。
            // 片付けるのは ADV を抜けるとき（EndCarry）
            if (carryState == CarryState.None) UnloadAllItems();
            else Logger.LogInfo($"[CARRY] 配置は事後の ADV へ持ち越すので、ここでは片付けない（{loadedItems.Count} 件）");

            // サムネイルのTexture2Dは明示的に破棄しないと残り続ける
            ClearScenePngThumbnails();
            scenePngList.Clear();
            selectedScenePngIndex = -1;

            // v0.10.0.0: Config.GraphicData の Map / AmbientLight はゲーム全体の
            // グラフィック設定なので、切ったまま抜けると次のHシーンも暗いままになる。必ず戻す。
            SetVanillaMapVisible(true);
            SetVanillaAmbientLight(true);
            RestoreVanillaColorGrading("Hシーン終了");
            RestoreVanillaAmbient("Hシーン終了");
            RestoreVanillaCharaLight("Hシーン終了");
        }

        // ==================== GUI (v0.10.0.0 アコーディオン) ====================
        // 下端固定・幅1260のアコーディオン。モードは3つで、展開されるのは常に1つだけ。
        // 展開中のヘッダーを再度押すと全折りたたみになる。
        // 旧実装は600x500の左右分割で、スライダー幅が280しかなくマップを見ながらの
        // 微調整ができなかった。（v0.30.0.0 でスライダー自体をやめ、パッド操作にした。CmdPad.cs）

        private const float UIWidth = 1260f;

        private enum UIMode { None, Load, Transform, Settings }
        private UIMode currentMode = UIMode.None;

        /// <summary>
        /// このMapKeyでHシーンが始まったらUIを自動で開く（v0.21.0.0）。
        ///
        /// Blank Stage は CMD で構成を組むためだけの空マップなので、
        /// 入った直後に必ずUIを触ることになる。ホットキーは既定が未設定なので
        /// （配布物に開発機固有の値を埋めない方針）、自動で開くほうが筋がいい。
        ///
        /// **zipmod 側の表示名と一対一で対応している。**
        /// マップを改名したらここも直すこと。対応が切れても静かに効かなくなるだけで、
        /// エラーにはならない。
        /// </summary>
        private const string AutoOpenMapKey = "[CMD] Blank Stage";

        /// <summary>
        /// 自動表示の判定を済ませたか。**Hシーンごとに一度だけ**判定する。
        /// MapKey はHシーン開始直後には取れないので、開始時ではなく
        /// 「キーが実際に解決できた最初のtick」で判定する。
        /// </summary>
        private bool autoOpenChecked = false;

        // GUILayout.Window は渡した矩形のサイズを「最小」として扱う。内容に合わせて
        // 広がりはするが縮まないため、前フレームの矩形をそのまま渡し続けると
        // 一度 読み込みモードまで広がった高さが下限として居座る。
        // 毎フレーム高さ0で渡し直し、下端アンカーには前フレームの実測高さを使う。
        private float lastWindowHeight = 200f;

        // 現在のマップ名（MAPKEY）。毎フレーム引くほどのものではないので1秒ごとに更新する
        private string currentMapKey = "(未取得)";
        private float lastMapKeyProbe = -99f;

        // バニラ照明の「実測値」。フラグ(＝こちらの意図)ではなく、実際の GameObject の状態を数える。
        // Config.GraphicData を表示するだけだと「代入したか」しか分からず、
        // そのマップに環境光オブジェクトが何個あるのか・本当に消えたのかが見えない。
        private string vanillaLightStat = "";

        // ==================== v0.29.1.0 マップ側の AudioListener ====================
        // [Fouetty] Dark Matter のシーンには「Camera は無効・AudioListener は有効」の
        // Main Camera が残っている（キャラから数百m離れた位置）。聞き手が2つになり、
        // マップ側が採られると 3D の声が距離で減衰して聞こえない（2026/12/15 実機、M キーで
        // マップを隠すと鳴ることで判明）。
        //
        // **ゲーム本体の聞き手はカメラに付いていない。** Manager.Sound が専用の
        // AudioListener (_audioListener) を持ち、毎フレーム Camera.main の位置へ動かしている。
        // だから「カメラに付いているものを残す」では本体のほうを止めてしまう。
        // 残すのは Manager.Sound._audioListener と、有効なカメラに付いた聞き手（VR 等の自前カメラ）。
        // 止めるのはそれ以外で、同じ物体に有効なカメラが無いものだけ。enabled を切るだけで物体は消さない。
        // Hシーンが終わるとマップごと破棄されるので戻す処理は要らない。

        private readonly HashSet<int> mutedListenerIds = new HashSet<int>();
        private bool listenerWarned = false;

        private void SuppressStrayAudioListeners()
        {
            try
            {
                AudioListener own = null;
                Manager.Sound sound = FindObjectOfType<Manager.Sound>();
                if (sound != null)
                    own = Traverse.Create(sound).Field("_audioListener").GetValue<AudioListener>();

                if (own == null)
                {
                    if (!listenerWarned)
                    {
                        listenerWarned = true;
                        Logger.LogWarning("[AUDIO] ゲーム本体の AudioListener が取れない。聞き手の点検はしない");
                    }
                    return;
                }

                foreach (AudioListener l in FindObjectsOfType<AudioListener>())
                {
                    if (l == null || l == own || !l.enabled) continue;

                    Camera cam = l.GetComponent<Camera>();
                    if (cam != null && cam.enabled) continue;

                    l.enabled = false;

                    if (mutedListenerIds.Add(l.GetInstanceID()))
                    {
                        Transform t = l.transform;
                        string path = t.name;
                        while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }

                        Logger.LogInfo($"[AUDIO] マップ側の AudioListener を止めた: '{path}'"
                                       + $"（カメラ {(cam == null ? "なし" : "無効")}、位置 {l.transform.position}）");
                    }
                }
            }
            catch (Exception ex)
            {
                if (!listenerWarned)
                {
                    listenerWarned = true;
                    Logger.LogWarning($"[AUDIO] 聞き手の点検に失敗: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        private GUIStyle headerStyleCache;
        private GUIStyle leftLabelStyleCache;

        private GUIStyle HeaderStyle
        {
            get
            {
                if (headerStyleCache == null)
                {
                    headerStyleCache = new GUIStyle(GUI.skin.button);
                    headerStyleCache.alignment = TextAnchor.MiddleLeft;
                    headerStyleCache.padding = new RectOffset(10, 10, 4, 4);
                    headerStyleCache.fontSize = 13;
                }
                return headerStyleCache;
            }
        }

        private GUIStyle LeftLabelStyle
        {
            get
            {
                if (leftLabelStyleCache == null)
                {
                    leftLabelStyleCache = new GUIStyle(GUI.skin.label);
                    leftLabelStyleCache.alignment = TextAnchor.MiddleLeft;
                }
                return leftLabelStyleCache;
            }
        }

        /// <summary>
        /// UIの表示倍率。**0 や負数が入ると座標計算が壊れる**ので必ずここを通す。
        /// </summary>
        private static float UiScale()
        {
            float s = UIScale != null ? UIScale.Value : 1f;
            return s > 0.01f ? s : 1f;
        }

        /// <summary>
        /// GUI座標系での画面サイズ。**`GUI.matrix` を掛けている間は `Screen.*` をそのまま使えない。**
        /// 行列で s 倍しているので、GUI から見た画面は 1/s 倍の広さになる。
        /// 下端固定・センタリング・当たり判定は全部これを使う。
        /// </summary>
        private static Vector2 GuiScreenSize()
        {
            float s = UiScale();
            return new Vector2(Screen.width / s, Screen.height / s);
        }

        /// <summary>画面座標のマウス位置を GUI 座標へ直す。Yが反転し、さらに 1/s される</summary>
        private static Vector2 GuiMousePosition()
        {
            float s = UiScale();
            return new Vector2(Input.mousePosition.x / s, (Screen.height - Input.mousePosition.y) / s);
        }

        private void OnGUI()
        {
            HandlePadDragEvents();   // v0.30.0.0: 離したのを Update が取りこぼしたときの保険
            if (!isInHScene || !showUI) return;

            // v0.21.1.0: パネル全体を拡大縮小する。個々の寸法には触らない。
            // **終わったら必ず戻すこと。** 戻さないと他プラグインのIMGUIまで歪む。
            Matrix4x4 savedMatrix = GUI.matrix;
            float scale = UiScale();
            if (scale != 1f)
            {
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                                           new Vector3(scale, scale, 1f));
            }

            try
            {
                DrawPanels();
            }
            finally
            {
                GUI.matrix = savedMatrix;
            }
        }

        private void DrawPanels()
        {
            Vector2 screen = GuiScreenSize();

            // 下端固定。**矩形を決めるのは Layout パスだけ。**
            // OnGUIは1フレームに複数回（Layout → 各イベント → Repaint）呼ばれる。
            // その全てで矩形を書き換えていたため、クリックやドラッグでイベントパスが
            // 増えるたびに位置と高さが揺れてチラついていた。
            if (Event.current.type == EventType.Layout)
            {
                windowRect.width = UIWidth;
                windowRect.x = Mathf.Max(0f, (screen.x - UIWidth) * 0.5f);
                windowRect.y = Mathf.Max(0f, screen.y - lastWindowHeight - 8f);

                // GUILayout.Window は渡した矩形のサイズを「最小」として扱い、
                // 内容に合わせて広がりはするが縮まない。Layoutのたびに0へ戻す。
                windowRect.height = 0f;
            }

            // 背景の濃さは GUI.backgroundColor の α で（BeginPanelBackground を参照）
            BeginPanelBackground();
            Rect drawn = GUILayout.Window(12345, windowRect, DrawWindow, $"{PluginName} v{Version}");
            EndPanelBackground();

            // 実寸を控える。次フレームのy算出と、カメラ抑止の当たり判定に使う。
            // 高さ0のままだと windowRect.Contains() が常にfalseになり、
            // カメラ抑止が毎フレーム入り切りして画面が揺れる。
            if (drawn.height > 1f)
            {
                lastWindowHeight = drawn.height;
                windowRect.height = drawn.height;
            }

            if (showZipmodDropdown && currentMode == UIMode.Load)
            {
                BeginPanelBackground();
                zipmodDropdownRect = GUILayout.Window(12348, zipmodDropdownRect, DrawZipmodDropdown, "Select .zipmod");
                EndPanelBackground();
            }
        }

        // v0.21.3.0: 固定 200px だと「マップ非表示 ／ 環境光OFF」が入りきらず折り返していた。
        // **取りうる文字列をすべて実測して最大値で固定する。**
        // 可変幅にすると状態が変わるたび右隣の要素がずれるので、最大で固定するほうがよい。
        private static float vanillaStatusWidth = -1f;
        private static int vanillaStatusRevision = -1;   // v0.40.0.0: 言語を変えたら測り直す

        private static float VanillaStatusWidth()
        {
            if (vanillaStatusWidth > 0f && vanillaStatusRevision == UiText.Revision) return vanillaStatusWidth;
            vanillaStatusRevision = UiText.Revision;

            GUIStyle st = GUI.skin.label;
            float w = 0f;
            foreach (bool map in new[] { true, false })
                foreach (bool amb in new[] { true, false })
                    w = Mathf.Max(w, st.CalcSize(new GUIContent(VanillaStatusText(map, amb))).x);

            vanillaStatusWidth = Mathf.Max(200f, w + 6f);   // 余白ぶん
            return vanillaStatusWidth;
        }

        /// <summary>v0.40.0.0: 下の帯のバニラの状態。幅を測るのと描くのとで同じ文を使う</summary>
        private static string VanillaStatusText(bool mapShown, bool ambientOn)
        {
            return F("Vanilla: マップ{0} ／ 環境光{1}", mapShown ? L("表示") : L("非表示"), ambientOn ? "ON" : "OFF");
        }

        // v0.25.1.0: **背景は窓のスタイルが描くものに任せる。** 以前は窓の前に別途 DrawTexture で塗っていたが、
        // 塗る矩形の高さがイベントパスごとに 0 や古い値になり、操作中に背景が点滅していた（2026-10-17）。
        //
        // v0.26.2.0: **背景は Unity 標準の窓（GUI.skin.window）そのもの。** v0.25.3.0 の自前の黒い角丸の板は、
        // 真っ黒で境界が分からなかった（作者）。CD と同じダークグレーにそろえる。
        // 濃さは GUI.backgroundColor の α で薄める（スタイルの背景の絵に掛かる）。
        // GUI.backgroundColor は窓の中のボタン等にも掛かるので、窓の関数の先頭で元に戻す（PanelContentBackground）。
        private static Color panelSavedBackground = Color.white;

        private static void BeginPanelBackground()
        {
            int t = PanelBackgroundTransparency;
            panelSavedBackground = GUI.backgroundColor;
            Color c = panelSavedBackground;
            c.a *= 1f - t / 100f;
            GUI.backgroundColor = c;
        }

        private static void EndPanelBackground()
        {
            GUI.backgroundColor = panelSavedBackground;
        }

        /// <summary>窓の関数の先頭で呼ぶ。窓の背景用に薄めた GUI.backgroundColor を、中身のために戻す</summary>
        private static void PanelContentBackground()
        {
            GUI.backgroundColor = panelSavedBackground;
        }

        private void DrawWindow(int windowID)
        {
            PanelContentBackground();
            if (Event.current.type == EventType.Layout)
            {
                thumbnailsLoadedThisFrame = 0;

                // UNDOの区切り: hotControl が 非0 から 0 に戻った時点でドラッグ終了とみなす
                int hc = GUIUtility.hotControl;
                if (hc == 0 && lastHotControl != 0) undoPending = false;
                lastHotControl = hc;
            }

            if (DrawModeHeader(UIMode.Load, L("読み込み"))) DrawLoadMode();
            if (DrawModeHeader(UIMode.Transform, F("座標調整 ({0})", loadedItems.Count))) DrawTransformMode();
            if (DrawModeHeader(UIMode.Settings, L("設定"))) DrawSettingsMode();

            GUILayout.Space(2);
            GUILayout.BeginHorizontal(GUI.skin.box);
            // 意図（Config の値）と実測（GameObject の状態）を並べる。
            // 「切ったのに明るい」ときに、効いていないのか他所が照らしているのかが分かる。
            GUILayout.Label(VanillaStatusText(IsVanillaMapVisible(), IsVanillaAmbientLightOn()),
                            GUILayout.Width(VanillaStatusWidth()));
            GUILayout.Label($"[{vanillaLightStat}]", GUILayout.Width(170));
            // 表示するのは**実効MapKey** ― 設定を読み込んでいればその設定名。
            // DHH 側で .dhs を別名保存するときに一致させるべき名前がこれになる
            string keyForCopy = EffectiveMapKey(currentMapKey);
            bool keyUnknown = (keyForCopy == "(不明)" || keyForCopy == "(未取得)");
            GUILayout.Label("Map: " + (keyUnknown ? L(keyForCopy) : keyForCopy), GUILayout.Width(250));

            // 手で打ち直すと全角・半角や空白の食い違いで対応が切れるため、ボタンで渡す
            GUI.enabled = !keyUnknown;
            if (GUILayout.Button(L("コピー"), GUILayout.Width(62), GUILayout.Height(18)))
            {
                GUIUtility.systemCopyBuffer = keyForCopy;
                Logger.LogInfo($"[UI] MapKey をクリップボードへコピー: '{keyForCopy}'");
            }
            GUI.enabled = true;
            GUILayout.Label($"Loaded: {loadedItems.Count}", GUILayout.Width(110));
            GUILayout.Label($"Selected: {CountSelected()}", GUILayout.Width(120));

            // 重い処理の進行状況はここに集約する。モードを跨いでも見えるように。
            // 待ち無しのときも空文字で描いてコントロール数と幅を保つ。
            GUILayout.Label(BusyLabel(), GUILayout.Width(260));

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// モードのヘッダー。行全体がトグルボタンなので、ここには操作要素を置かない。
        /// 展開中のヘッダーを再度押すと全折りたたみになる。
        /// </summary>
        private bool DrawModeHeader(UIMode mode, string title)
        {
            bool open = (currentMode == mode);

            if (GUILayout.Button($"{(open ? "▼" : "▶")}  {title}", HeaderStyle, GUILayout.Height(26)))
            {
                currentMode = open ? UIMode.None : mode;
                showZipmodDropdown = false;
            }

            return (currentMode == mode);
        }

        /// <summary>
        /// 進行中の重い処理を1行で表す。空文字なら待ち無し。
        /// シーン取り込みもConfig復元も数秒かかるので、押したあと何も起きていないように
        /// 見えるのを防ぐ。**表示はフッターに集約**（モードを跨いでも見えるように）。
        /// </summary>
        private string BusyLabel()
        {
            if (importRunning || isConfigLoading) return L("読み込み処理中…");
            if (clearRunning) return L("初期化処理中…");
            if (probeRunning) return L("解析処理中…");
            return "";
        }

        private bool IsBusy()
        {
            return importRunning || isConfigLoading || clearRunning || probeRunning;
        }

        private int CountSelected()
        {
            int n = 0;
            for (int i = 0; i < loadedItems.Count; i++) if (loadedItems[i].selected) n++;
            return n;
        }

        // ==================== モード1: 読み込み ====================

        private void DrawLoadMode()
        {
            GUILayout.Space(4);

            List<ScenePngEntry> shown = string.IsNullOrEmpty(sceneFilterText)
                ? scenePngList
                : scenePngList.Where(e => e.fileName.ToLower().Contains(sceneFilterText.ToLower())).ToList();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Scene File (.png)", GUILayout.Width(120));
            GUILayout.Label("Filter:", GUILayout.Width(45));
            sceneFilterText = GUILayout.TextField(sceneFilterText, GUILayout.Width(220));
            if (GUILayout.Button("Clear", GUILayout.Width(60))) sceneFilterText = "";
            if (GUILayout.Button("Refresh", GUILayout.Width(80))) RefreshScenePngList();

            string sceneFolder = SceneFolder.Value;
            GUI.enabled = (!string.IsNullOrEmpty(sceneFolder) && Directory.Exists(sceneFolder));
            if (GUILayout.Button("Folder", GUILayout.Width(80))) OpenFolder(sceneFolder);
            GUI.enabled = true;

            GUILayout.FlexibleSpace();
            GUILayout.Label($"{shown.Count} / {scenePngList.Count}", GUILayout.Width(90));
            GUILayout.EndHorizontal();

            GUILayout.Space(4);

            // グリッドの高さは画面に合わせる。ゲーム最小の1280x720でも下端が切れないよう、
            // ヘッダー3本・フィルタ行・フッターぶんを引いた残りを充てる。
            // v0.11.0.0でzipmod行を右カラムへ移したぶん、1行ぶん広く取れる。
            // 1セルは 90(サムネ) + 16(ラベル) + 余白 ≒ 110px なので、720では約4.5行、
            // 1080以上なら6行ぶん見える。
            // v0.21.1.0: 倍率を掛けているので GUI 座標系の画面高で測る（素の Screen.height ではない）
            float gridHeight = Mathf.Clamp(GuiScreenSize().y - 185f, 200f, 760f);

            GUILayout.BeginHorizontal();

            // 左: サムネイルグリッド（160x90＝原寸の1/2。整数比なので他サイズより明確に見やすい）
            GUILayout.BeginVertical(GUILayout.Width(900));
            if (scenePngList.Count == 0)
            {
                GUILayout.Label(L("(シーンPNGが見つかりません)"));
                GUILayout.Label(L("BepInEx の設定で Scene PNG Folder を指定して Refresh してください。"));
                GUILayout.Space(gridHeight - 40f);
            }
            else
            {
                DrawScenePngGrid(shown, gridHeight);
            }
            GUILayout.EndVertical();

            GUILayout.Space(10);

            // 右: プレビュー（320x180 ＝ 原寸）と zipmod操作
            // ここに縦方向の FlexibleSpace を置いてはいけない。
            // 高さが内容で決まるウィンドウでは「伸びたい高さ」と「確定した高さ」が
            // 互いを参照する feedback になり、高さが2値の間で振動してチラつく。
            GUILayout.BeginVertical(GUILayout.Width(330));
            DrawScenePngPreview();
            DrawZipmodControls();
            DrawLoadedItemsList(gridHeight);
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// zipmod操作。右カラムのプレビュー下に縦積みする。
        /// シーンPNG取り込みの前提を検証するために先行実装した機能で、最終的な運用ではオマケ。
        /// 横1行を占有させず主動線から外す。
        /// </summary>
        private void DrawZipmodControls()
        {
            GUILayout.Space(10);
            GUILayout.Label("Studio Map (.zipmod)", GUI.skin.box, GUILayout.Width(320));

            string zipLabel = (selectedZipmodIndex >= 0 && selectedZipmodIndex < zipmodList.Count)
                ? zipmodList[selectedZipmodIndex]
                : L("(未選択)");

            if (zipLabel.Length > 34) zipLabel = zipLabel.Substring(0, 32) + "…";

            if (GUILayout.Button($"▼  {zipLabel}", GUILayout.Width(320), GUILayout.Height(24)))
            {
                if (zipmodList.Count == 0) RefreshZipmodList();
                showZipmodDropdown = !showZipmodDropdown;
            }

            GUILayout.BeginHorizontal(GUILayout.Width(320));
            if (GUILayout.Button("Refresh", GUILayout.Width(155), GUILayout.Height(24))) RefreshZipmodList();

            GUI.enabled = (selectedZipmodIndex >= 0);
            if (GUILayout.Button("Load", GUILayout.Width(155), GUILayout.Height(24)))
            {
                LoadSelectedZipmod();
                showZipmodDropdown = false;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 読み込み済みリスト。右カラムの zipmod 操作の下へ常設する。
        ///
        /// 選択状態は `it.selected` ＝ **座標調整モードの操作対象と同じもの**。
        /// 選択モデルを1本に保つため、このリスト専用の選択は持たせていない。
        ///
        /// 削除は必ず遅延実行する。`OnGUI` の最中に `loadedItems` を触ると
        /// IMGUI のレイアウトが壊れるため（既存の pendingDeleteSelected / pendingClearAll と同じ形）。
        /// </summary>
        private void DrawLoadedItemsList(float gridHeight)
        {
            GUILayout.Space(10);
            GUILayout.Label(F("読み込み済み  {0} 件", loadedItems.Count), GUI.skin.box, GUILayout.Width(320));

            bool busy = IsBusy();

            GUILayout.BeginHorizontal(GUILayout.Width(320));
            GUI.enabled = (loadedItems.Count > 0 && !busy);
            if (GUILayout.Button(L("全選択"), GUILayout.Width(155), GUILayout.Height(22)))
            {
                foreach (StudioMapItem it in loadedItems) it.selected = true;
            }
            if (GUILayout.Button(L("全解除"), GUILayout.Width(155), GUILayout.Height(22)))
            {
                foreach (StudioMapItem it in loadedItems) it.selected = false;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            // ビューポート高は「左のサムネイルグリッドと同じ高さに収まる残り」から決める。
            // **右カラムが gridHeight を超えるとウィンドウ全体が右に合わせて縦に伸び、
            //   左グリッドの下に空白が残る**（v0.19.0.0 で実際にそうなった）。
            // RightFixed はリスト以外の実測値 ― プレビュー180 ＋ 各ボタン行 ＋ 余白。
            // ここに縦の FlexibleSpace を置いてはいけない（高さが振動してチラつく。7.3参照）
            const float RightFixed = 460f;
            float listHeight = Mathf.Clamp(gridHeight - RightFixed, 60f, 400f);

            // 横スクロールバーは出さない。長い名前は行内で省略する。
            // 横に流れると選択操作がしづらくなるため
            loadedListScroll = GUILayout.BeginScrollView(loadedListScroll, false, false,
                GUIStyle.none, GUI.skin.verticalScrollbar, GUI.skin.box,
                GUILayout.Width(320), GUILayout.Height(listHeight));

            if (loadedItems.Count == 0)
            {
                GUILayout.Label("  " + L("(未読み込み)"));
            }
            else
            {
                foreach (StudioMapItem it in loadedItems)
                {
                    string kind = it.isScenePng ? "scene" : "zipmod";
                    string nm = it.zipmodFileName ?? "";
                    if (nm.Length > 24) nm = nm.Substring(0, 22) + "…";
                    it.selected = GUILayout.Toggle(it.selected, $"  [{kind}] {nm}");
                }
            }

            GUILayout.EndScrollView();

            // ---- 削除 ----
            // 全削除は主動線のすぐ横に出るうえ UNDO で戻せないので、ここだけ確認を挟む。
            // 選択削除は「選んでから押す」の2段階になっているため確認しない
            if (confirmClearAll)
            {
                GUILayout.BeginHorizontal(GUILayout.Width(320));
                GUILayout.Label(F("{0} 件すべて削除？", loadedItems.Count), GUILayout.Width(146));
                if (GUILayout.Button(L("削除する"), GUILayout.Width(84), GUILayout.Height(24)))
                {
                    pendingClearAll = true;
                    confirmClearAll = false;
                }
                if (GUILayout.Button(L("やめる"), GUILayout.Width(84), GUILayout.Height(24)))
                {
                    confirmClearAll = false;
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                int sel = CountSelected();

                GUILayout.BeginHorizontal(GUILayout.Width(320));
                GUI.enabled = (sel > 0 && !busy);
                if (GUILayout.Button(F("選択削除 ({0})", sel), GUILayout.Width(155), GUILayout.Height(24)))
                {
                    pendingDeleteSelected = true;
                }

                GUI.enabled = (loadedItems.Count > 0 && !busy);
                if (GUILayout.Button(L("全削除"), GUILayout.Width(155), GUILayout.Height(24)))
                {
                    confirmClearAll = true;
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
        }

        private void DrawScenePngGrid(List<ScenePngEntry> shown, float gridHeight)
        {
            const int thumbW = 160;
            const int thumbH = 90;
            const int perRow = 5;

            scenePngScroll = GUILayout.BeginScrollView(scenePngScroll, GUILayout.Height(gridHeight));

            for (int i = 0; i < shown.Count; i += perRow)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < perRow && i + c < shown.Count; c++)
                {
                    ScenePngEntry entry = shown[i + c];
                    Texture2D tex = GetOrLoadThumbnail(entry);

                    GUILayout.BeginVertical(GUILayout.Width(thumbW));

                    bool isSelected = (selectedScenePngIndex >= 0
                                       && selectedScenePngIndex < scenePngList.Count
                                       && scenePngList[selectedScenePngIndex] == entry);

                    GUI.color = isSelected ? Color.cyan : Color.white;

                    bool clicked = (tex != null)
                        ? GUILayout.Button(tex, GUILayout.Width(thumbW), GUILayout.Height(thumbH))
                        : GUILayout.Button(entry.loadFailed ? L("(失敗)") : L("(読込中…)"),
                                           GUILayout.Width(thumbW), GUILayout.Height(thumbH));

                    GUI.color = Color.white;

                    if (clicked) selectedScenePngIndex = scenePngList.IndexOf(entry);

                    // フィルタがあってもファイル名で探す場面があるのでラベルは残す
                    string shortName = entry.fileName.Length > 20
                        ? entry.fileName.Substring(0, 18) + "…"
                        : entry.fileName;
                    GUILayout.Label(shortName);

                    GUILayout.EndVertical();
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();
        }

        private void DrawScenePngPreview()
        {
            GUILayout.Label("Selected", GUI.skin.box);

            if (selectedScenePngIndex < 0 || selectedScenePngIndex >= scenePngList.Count)
            {
                GUILayout.Box(L("(サムネイルをクリックして選択)"), GUILayout.Width(320), GUILayout.Height(180));
                return;
            }

            ScenePngEntry sel = scenePngList[selectedScenePngIndex];

            // 原寸320x180。元画像がこの寸法なのでこれ以上拡大しても情報量は増えない
            Texture2D tex = GetOrLoadThumbnail(sel);
            if (tex != null) GUILayout.Box(tex, GUILayout.Width(320), GUILayout.Height(180));
            else GUILayout.Box(L("(プレビューなし)"), GUILayout.Width(320), GUILayout.Height(180));

            GUILayout.Label(sel.fileName);

            GUILayout.Space(4);

            bool busy = probeRunning || importRunning;
            GUI.enabled = !busy;

            if (GUILayout.Button(busy ? L("読み込み処理中…") : "Import Scene",
                                 GUILayout.Width(320), GUILayout.Height(30)))
            {
                RunSceneImport(sel.path);
            }

            // v0.25.0.0: 古い Map Controller のデータを変換して「_cmd」で書き出す。
            // 変換にはマップを読み込んだ状態が要るので、一度 Import したシーンにだけ出る
            SceneConversion conv;
            if (sceneConversions.TryGetValue(sel.path, out conv))
            {
                GUILayout.Space(4);
                if (conv.lost > 0)
                {
                    // v0.25.1.0: 欠けたまま書き出すと、古いデータを外したぶん編集が消える（v0.25.0.0 で発生）
                    GUILayout.Label(F("変換できないノードが {0} 件あるため書き出せない（ログの [MAPCONV] を参照）", conv.lost), GUILayout.Width(320));
                }
                else
                {
                    GUILayout.Label(F("古い Map Controller のデータ {0} 件を新しい形式に変換できる", conv.fromMapController), GUILayout.Width(320));
                    if (GUILayout.Button(L("変換して書き出す（_cmd）"), GUILayout.Width(320), GUILayout.Height(26)))
                        ExportConvertedScene(sel.path);
                }
            }

            if (ShowDebugInfo.Value)
            {
                if (GUILayout.Button("Parse Test (probe)", GUILayout.Width(320), GUILayout.Height(22)))
                {
                    RunScenePngProbe(sel.path);
                }
            }

            GUI.enabled = true;
        }

        // ==================== モード2: 座標調整 ====================
        // v0.30.0.0: パッド操作の画面に置き換えた。DrawTransformMode ほかは CmdPad.cs

        // ==================== モード3: 設定 ====================
        // 旧実装の浮遊ポップアップ2枚（DrawSaveDialog / DrawLoadDialog）を廃止して統合した。
        // 独立モードにすることで面積に余裕ができ、一覧・現在の構成・名前入力を同時に見せられる。

        private void DrawSettingsMode()
        {
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();

            // 左: 保存済み一覧
            GUILayout.BeginVertical(GUILayout.Width(520));
            GUILayout.BeginHorizontal();
            GUILayout.Label(L("保存済み設定"), GUILayout.Width(110));
            if (GUILayout.Button("Refresh", GUILayout.Width(80))) RefreshConfigList();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            configScrollPosition = GUILayout.BeginScrollView(configScrollPosition, GUILayout.Height(380));
            if (existingConfigs.Count == 0)
            {
                GUILayout.Label(L("(保存された設定がありません)"));
            }
            else
            {
                for (int i = 0; i < existingConfigs.Count; i++)
                {
                    string name = Path.GetFileNameWithoutExtension(existingConfigs[i]);
                    if (GUILayout.Toggle(i == selectedConfigIndex, "  " + name, GUI.skin.button))
                    {
                        if (selectedConfigIndex != i)
                        {
                            selectedConfigIndex = i;
                            configFileName = name;
                        }
                    }
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(16);

            // 右: 現在の構成と保存/読込/削除
            GUILayout.BeginVertical();

            GUILayout.BeginHorizontal();
            // v0.28.0.0: エディタでいじった元のマップの編集も、構成の一部として数を出す
            int mapEdits = MapEditorBridge.Count();
            GUILayout.Label(F("現在の構成: {0} 件", loadedItems.Count) + (mapEdits > 0 ? F("＋マップの編集 {0}", mapEdits) : ""), GUILayout.Width(150));

            // 読み込み状態の初期化はここに置く。座標調整モードの「選択削除」でも同じことは
            // できるが、あのモードは構成をいじる場所ではないので導線として筋が悪い。
            // v0.28.0.1: アイテムが無くても、元のマップの編集があれば初期化できる
            GUI.enabled = ((loadedItems.Count > 0 || mapEdits > 0) && !IsBusy());
            if (GUILayout.Button(L("配置状況を初期化"), GUILayout.Width(150), GUILayout.Height(22)))
            {
                pendingClearAll = true;
                pendingClearMapEdit = true;
            }
            GUI.enabled = true;

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            loadedItemsScroll = GUILayout.BeginScrollView(loadedItemsScroll, GUILayout.Height(250));
            if (loadedItems.Count == 0)
            {
                GUILayout.Label(L("(未読み込み)"));
            }
            else
            {
                for (int i = 0; i < loadedItems.Count; i++)
                {
                    StudioMapItem it = loadedItems[i];
                    GUILayout.Label($"{i + 1}. [{(it.isScenePng ? "scene" : "zipmod")}] {it.zipmodFileName}");
                }
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label(L("ファイル名"), GUILayout.Width(80));
            configFileName = GUILayout.TextField(configFileName, GUILayout.Width(300));
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();

            bool busy = IsBusy();

            GUI.enabled = ((loadedItems.Count > 0 || MapEditorBridge.Count() > 0) && !string.IsNullOrEmpty(configFileName) && !busy);
            if (GUILayout.Button(L("保存"), GUILayout.Width(110), GUILayout.Height(28)))
            {
                SaveConfig(configFileName);
                RefreshConfigList();
            }
            GUI.enabled = true;

            bool hasPick = (selectedConfigIndex >= 0 && selectedConfigIndex < existingConfigs.Count);

            GUI.enabled = (hasPick && !busy);
            if (GUILayout.Button(L("読込"), GUILayout.Width(110), GUILayout.Height(28)))
            {
                LoadConfig(Path.GetFileNameWithoutExtension(existingConfigs[selectedConfigIndex]));
            }
            if (GUILayout.Button(L("削除"), GUILayout.Width(110), GUILayout.Height(28)))
            {
                DeleteConfigFile(existingConfigs[selectedConfigIndex]);
            }
            GUI.enabled = true;

            GUILayout.Space(20);
            if (GUILayout.Button(L("設定フォルダを開く"), GUILayout.Width(180), GUILayout.Height(28)))
            {
                OpenFolder(configFolderPath);
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // 明るさ補正。スタジオと本編でレンダラの条件が揃わない分を後から寄せる。
            // v0.35.0.0 から設定ごとに保存・復元（ambientScale / lightScale。v0.37.0.0 で shadowScale も）。
            // v0.34.1.0: スライダーを縮め、右に「DHHライト軸線固定」ボタンを置く（2026-12-22 作者。DhhLightPin.cs）。
            // v0.36.0.0: 右側は縦に3つ。DHHライト軸線固定・ADV中は補正オフ・CMD補正（CorrectionToggles.cs）
            GUILayout.Space(10);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label(cmdCorrectionOn
                ? L("明るさ補正 ― スタジオでの見え方に寄せる。設定ごとに保存")
                : L("明るさ補正 ― CMD補正 OFF の間は ×1（値はそのまま保存される）"));
            DrawBrightnessRow(L("環境光"), AmbientScale);
            DrawBrightnessRow(L("ライト"), LightScale);
            DrawShadowRow();   // v0.37.0.0
            GUILayout.EndVertical();
            GUILayout.Space(16);
            GUILayout.BeginVertical();
            DrawLightingToggleButtons();
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 明るさ補正のスライダ1行。動かした時点で即反映する。
        /// </summary>
        private void DrawBrightnessRow(string label, ConfigEntry<float> entry)
        {
            if (entry == null) return;

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(60));

            float cur = entry.Value;
            float slid = GUILayout.HorizontalSlider(cur, 0.1f, 3f, GUILayout.Width(300));   // v0.34.1.0: 420 → 300（右に DHHライト軸線固定を置くため）
            GUILayout.Label($"×{slid:F2}", GUILayout.Width(56));

            if (GUILayout.Button("def", GUILayout.Width(44), GUILayout.Height(20))) slid = 1f;

            if (Math.Abs(slid - cur) > 0.001f)
            {
                entry.Value = slid;
                ApplyBrightnessScale();
            }

            GUILayout.EndHorizontal();   // v0.34.1.0: FlexibleSpace を外した（右のボタンが押し出されないように）
        }

        /// <summary>
        /// エクスプローラで開く。既定パスが "HoneySelect 2" とスペースを含むため
        /// 引数は必ずダブルクォートで囲む。
        /// </summary>
        private static void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                {
                    Logger.LogWarning($"[UI] フォルダが存在しない: {path}");
                    return;
                }
                System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[UI] フォルダを開けなかった: {ex.Message}");
            }
        }

        private void DeleteConfigFile(string fullPath)
        {
            try
            {
                File.Delete(fullPath);
                Logger.LogInfo($"[CONFIG] Deleted: {fullPath}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[CONFIG] 削除に失敗: {ex.Message}");
            }

            selectedConfigIndex = -1;
            RefreshConfigList();
        }

        /// <summary>
        /// サムネイルを遅延読み込みする。1フレームあたりの読み込み数を制限して
        /// 一覧を開いた瞬間のフレーム落ちを避ける。
        /// </summary>
        private Texture2D GetOrLoadThumbnail(ScenePngEntry entry)
        {
            if (entry.thumbnail != null) return entry.thumbnail;
            if (entry.loadFailed) return null;
            if (Event.current.type != EventType.Repaint) return null;
            if (thumbnailsLoadedThisFrame >= 2) return null;

            thumbnailsLoadedThisFrame++;

            try
            {
                byte[] png = ReadPngPortion(entry.path);
                if (png == null)
                {
                    entry.loadFailed = true;
                    return null;
                }

                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(png))
                {
                    entry.thumbnail = tex;
                    return tex;
                }

                UnityEngine.Object.Destroy(tex);
                entry.loadFailed = true;
            }
            catch (Exception ex)
            {
                entry.loadFailed = true;
                Logger.LogWarning($"[SCENE] サムネイル読み込み失敗 {entry.fileName}: {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// PNGのIENDチャンクまでを読み出す。シーンPNGは IEND の直後にシーンデータが
        /// 追記されており（最大28MB級）、ファイル全体を読むとメモリと時間を大量に浪費する。
        /// </summary>
        private static byte[] ReadPngPortion(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] head = new byte[8];
                if (fs.Read(head, 0, 8) != 8) return null;

                long pos = 8;
                byte[] chunkHead = new byte[8];

                while (pos + 8 <= fs.Length)
                {
                    fs.Position = pos;
                    if (fs.Read(chunkHead, 0, 8) != 8) break;

                    int len = (chunkHead[0] << 24) | (chunkHead[1] << 16) | (chunkHead[2] << 8) | chunkHead[3];
                    if (len < 0) return null;

                    string type = Encoding.ASCII.GetString(chunkHead, 4, 4);
                    pos += 12L + len;   // length(4) + type(4) + data(len) + crc(4)

                    if (type == "IEND") break;
                }

                if (pos > fs.Length) pos = fs.Length;

                byte[] png = new byte[pos];
                fs.Position = 0;
                int read = 0, n;
                while (read < pos && (n = fs.Read(png, read, (int)pos - read)) > 0) read += n;
                return png;
            }
        }

        // ==================== Phase 2 プローブ (v0.7.1.0) ====================
        // シーンPNGの解析に本体APIがそのまま使えるかを判定する診断。
        // 実装方針の分岐点は「Studio.Info がHシーンで初期化されているか」の一点。
        //   A: 初期化済み        → dicItemLoadInfo でアイテムを解決できる
        //   B: 未初期化だが可能  → Info のロード処理を自前で呼ぶ
        //   C: 不可              → Sideloaderデータ＋abdata/list/ から独自に解決表を構築
        // 何も生成せず、ログ出力のみ。既存機能には影響しない。

        private bool probeRunning = false;

        private void RunScenePngProbe(string pngPath)
        {
            if (probeRunning)
            {
                Logger.LogWarning("[PROBE2] 既に実行中");
                return;
            }
            StartCoroutine(ScenePngProbeRoutine(pngPath));
        }

        private IEnumerator ScenePngProbeRoutine(string pngPath)
        {
            probeRunning = true;

            Logger.LogInfo("========================================================");
            Logger.LogInfo($"[PROBE2] Studio PNG 解析プローブ: {Path.GetFileName(pngPath)}");
            Logger.LogInfo("========================================================");

            ProbeStudioInfo();

            // ① Studio.Info を用意する（Hシーンでは未初期化なので自前で立てる）
            bool infoReady = false;
            yield return StartCoroutine(EnsureStudioInfoRoutine(r => infoReady = r));

            // ② PNGを解析して ObjectInfo 群を取り出す
            List<Studio.ObjectInfo> roots = ProbeParseScenePng(pngPath);

            // ③ group/category/no から実アセットを解決する
            if (infoReady && roots.Count > 0)
            {
                ProbeResolveItems(roots);
            }
            else if (!infoReady)
            {
                Logger.LogWarning("[PROBE2] [3] Studio.Info が使えないため解決フェーズをスキップ");
            }

            Logger.LogInfo("[PROBE2] ===== プローブ終了 =====");
            probeRunning = false;
        }

        // ==================== Studio.Info の自前初期化 (v0.7.3.0) ====================
        // Hシーンでは Studio.Info が未初期化のため、アイテムID→アセットの解決表が無い。
        // Info.Awake() は15命令で他のStudioシングルトンに依存しないため、
        // コンポーネントを足すだけでシングルトンが立つ（ILで確認済み）。
        // リスト読み込みは唯一 public な LoadExcelDataCoroutine() を使う。
        // private な個別ローダーを叩くより、本体と同じ経路のほうが状態の整合性が保てる。

        private GameObject studioInfoHolder;
        private bool studioInfoLoading = false;

        private IEnumerator EnsureStudioInfoRoutine(Action<bool> onComplete)
        {
            // 判定は isLoadList ではなく dicItemLoadInfo の件数で行う。
            // isLoadList は全リスト読み込みの最後に立つフラグで、LoadItemColorData が
            // 例外で落ちると False のままになる。だがアイテム表はその手前で完成しており、
            // 解決に必要なものは揃っている。色情報は使わないため問題にしない。
            if (Singleton<Studio.Info>.IsInstance() && CountItemLoadInfo() > 0)
            {
                Logger.LogInfo($"[INFO] Studio.Info は既に利用可能（items={CountItemLoadInfo()}）");
                if (onComplete != null) onComplete(true);
                yield break;
            }

            if (studioInfoLoading)
            {
                Logger.LogWarning("[INFO] 既に読み込み中のため中止");
                if (onComplete != null) onComplete(false);
                yield break;
            }

            studioInfoLoading = true;

            Studio.Info info = null;
            try
            {
                if (Singleton<Studio.Info>.IsInstance())
                {
                    info = Singleton<Studio.Info>.Instance;
                    Logger.LogInfo("[INFO] 既存の Studio.Info インスタンスを再利用");
                }
                else
                {
                    studioInfoHolder = new GameObject("HS2Importer_StudioInfo");
                    info = studioInfoHolder.AddComponent<Studio.Info>();
                    Logger.LogInfo($"[INFO] Studio.Info を生成。IsInstance={Singleton<Studio.Info>.IsInstance()}");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[INFO] Studio.Info の生成に失敗 {ex.GetType().Name}: {ex.Message}");
            }

            if (info == null)
            {
                studioInfoLoading = false;
                if (onComplete != null) onComplete(false);
                yield break;
            }

            Logger.LogInfo("[INFO] LoadExcelDataCoroutine() 開始（Studio起動時と同じ全リスト読み込み。数秒かかる見込み）");
            float started = Time.realtimeSinceStartup;
            int startFrame = Time.frameCount;
            // v0.40.0.1: 計測は Show Debug Info のときだけ（Harmony で Studio.Info に計測を付けるので、普段は付けない）
            if (ShowDebugInfo.Value) ProfBegin();

            IEnumerator load = null;
            try
            {
                load = info.LoadExcelDataCoroutine();
            }
            catch (Exception ex)
            {
                Logger.LogError($"[INFO] コルーチン取得に失敗 {ex.GetType().Name}: {ex.Message}");
            }

            int nestedYields = 0, frameYields = 0;
            if (load != null)
            {
                // コルーチン内部の例外を捕まえるため、手動で MoveNext する。
                // StartCoroutine に任せると例外がUnity側に飲まれて原因が追えない。
                //
                // **v0.29.3.0: 入れ子のコルーチンもこちらで回す。** 本体は束（studio/info の
                // 1ファイル）ごとに ItemList・Anime・HAnime・Voice の4つを `yield return 子コルーチン`
                // で呼ぶ。これを Unity に渡すと、子が即座に終わっても境目ごとに1フレーム待たされる。
                // 子を自前で積んで回せば、待つのは本体が自分で 30ms を超えて譲ったときだけになる
                var stack = new Stack<IEnumerator>();
                stack.Push(load);
                while (stack.Count > 0)
                {
                    IEnumerator top = stack.Peek();
                    object current = null;
                    bool moved;
                    ProfEnter(ProfName(top));
                    try
                    {
                        moved = top.MoveNext();
                        if (moved) current = top.Current;
                    }
                    catch (Exception ex)
                    {
                        ProfExit();
                        Logger.LogError($"[INFO] リスト読み込み中に例外 {ex.GetType().Name}: {ex.Message}");
                        Logger.LogError($"[INFO]   stack: {ex.StackTrace}");
                        break;
                    }
                    ProfExit();

                    if (!moved) { stack.Pop(); continue; }
                    IEnumerator child = current as IEnumerator;
                    if (child != null) { stack.Push(child); nestedYields++; continue; }
                    frameYields++;
                    yield return current;
                }
            }
            float vanillaSec = Time.realtimeSinceStartup - started;
            int vanillaFrames = Time.frameCount - startFrame;
            ProfEnd(vanillaSec, vanillaFrames, frameYields, nestedYields);   // 注入の分は混ぜない

            // 本体のリスト読み込み後に、SideloaderのMODスタジオリストを注入する。
            // 本体パーサ（LoadItemGroupInfo/LoadItemCategoryInfo/LoadItemLoadInfo）を使うので
            // 解決表の形式はバニラ分と完全に同じになる。
            float injectStarted = Time.realtimeSinceStartup;
            int before = CountItemLoadInfo();
            InjectSideloaderStudioLists(info);
            int after = CountItemLoadInfo();
            Logger.LogInfo($"[INJECT] アイテム数 {before} → {after}  (+{after - before})");
            float injectSec = Time.realtimeSinceStartup - injectStarted;
            if (ShowDebugInfo.Value) Logger.LogInfo($"[PROF] MOD のスタジオリスト注入: {injectSec:F2}秒（1フレーム内）");

            float elapsed = Time.realtimeSinceStartup - started;
            studioInfoLoading = false;

            bool ready = false;
            try
            {
                var dic = Singleton<Studio.Info>.IsInstance()
                    ? Singleton<Studio.Info>.Instance.dicItemLoadInfo
                    : null;

                if (dic != null)
                {
                    int categories = 0, items = 0;
                    foreach (var g in dic)
                    {
                        if (g.Value == null) continue;
                        categories += g.Value.Count;
                        foreach (var c in g.Value)
                        {
                            if (c.Value != null) items += c.Value.Count;
                        }
                    }
                    Logger.LogInfo($"[INFO] 完了 {elapsed:F2}秒  " +
                                   $"dicItemLoadInfo: groups={dic.Count}, categories={categories}, items={items}");
                    ready = items > 0;

                    DumpLightLoadInfo();

                    // isLoadList が立っていなくても、アイテム表が埋まっていれば解決はできる
                    if (!Singleton<Studio.Info>.Instance.isLoadList)
                    {
                        Logger.LogWarning("[INFO] isLoadList=False（後段のリスト読み込みが中断）。" +
                                          "アイテム解決には影響しないため続行する");
                    }
                }
                else
                {
                    Logger.LogWarning($"[INFO] 完了 {elapsed:F2}秒  dicItemLoadInfo = NULL");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[INFO] 状態確認に失敗 {ex.GetType().Name}: {ex.Message}");
                ready = false;
            }

            if (onComplete != null) onComplete(ready);
        }

        // ==================== v0.29.3.0 全リスト読み込みの計測 ====================
        // 1件目のシーン読み込みが 22.5 秒かかった（2026-12-15）。その内訳を取るための計測。
        // Studio.Info の Load* / FindAllAssetName に一時的な Harmony パッチを当て、
        // コルーチンの1歩ごとの時間と合わせて**排他時間**（子の呼び出しを差し引いた時間）で集計する。
        // 読み込みが終わったらパッチは外す。内訳が取れて対策が決まったら、この節ごと消してよい
        private const string ProfHarmonyId = "com.isimodaman.hs2.custommapdirector.prof";
        private static Harmony profHarmony;
        private static System.Diagnostics.Stopwatch profSw;
        private static Dictionary<string, long> profTicks;
        private static Dictionary<string, int> profCalls;
        private static readonly List<string> profStackName = new List<string>();
        private static readonly List<long> profStackStart = new List<long>();
        private static readonly List<long> profStackChild = new List<long>();

        private static string ProfName(object o)
        {
            // コンパイラが作る型名 "<LoadItemLoadInfoCoroutine>d__123" から中身の名前を抜く
            string n = o.GetType().Name;
            int a = n.IndexOf('<'), z = n.IndexOf('>');
            return (a >= 0 && z > a) ? n.Substring(a + 1, z - a - 1) + "（1歩）" : n;
        }

        private static void ProfEnter(string name)
        {
            if (profTicks == null) return;
            profStackName.Add(name);
            profStackStart.Add(profSw.ElapsedTicks);
            profStackChild.Add(0);
        }

        private static void ProfExit()
        {
            if (profTicks == null || profStackName.Count == 0) return;
            int i = profStackName.Count - 1;
            long total = profSw.ElapsedTicks - profStackStart[i];
            long excl = total - profStackChild[i];
            string name = profStackName[i];
            long t; profTicks[name] = (profTicks.TryGetValue(name, out t) ? t : 0) + excl;
            int c; profCalls[name] = (profCalls.TryGetValue(name, out c) ? c : 0) + 1;
            profStackName.RemoveAt(i); profStackStart.RemoveAt(i); profStackChild.RemoveAt(i);
            if (i > 0) profStackChild[i - 1] += total;
        }

        private static void ProfPrefix(MethodBase __originalMethod) { ProfEnter(__originalMethod.Name); }
        private static Exception ProfFinalizer(Exception __exception) { ProfExit(); return __exception; }

        private static void ProfBegin()
        {
            profSw = System.Diagnostics.Stopwatch.StartNew();
            profTicks = new Dictionary<string, long>();
            profCalls = new Dictionary<string, int>();
            profStackName.Clear(); profStackStart.Clear(); profStackChild.Clear();

            int patched = 0;
            try
            {
                profHarmony = new Harmony(ProfHarmonyId);
                var pre = new HarmonyMethod(typeof(HS2_ImporterCore).GetMethod(nameof(ProfPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                var fin = new HarmonyMethod(typeof(HS2_ImporterCore).GetMethod(nameof(ProfFinalizer), BindingFlags.Static | BindingFlags.NonPublic));
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (MethodInfo m in typeof(Studio.Info).GetMethods(F))
                {
                    if (!(m.Name.StartsWith("Load") || m.Name == "FindAllAssetName")) continue;
                    if (m.IsAbstract || m.IsGenericMethodDefinition || m.GetMethodBody() == null) continue;
                    if (typeof(IEnumerator).IsAssignableFrom(m.ReturnType)) continue;   // コルーチンは1歩ごとに測る
                    try { profHarmony.Patch(m, prefix: pre, finalizer: fin); patched++; }
                    catch (Exception ex) { Logger.LogInfo($"[PROF] {m.Name} はパッチできない: {ex.Message}"); }
                }
            }
            catch (Exception ex) { Logger.LogWarning($"[PROF] 計測パッチに失敗（読み込み自体は続ける）: {ex.Message}"); }
            Logger.LogInfo($"[PROF] 計測開始: Studio.Info のメソッド {patched} 個に計測を付けた");
        }

        private static void ProfEnd(float wallSec, int frames, int frameYields, int nestedYields)
        {
            try { if (profHarmony != null) profHarmony.UnpatchSelf(); } catch { }
            profHarmony = null;
            if (profTicks == null) return;

            Dictionary<string, long> ticks = profTicks;
            Dictionary<string, int> calls = profCalls;
            profTicks = null;   // 以後の ProfEnter/Exit は素通り

            double freq = System.Diagnostics.Stopwatch.Frequency;
            double cpuSec = ticks.Values.Sum() / freq;
            Logger.LogInfo($"[PROF] 本体の全リスト読み込み: 実時間 {wallSec:F2}秒 / {frames} フレーム" +
                           $"（平均 {(frames > 0 ? wallSec * 1000f / frames : 0f):F1} ms/フレーム）");
            Logger.LogInfo($"[PROF]   読み込みの処理時間 {cpuSec:F2}秒、残り {Math.Max(0.0, wallSec - cpuSec):F2}秒は描画などの待ち。" +
                           $"本体が譲った回数 {frameYields}、入れ子のコルーチン {nestedYields} 個（v0.29.2.0 まではこの数だけ余計にフレームを待っていた）");
            Logger.LogInfo("[PROF]   内訳（処理時間の多い順、子の呼び出しを差し引いた時間）:");
            foreach (var kv in ticks.OrderByDescending(k => k.Value))
            {
                double ms = kv.Value * 1000.0 / freq;
                if (ms < 1.0) continue;
                Logger.LogInfo($"[PROF]     {ms,8:F0} ms  {calls[kv.Key],5} 回  {kv.Key}");
            }
        }

        /// <summary>
        /// Sideloader が抱えているMODのスタジオリストを Studio.Info へ注入する。
        ///
        /// 注入元は Lists.ExternalStudioDataList（81 containers / 441 files）。
        /// ExternalExcelData の方は map_* が94件入っているだけで、スタジオアイテムは含まれない。
        ///
        /// 本編では本体の Excel 読み込み経路（FindAllAssetName → LoadExcelData）が
        /// MODのCSVを拾わないため、MODアイテムが dicItemLoadInfo に現れない。
        /// （実測: group キーは 0-20 と 12345678 のみ ＝ バニラのみ）
        ///
        /// StudioListData.Entries から ExcelData を組み、本体のパーサへ渡す。
        /// パーサはいずれも private なのでリフレクション経由。
        /// 順序は ItemGroup → ItemCategory → ItemList（後段が前段の登録に依存し得るため）。
        /// </summary>
        private int InjectSideloaderStudioLists(Studio.Info info)
        {
            int injectedLists = 0;

            try
            {
                Type listsType = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    listsType = a.GetType("Sideloader.ListLoader.Lists", false);
                    if (listsType != null) break;
                }

                if (listsType == null)
                {
                    Logger.LogWarning("[INJECT] Sideloader.ListLoader.Lists が見つからない。MODアイテムは解決できない");
                    return 0;
                }

                PropertyInfo prop = listsType.GetProperty("ExternalStudioDataList",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop == null)
                {
                    Logger.LogWarning("[INJECT] ExternalStudioDataList プロパティが見つからない");
                    return 0;
                }

                var dict = prop.GetValue(null, null) as System.Collections.IDictionary;
                if (dict == null || dict.Count == 0)
                {
                    Logger.LogWarning("[INJECT] ExternalStudioDataList が空。MODのスタジオリストが未ロード");
                    return 0;
                }

                const BindingFlags IB = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo mGroup = typeof(Studio.Info).GetMethod("LoadItemGroupInfo", IB, null, new[] { typeof(ExcelData) }, null);
                MethodInfo mCategory = typeof(Studio.Info).GetMethod("LoadItemCategoryInfo", IB, null, new[] { typeof(ExcelData), typeof(int) }, null);
                MethodInfo mList = typeof(Studio.Info).GetMethod("LoadItemLoadInfo", IB, null, new[] { typeof(ExcelData) }, null);
                MethodInfo mMap = typeof(Studio.Info).GetMethod("LoadMapLoadInfo", IB, null, new[] { typeof(ExcelData) }, null);

                if (mList == null)
                {
                    Logger.LogWarning("[INJECT] LoadItemLoadInfo(ExcelData) が見つからない");
                    return 0;
                }

                // 全 StudioListData を (ファイル名, 実体) で集めてから、種別ごとに3パス処理する
                var all = new List<KeyValuePair<string, object>>();
                foreach (System.Collections.DictionaryEntry container in dict)
                {
                    var list = container.Value as System.Collections.IEnumerable;
                    if (list == null) continue;

                    foreach (object sld in list)
                    {
                        PropertyInfo pName = sld.GetType().GetProperty("FileNameWithoutExtension", IB);
                        string fileName = (pName != null) ? pName.GetValue(sld, null) as string : null;
                        if (!string.IsNullOrEmpty(fileName))
                            all.Add(new KeyValuePair<string, object>(fileName, sld));
                    }
                }

                string[] prefixes = { "ItemGroup_", "ItemCategory_", "ItemList_", "Map_" };
                int[] ok = new int[4];
                int[] ng = new int[4];
                string firstError = null;

                for (int pass = 0; pass < prefixes.Length; pass++)
                {
                    foreach (KeyValuePair<string, object> kv in all)
                    {
                        if (!kv.Key.StartsWith(prefixes[pass], StringComparison.OrdinalIgnoreCase)) continue;

                        ExcelData excel = BuildExcelData(kv.Value);
                        if (excel == null) { ng[pass]++; continue; }

                        try
                        {
                            if (pass == 0)
                            {
                                if (mGroup == null) continue;
                                mGroup.Invoke(info, new object[] { excel });
                            }
                            else if (pass == 1)
                            {
                                if (mCategory == null) continue;
                                int grp;
                                if (!TryParseGroupFromCategoryFile(kv.Key, out grp)) { ng[pass]++; continue; }
                                mCategory.Invoke(info, new object[] { excel, grp });
                            }
                            else if (pass == 2)
                            {
                                mList.Invoke(info, new object[] { excel });
                                injectedLists++;
                            }
                            else
                            {
                                // MOD由来のマップ（シーンのベースマップ解決に必要）
                                if (mMap == null) continue;
                                mMap.Invoke(info, new object[] { excel });
                            }
                            ok[pass]++;
                        }
                        catch (Exception ex)
                        {
                            Exception inner = (ex is TargetInvocationException && ex.InnerException != null)
                                ? ex.InnerException : ex;
                            ng[pass]++;
                            if (firstError == null)
                                firstError = $"{kv.Key}: {inner.GetType().Name}: {inner.Message}";
                        }
                    }
                }

                Logger.LogInfo($"[INJECT] ExternalStudioDataList: {dict.Count} containers / {all.Count} files");
                Logger.LogInfo($"[INJECT]   ItemGroup    ok={ok[0]} ng={ng[0]}");
                Logger.LogInfo($"[INJECT]   ItemCategory ok={ok[1]} ng={ng[1]}");
                Logger.LogInfo($"[INJECT]   ItemList     ok={ok[2]} ng={ng[2]}");
                Logger.LogInfo($"[INJECT]   Map          ok={ok[3]} ng={ng[3]}");

                if (firstError != null)
                    Logger.LogWarning($"[INJECT]   最初の失敗: {firstError}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[INJECT] 注入に失敗 {ex.GetType().Name}: {ex.Message}");
                Logger.LogError($"[INJECT]   stack: {ex.StackTrace}");
            }

            return injectedLists;
        }

        /// <summary>
        /// StudioListData.Entries（List&lt;List&lt;string&gt;&gt;）から ExcelData を組む。
        /// Sideloader の AddExcelDataCSV と同じ作り方（Param.list に行をそのまま入れる）。
        /// </summary>
        private static ExcelData BuildExcelData(object studioListData)
        {
            try
            {
                PropertyInfo pEntries = studioListData.GetType().GetProperty("Entries",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var rows = (pEntries != null) ? pEntries.GetValue(studioListData, null) as System.Collections.IEnumerable : null;
                if (rows == null) return null;

                ExcelData excel = ScriptableObject.CreateInstance<ExcelData>();
                var parms = new List<ExcelData.Param>();

                foreach (object row in rows)
                {
                    List<string> cells = row as List<string>;
                    if (cells == null) continue;

                    ExcelData.Param p = new ExcelData.Param();
                    p.list = cells;
                    parms.Add(p);
                }

                excel.list = parms;
                return excel;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// ItemCategory_&lt;category&gt;_&lt;group&gt; からグループ番号を取り出す。
        /// 実データで確認した並び:
        ///   ItemCategory_02_9708  ↔ ItemList_00_9708_02
        ///   ItemCategory_61_6968  ↔ ItemList_00_6968_61
        ///   ItemCategory_10_11222 ↔ ItemList_01_11222_10
        /// いずれも2番目のトークンがグループ。取れない場合は1番目を予備で試す。
        /// </summary>
        private static bool TryParseGroupFromCategoryFile(string fileName, out int group)
        {
            group = 0;
            string[] parts = fileName.Split('_');
            if (parts.Length >= 3 && int.TryParse(parts[2], out group)) return true;
            if (parts.Length >= 2 && int.TryParse(parts[1], out group)) return true;
            return false;
        }

        /// <summary>
        /// Sideloader の ExternalStudioDataList（manifest別のStudioListData）をダンプする。
        /// ExternalExcelData と件数が違う（81 manifests vs 47 bundles）ため、
        /// どちらを注入元にすべきかを判断する材料にする。
        /// </summary>
        private void DumpExternalStudioDataList()
        {
            try
            {
                Type listsType = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    listsType = a.GetType("Sideloader.ListLoader.Lists", false);
                    if (listsType != null) break;
                }
                if (listsType == null) return;

                PropertyInfo prop = listsType.GetProperty("ExternalStudioDataList",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop == null) return;

                var dict = prop.GetValue(null, null) as System.Collections.IDictionary;
                if (dict == null) return;

                var hist = new Dictionary<string, int>();
                int entries = 0;
                var itemSamples = new List<string>();

                foreach (System.Collections.DictionaryEntry manifest in dict)
                {
                    var list = manifest.Value as System.Collections.IEnumerable;
                    if (list == null) continue;

                    foreach (object sld in list)
                    {
                        entries++;
                        Type t = sld.GetType();

                        PropertyInfo pName = t.GetProperty("FileNameWithoutExtension",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        string fileName = (pName != null) ? pName.GetValue(sld, null) as string : null;

                        string key = FileNamePrefix(fileName);
                        hist[key] = hist.ContainsKey(key) ? hist[key] + 1 : 1;

                        // Item 系は実物を数件見たい
                        if (!string.IsNullOrEmpty(fileName)
                            && fileName.StartsWith("Item", StringComparison.OrdinalIgnoreCase)
                            && itemSamples.Count < 10)
                        {
                            PropertyInfo pBundle = t.GetProperty("AssetBundleName",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            PropertyInfo pEnt = t.GetProperty("Entries",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            object bundleName = (pBundle != null) ? pBundle.GetValue(sld, null) : null;
                            var rows = (pEnt != null) ? pEnt.GetValue(sld, null) as System.Collections.ICollection : null;

                            itemSamples.Add($"manifest='{manifest.Key}' bundle='{bundleName}' " +
                                            $"file='{fileName}' rows={(rows != null ? rows.Count : -1)}");
                        }
                    }
                }

                LogHistogram("ExternalStudioDataList", dict.Count, entries, hist);

                if (itemSamples.Count > 0)
                {
                    Logger.LogWarning("[INJECT]   Item系サンプル:");
                    foreach (string s in itemSamples) Logger.LogWarning($"[INJECT]     {s}");
                }
                else
                {
                    Logger.LogWarning("[INJECT]   ★ Item系のスタジオリストが1件も無い " +
                                      "（＝スタジオアイテムMODが未導入か、該当MODが削除されている可能性）");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[INJECT] ExternalStudioDataList ダンプに失敗 {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// StudioResolveInfo と dicItemLoadInfo の対応関係を実データで突き合わせる。
        ///
        /// (Group, Category, Slot) をキーにしたら重複が大量に出た（2803件→995キー）ため、
        /// この3点が想定した意味を持っていない可能性が高い。
        /// 「実際にテーブルに入っている LocalSlot」から逆引きして、
        /// StudioResolveInfo 側の Group/Category/Slot が何を指すのかを確定させる。
        /// </summary>
        private void ProbeStudioResolveMapping()
        {
            try
            {
                Type uarType = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    uarType = a.GetType("Sideloader.AutoResolver.UniversalAutoResolver", false);
                    if (uarType != null) break;
                }
                if (uarType == null) return;

                FieldInfo fld = uarType.GetField("LoadedStudioResolutionInfo", BindingFlags.Public | BindingFlags.Static);
                var rawList = (fld != null) ? fld.GetValue(null) as System.Collections.IEnumerable : null;
                if (rawList == null) { Logger.LogWarning("[MAP] LoadedStudioResolutionInfo が取得できない"); return; }

                // 一度だけ素の配列に展開する（リフレクションの繰り返しを避ける）
                var rows = new List<int[]>();      // group, category, slot, localSlot
                var guids = new List<string>();
                PropertyInfo pG = null, pC = null, pS = null, pL = null, pGuid = null;

                foreach (object sri in rawList)
                {
                    if (pG == null)
                    {
                        Type t = sri.GetType();
                        pG = t.GetProperty("Group"); pC = t.GetProperty("Category");
                        pS = t.GetProperty("Slot"); pL = t.GetProperty("LocalSlot");
                        pGuid = t.GetProperty("GUID");
                        if (pG == null || pC == null || pS == null || pL == null) return;
                    }
                    rows.Add(new[] {
                        (int)pG.GetValue(sri, null), (int)pC.GetValue(sri, null),
                        (int)pS.GetValue(sri, null), (int)pL.GetValue(sri, null) });
                    guids.Add((pGuid != null) ? pGuid.GetValue(sri, null) as string : null);
                }

                Logger.LogInfo($"[MAP] StudioResolveInfo 総数 = {rows.Count}");

                var dic = Singleton<Studio.Info>.Instance.dicItemLoadInfo;

                foreach (Studio.OIItemInfo mi in missingItems)
                {
                    Logger.LogWarning($"[MAP] --- 未解決 {mi.group}/{mi.category}/{mi.no} ---");

                    // ① Slot が一致するものを探す（Group/Category は問わない）
                    int shown = 0;
                    for (int i = 0; i < rows.Count && shown < 8; i++)
                    {
                        if (rows[i][2] != mi.no) continue;
                        Logger.LogWarning($"[MAP]   Slot一致: Group={rows[i][0]} Category={rows[i][1]} " +
                                          $"Slot={rows[i][2]} LocalSlot={rows[i][3]} GUID='{guids[i]}'");
                        shown++;
                    }
                    if (shown == 0) Logger.LogWarning($"[MAP]   Slot={mi.no} に一致する StudioResolveInfo が無い");

                    // ② テーブルに実在するキー(LocalSlot)から逆引きして、対応の形を見る
                    Dictionary<int, Dictionary<int, Studio.Info.ItemLoadInfo>> byCat;
                    Dictionary<int, Studio.Info.ItemLoadInfo> byNo;
                    if (dic != null && dic.TryGetValue(mi.group, out byCat) && byCat != null
                        && byCat.TryGetValue(mi.category, out byNo) && byNo != null)
                    {
                        int done = 0;
                        foreach (int key in byNo.Keys)
                        {
                            if (done >= 5) break;
                            bool found = false;
                            for (int i = 0; i < rows.Count; i++)
                            {
                                if (rows[i][3] != key) continue;
                                Studio.Info.ItemLoadInfo info2 = byNo[key];
                                Logger.LogWarning($"[MAP]   実キー LocalSlot={key} ← Group={rows[i][0]} " +
                                                  $"Category={rows[i][1]} Slot={rows[i][2]} GUID='{guids[i]}'  " +
                                                  $"name='{info2.name}' manifest='{info2.manifest}'");
                                found = true;
                                break;
                            }
                            if (!found)
                                Logger.LogWarning($"[MAP]   実キー LocalSlot={key} に対応する StudioResolveInfo が無い");
                            done++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[MAP] 失敗 {ex.GetType().Name}: {ex.Message}");
                Logger.LogError($"[MAP]   stack: {ex.StackTrace}");
            }
        }

        /// <summary>ファイル名の先頭トークン（最初の '_' まで）。集計のキーに使う。</summary>
        private static string FileNamePrefix(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return "(empty)";
            int i = fileName.IndexOf('_');
            return (i > 0) ? fileName.Substring(0, i) + "_*" : fileName;
        }

        private void LogHistogram(string label, int containers, int files, Dictionary<string, int> hist)
        {
            Logger.LogWarning($"[INJECT] {label}: {containers} containers / {files} files  " +
                              $"— ファイル名プレフィックス内訳 ({hist.Count}種):");

            foreach (var kv in hist.OrderByDescending(k => k.Value))
            {
                Logger.LogWarning($"[INJECT]     {kv.Value,5} × {kv.Key}");
            }
        }

        /// <summary>dicItemLoadInfo に登録されているアイテム総数。0 なら解決不能。</summary>
        private int CountItemLoadInfo()
        {
            try
            {
                if (!Singleton<Studio.Info>.IsInstance()) return 0;

                var dic = Singleton<Studio.Info>.Instance.dicItemLoadInfo;
                if (dic == null) return 0;

                int items = 0;
                foreach (var g in dic)
                {
                    if (g.Value == null) continue;
                    foreach (var c in g.Value)
                    {
                        if (c.Value != null) items += c.Value.Count;
                    }
                }
                return items;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>① Studio.Info（アイテムID→アセット解決表）がHシーンで使えるか</summary>
        private void ProbeStudioInfo()
        {
            try
            {
                bool hasInstance = Singleton<Studio.Info>.IsInstance();
                Logger.LogInfo($"[PROBE2] [1] Singleton<Studio.Info>.IsInstance() = {hasInstance}");

                if (!hasInstance)
                {
                    Logger.LogWarning("[PROBE2] [1] → Studio.Info はHシーンで未初期化。方針B/Cの検討が必要");
                    return;
                }

                Studio.Info info = Singleton<Studio.Info>.Instance;
                Logger.LogInfo($"[PROBE2] [1]   isLoadList = {info.isLoadList}");

                var dic = info.dicItemLoadInfo;
                if (dic == null)
                {
                    Logger.LogWarning("[PROBE2] [1]   dicItemLoadInfo = NULL");
                    return;
                }

                int categories = 0;
                int items = 0;
                foreach (var g in dic)
                {
                    if (g.Value == null) continue;
                    categories += g.Value.Count;
                    foreach (var c in g.Value)
                    {
                        if (c.Value != null) items += c.Value.Count;
                    }
                }

                Logger.LogInfo($"[PROBE2] [1]   dicItemLoadInfo: groups={dic.Count}, categories={categories}, items={items}");
                Logger.LogInfo(items > 0
                    ? "[PROBE2] [1] → 方針A が成立。本体の解決表がそのまま使える"
                    : "[PROBE2] [1] → インスタンスはあるがリストが空。方針B（自前でロード）を検討");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[PROBE2] [1] 失敗 {ex.GetType().Name}: {ex.Message}");
                Logger.LogWarning("[PROBE2] [1] → Studio系の型がHシーンで扱えない可能性。方針C");
            }
        }

        /// <summary>
        /// ② シーンPNGを解析して ObjectInfo 群を取り出す。
        ///
        /// Studio.SceneInfo は使わない。そのコンストラクタが
        ///   mapInfo.ca.onChangePos += Singleton&lt;MapCtrl&gt;.Instance.Reflect
        /// を組み立てており、Hシーンでは MapCtrl が null のため
        /// ArgumentException で必ず落ちる（IL 0x00E3 で確認済み）。
        ///
        /// 代わりに SceneInfo.Import(string) / Import(BinaryReader, Version) の
        /// 処理内容をそのまま写経する。各 OI*Info は自分で Load() できるため、
        /// SceneInfo 本体は不要。
        /// </summary>
        private List<Studio.ObjectInfo> ProbeParseScenePng(string pngPath)
        {
            lastParsedPngPath = pngPath;
            List<Studio.ObjectInfo> roots = new List<Studio.ObjectInfo>();
            Version version = null;
            int declaredCount = -1;
            int parsed = 0;

            try
            {
                // v0.28.3.0: ファイルを先にメモリへ読み、MemoryStream で解析する（2026-11-15 作者 報告:
                // キャラを置いたシーンを読むとマップが出ず、オブジェクトも途中から消える）。
                // BrowserFolders の本編用パッチ NestedFilenamesMainGamePatch.ChaFileLoadHook は
                // ChaFile.LoadFile の prefix で、BaseStream が FileStream のとき
                // chaFileFullPathMap[charaFileName] = fs.Name とする。シーンの中のキャラは
                // BinaryReader から直接読むので charaFileName が null で ArgumentNullException になり、
                // LoadFile 本体は1バイトも読まずに終わる（IllusionFixes が例外を握りつぶして false を返す）。
                // 読み位置がカードの先頭に残るので、続く VoiceCtrl.Load がずれた所を読んで
                // EndOfStreamException になり、以降のオブジェクトとマップ情報が読めなくなっていた。
                // この prefix は FileStream でなければ何もしないので、MemoryStream なら素通りする。
                // FileShare.ReadWrite は本体の Import(string) と同じ指定
                byte[] sceneBytes;
                using (FileStream fs = new FileStream(pngPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    sceneBytes = new byte[fs.Length];
                    int read = 0;
                    while (read < sceneBytes.Length)
                    {
                        int n = fs.Read(sceneBytes, read, sceneBytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                }

                using (MemoryStream ms = new MemoryStream(sceneBytes, false))
                using (BinaryReader reader = new BinaryReader(ms))
                {
                    long pngSize = PngFile.SkipPng(reader);
                    version = new Version(reader.ReadString());
                    declaredCount = reader.ReadInt32();

                    Logger.LogInfo($"[PROBE2] [2] pngSize={pngSize}  version={version}  objectCount={declaredCount}");

                    // 本体は Studio.Studio.GetNewIndex() で採番するが、Hシーンでは
                    // Singleton<Studio.Studio> が無く -1 を返し続けてキーが全衝突する。
                    // そのため自前で採番する。
                    int nextKey = 1;

                    // v0.24.0.0: ファイルに書かれたキーを拾う（エディタの編集のアイテムの照合に使う）
                    fileKeyOf.Clear();
                    captureObjectKeys = true;

                    for (int i = 0; i < declaredCount; i++)
                    {
                        int oldKey = reader.ReadInt32();
                        int kind = reader.ReadInt32();

                        Studio.ObjectInfo info = CreateSceneObjectInfo(kind, nextKey++);
                        if (info == null)
                        {
                            // 未知のkindは読み飛ばせない（サイズが判らずストリームがずれる）
                            Logger.LogError($"[PROBE2] [2] 未知の kind={kind} （index={i}, oldKey={oldKey}）のため中断");
                            break;
                        }

                        info.Load(reader, version, true, true);
                        roots.Add(info);
                        parsed++;
                    }
                    captureObjectKeys = false;

                    // オブジェクトループの直後にベースマップ情報が続く。
                    // SceneInfo.Load(String, Version&) の読み取り順から確認したもの:
                    //   ReadInt32() → mapInfo.no / ChangeAmount.Load() → mapInfo.ca
                    // Studio の「インポート」はマップを持ち込まない仕様のため
                    // Import(BinaryReader,Version) にはこの部分が無く、Load 側にのみ存在する。
                    lastMapNo = -1;
                    lastMapCa = null;
                    lastSceneAmbientValid = false;
                    lastSceneCgValid = false;
                    // v0.23.0.0: キャラライトも。読めなかったPNGで前のPNGの値が残らないように
                    lastSceneCharaLightValid = false;

                    if (parsed == declaredCount)
                    {
                        try
                        {
                            lastMapNo = reader.ReadInt32();
                            Studio.ChangeAmount ca = new Studio.ChangeAmount();
                            ca.Load(reader);
                            lastMapCa = ca;
                            Logger.LogInfo($"[PROBE2] [2]   mapInfo: no={lastMapNo} pos={ca.pos} rot={ca.rot} scale={ca.scale}");
                        }
                        catch (Exception ex)
                        {
                            Logger.LogWarning($"[PROBE2] [2]   マップ情報の読み取りに失敗: {ex.Message}");
                            lastMapNo = -1;
                            lastMapCa = null;
                        }

                        // マップ情報まで読めていれば、その先の画面効果へ進める
                        if (lastMapCa != null) TryReadSceneScreenEffect(reader, version);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[PROBE2] [2] 解析中に失敗（{parsed}/{declaredCount} 件目まで成功）");
                Logger.LogError($"[PROBE2] [2]   {ex.GetType().Name}: {ex.Message}");
                if (ex.InnerException != null)
                    Logger.LogError($"[PROBE2] [2]   inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
                Logger.LogError($"[PROBE2] [2]   stack: {ex.StackTrace}");
            }

            if (roots.Count == 0)
            {
                // マップだけのシーンはここに来る。マップが読めていれば異常ではない
                if (lastMapCa != null)
                    Logger.LogInfo($"[PROBE2] [2] オブジェクト0件。マップのみのシーン (mapInfo.no={lastMapNo})");
                else
                    Logger.LogWarning("[PROBE2] [2] オブジェクトもマップも取得できなかった");
                return roots;
            }

            // 種別内訳（子も含めて数える）
            int nItem = 0, nChar = 0, nLight = 0, nFolder = 0, nOther = 0;
            CountObjects(roots, ref nItem, ref nChar, ref nLight, ref nFolder, ref nOther);
            Logger.LogInfo($"[PROBE2] [2]   roots={roots.Count}  (全階層: Item={nItem}, Char={nChar}, " +
                           $"Light={nLight}, Folder={nFolder}, Other={nOther})");

            int dumped = 0;
            foreach (Studio.ObjectInfo o in roots)
            {
                if (dumped >= 12) break;
                DumpObjectInfo(o, 0, ref dumped);
            }

            if (parsed == declaredCount)
                Logger.LogInfo($"[PROBE2] [2] → 解析成功。{parsed}/{declaredCount} 件を全て読み取れた");
            else
                Logger.LogWarning($"[PROBE2] [2] → 部分的に成功。{parsed}/{declaredCount} 件");

            return roots;
        }

        // ==================== アセット解決 (v0.7.3.0) ====================
        // OIItemInfo.group/category/no → Info.dicItemLoadInfo[g][c][n] → ItemLoadInfo
        //   ItemLoadInfo : LoadCommonInfo : FileInfo
        //     FileInfo       manifest(zipmodのGUID) / bundlePath / fileName
        //     LoadCommonInfo name(表示名)
        // manifest が入っているため、MOD由来アイテムも同じ表で解決できる見込み。

        private readonly List<Studio.OIItemInfo> missingItems = new List<Studio.OIItemInfo>();

        // Slot → [(LocalSlot, GUID)]。Sideloader の解決情報から1回だけ構築する。
        //
        // StudioResolveInfo の Group / Category は常に 0 で未使用のため、
        // 同一性は (GUID, Slot) で決まる。GUID はシーン側から取れないので、
        // Slot で候補を集めておき、実際に dicItemLoadInfo[group][category] に
        // 存在する LocalSlot を採用することで一意に絞る。
        private Dictionary<int, List<KeyValuePair<int, string>>> studioSlotMap;

        /// <summary>
        /// アイテム1件を解決する。
        ///
        /// シーンが持つ no は、MOD由来の場合「MOD内の元スロット」であり、
        /// 実行時テーブル dicItemLoadInfo のキーである LocalSlot とは異なる。
        /// （実測: シーン no=8906 に対しテーブルのキーは 100025327〜）
        /// Sideloader はシーン保存時に元スロットへ戻して可搬性を確保する設計のため。
        /// そこで素引きに失敗したら LocalSlot へ変換して再試行する。
        /// </summary>
        private bool TryResolveItemLoadInfo(Studio.Info info, Studio.OIItemInfo item,
                                            out Studio.Info.ItemLoadInfo li, out string note)
        {
            li = null;
            note = "";

            Dictionary<int, Dictionary<int, Studio.Info.ItemLoadInfo>> byCategory;
            Dictionary<int, Studio.Info.ItemLoadInfo> byNo;

            if (info.dicItemLoadInfo == null
                || !info.dicItemLoadInfo.TryGetValue(item.group, out byCategory) || byCategory == null
                || !byCategory.TryGetValue(item.category, out byNo) || byNo == null)
            {
                return false;
            }

            // ① そのまま引く（バニラアイテムはこれで当たる）
            if (byNo.TryGetValue(item.no, out li) && li != null) return true;

            // ② MOD元スロット → LocalSlot に変換して再試行。
            //    Slot だけでは MOD 間で衝突するため、候補のうち
            //    このグループ/カテゴリのテーブルに実在するものを採用する。
            if (studioSlotMap == null) studioSlotMap = BuildStudioSlotMap();

            List<KeyValuePair<int, string>> candidates;
            if (studioSlotMap.TryGetValue(item.no, out candidates))
            {
                foreach (KeyValuePair<int, string> cand in candidates)
                {
                    if (byNo.TryGetValue(cand.Key, out li) && li != null)
                    {
                        note = $"  [slot {item.no} → local {cand.Key}, guid='{cand.Value}']";
                        return true;
                    }
                }
            }

            li = null;
            return false;
        }

        /// <summary>
        /// Sideloader の LoadedStudioResolutionInfo（public static List&lt;StudioResolveInfo&gt;）から
        /// Slot → [(LocalSlot, GUID)] の対応表を1回だけ構築する。
        /// Sideloader はコンパイル時参照ではないためリフレクション経由。
        /// </summary>
        private Dictionary<int, List<KeyValuePair<int, string>>> BuildStudioSlotMap()
        {
            var map = new Dictionary<int, List<KeyValuePair<int, string>>>();

            try
            {
                Type uarType = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    uarType = a.GetType("Sideloader.AutoResolver.UniversalAutoResolver", false);
                    if (uarType != null) break;
                }
                if (uarType == null)
                {
                    Logger.LogWarning("[SLOTMAP] UniversalAutoResolver が見つからない");
                    return map;
                }

                FieldInfo fld = uarType.GetField("LoadedStudioResolutionInfo",
                    BindingFlags.Public | BindingFlags.Static);
                var list = (fld != null) ? fld.GetValue(null) as System.Collections.IEnumerable : null;
                if (list == null)
                {
                    Logger.LogWarning("[SLOTMAP] LoadedStudioResolutionInfo が取得できない");
                    return map;
                }

                // プロパティ情報はループ外で1度だけ取る（数千件になるため）
                PropertyInfo pSlot = null, pLocal = null, pGuid = null;
                int entries = 0;

                foreach (object sri in list)
                {
                    if (pSlot == null)
                    {
                        Type t = sri.GetType();
                        pSlot = t.GetProperty("Slot");
                        pLocal = t.GetProperty("LocalSlot");
                        pGuid = t.GetProperty("GUID");
                        if (pSlot == null || pLocal == null)
                        {
                            Logger.LogWarning("[SLOTMAP] StudioResolveInfo のプロパティ構成が想定と異なる");
                            return map;
                        }
                    }

                    int slot = (int)pSlot.GetValue(sri, null);
                    var pair = new KeyValuePair<int, string>(
                        (int)pLocal.GetValue(sri, null),
                        (pGuid != null) ? pGuid.GetValue(sri, null) as string : null);

                    List<KeyValuePair<int, string>> bucket;
                    if (!map.TryGetValue(slot, out bucket))
                    {
                        bucket = new List<KeyValuePair<int, string>>();
                        map[slot] = bucket;
                    }
                    bucket.Add(pair);
                    entries++;
                }

                Logger.LogInfo($"[SLOTMAP] StudioResolveInfo {entries} 件 → Slot {map.Count} 種の対応表を構築");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[SLOTMAP] 構築に失敗 {ex.GetType().Name}: {ex.Message}");
            }

            return map;
        }

        private void ProbeResolveItems(List<Studio.ObjectInfo> roots)
        {
            Logger.LogInfo("[PROBE2] [3] アセット解決を開始");

            int total = 0, resolved = 0, missing = 0, logged = 0;
            missingItems.Clear();

            try
            {
                Studio.Info info = Singleton<Studio.Info>.Instance;
                ResolveRecursive(roots, info, ref total, ref resolved, ref missing, ref logged);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[PROBE2] [3] 解決中に失敗 {ex.GetType().Name}: {ex.Message}");
                Logger.LogError($"[PROBE2] [3]   stack: {ex.StackTrace}");
            }

            Logger.LogInfo($"[PROBE2] [3] 結果: total={total}, resolved={resolved}, missing={missing}");

            if (total > 0 && resolved == total)
            {
                Logger.LogInfo("[PROBE2] [3] → 全件解決。オブジェクト生成フェーズへ進める");
                return;
            }

            if (resolved > 0)
                Logger.LogWarning($"[PROBE2] [3] → 部分的に解決。{missing}件が未解決");
            else
                Logger.LogWarning("[PROBE2] [3] → 1件も解決できなかった");

            // 未解決の原因を切り分ける
            DumpItemLoadInfoKeys();
            ProbeSideloaderStudio();
            ProbeStudioResolveMapping();
        }

        /// <summary>
        /// dicItemLoadInfo に実際に入っているキーを出す。
        /// 未解決が「表に無い」のか「キーの解釈違い」のか切り分けるため。
        /// </summary>
        private void DumpItemLoadInfoKeys()
        {
            try
            {
                var dic = Singleton<Studio.Info>.Instance.dicItemLoadInfo;
                if (dic == null) { Logger.LogWarning("[PROBE2] [4] dicItemLoadInfo = NULL"); return; }

                List<int> groups = new List<int>(dic.Keys);
                groups.Sort();
                Logger.LogInfo($"[PROBE2] [4] dicItemLoadInfo の group キー ({groups.Count}件): {string.Join(", ", groups.Select(g => g.ToString()).ToArray())}");

                // 未解決アイテムが要求する group/category が存在するかを個別に確認
                foreach (Studio.OIItemInfo mi in missingItems)
                {
                    Dictionary<int, Dictionary<int, Studio.Info.ItemLoadInfo>> byCat;
                    if (!dic.TryGetValue(mi.group, out byCat) || byCat == null)
                    {
                        Logger.LogWarning($"[PROBE2] [4]   {mi.group}/{mi.category}/{mi.no}: group {mi.group} が存在しない");
                        continue;
                    }

                    Dictionary<int, Studio.Info.ItemLoadInfo> byNo;
                    if (!byCat.TryGetValue(mi.category, out byNo) || byNo == null)
                    {
                        List<int> cats = new List<int>(byCat.Keys); cats.Sort();
                        Logger.LogWarning($"[PROBE2] [4]   {mi.group}/{mi.category}/{mi.no}: group は有るが category {mi.category} が無い " +
                                          $"(有効: {string.Join(",", cats.Select(c => c.ToString()).ToArray())})");
                        continue;
                    }

                    List<int> nos = new List<int>(byNo.Keys); nos.Sort();
                    string sample = string.Join(",", nos.Take(15).Select(n => n.ToString()).ToArray());
                    Logger.LogWarning($"[PROBE2] [4]   {mi.group}/{mi.category}/{mi.no}: category は有るが no {mi.no} が無い " +
                                      $"({nos.Count}件: {sample}{(nos.Count > 15 ? " …" : "")})");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[PROBE2] [4] キーダンプに失敗 {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Sideloader に未解決スロットを問い合わせる。
        /// Sideloader はコンパイル時参照ではないためリフレクション経由。
        /// UniversalAutoResolver.GetStudioResolveInfos(localSlot, onlyResolveItems) は public static。
        /// StudioResolveInfo は GUID / Slot / LocalSlot / Group / Category / Name を public プロパティで持つ。
        /// </summary>
        private void ProbeSideloaderStudio()
        {
            try
            {
                Type uarType = null;
                Type listsType = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (uarType == null) uarType = a.GetType("Sideloader.AutoResolver.UniversalAutoResolver", false);
                    if (listsType == null) listsType = a.GetType("Sideloader.ListLoader.Lists", false);
                    if (uarType != null && listsType != null) break;
                }

                if (uarType == null)
                {
                    Logger.LogWarning("[PROBE2] [5] Sideloader が見つからない（UniversalAutoResolver 型なし）");
                    return;
                }

                // MODのスタジオリストが Sideloader 側に読み込まれているか
                if (listsType != null)
                {
                    PropertyInfo esdl = listsType.GetProperty("ExternalStudioDataList",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (esdl != null)
                    {
                        var dict = esdl.GetValue(null, null) as System.Collections.IDictionary;
                        Logger.LogInfo($"[PROBE2] [5] Lists.ExternalStudioDataList: {(dict != null ? dict.Count.ToString() : "NULL")} manifests");
                    }
                }

                MethodInfo getInfos = uarType.GetMethod("GetStudioResolveInfos",
                    BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(int), typeof(bool) }, null);

                if (getInfos == null)
                {
                    Logger.LogWarning("[PROBE2] [5] GetStudioResolveInfos(int,bool) が見つからない");
                    return;
                }

                foreach (Studio.OIItemInfo mi in missingItems)
                {
                    var raw = getInfos.Invoke(null, new object[] { mi.no, false }) as System.Collections.IEnumerable;
                    if (raw == null)
                    {
                        Logger.LogWarning($"[PROBE2] [5]   no={mi.no}: 戻り値なし");
                        continue;
                    }

                    int hits = 0;
                    foreach (object sri in raw)
                    {
                        hits++;
                        Type t = sri.GetType();
                        string Get(string pn)
                        {
                            PropertyInfo p = t.GetProperty(pn);
                            object v = (p != null) ? p.GetValue(sri, null) : null;
                            return (v != null) ? v.ToString() : "(null)";
                        }
                        Logger.LogInfo($"[PROBE2] [5]   no={mi.no} → GUID='{Get("GUID")}' Slot={Get("Slot")} " +
                                       $"LocalSlot={Get("LocalSlot")} Group={Get("Group")} Category={Get("Category")} Name='{Get("Name")}'");
                    }

                    if (hits == 0)
                        Logger.LogWarning($"[PROBE2] [5]   no={mi.no}: Sideloader も解決情報を持っていない");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[PROBE2] [5] Sideloader 問い合わせに失敗 {ex.GetType().Name}: {ex.Message}");
                Logger.LogError($"[PROBE2] [5]   stack: {ex.StackTrace}");
            }
        }

        private void ResolveRecursive(IEnumerable<Studio.ObjectInfo> list, Studio.Info info,
                                     ref int total, ref int resolved, ref int missing, ref int logged)
        {
            foreach (Studio.ObjectInfo o in list)
            {
                if (o == null) continue;

                Studio.OIItemInfo item = o as Studio.OIItemInfo;
                if (item != null)
                {
                    total++;

                    Studio.Info.ItemLoadInfo li;
                    string note;
                    bool hit = TryResolveItemLoadInfo(info, item, out li, out note);

                    if (hit)
                    {
                        resolved++;
                        if (logged < 20)
                        {
                            string manifest = string.IsNullOrEmpty(li.manifest) ? "(vanilla)" : li.manifest;
                            Logger.LogInfo($"[PROBE2]   OK   {item.group}/{item.category}/{item.no}  " +
                                           $"name='{li.name}'  bundle='{li.bundlePath}'  file='{li.fileName}'  manifest={manifest}{note}");
                            logged++;
                        }
                    }
                    else
                    {
                        missing++;
                        missingItems.Add(item);
                        if (logged < 20)
                        {
                            Logger.LogWarning($"[PROBE2]   MISS {item.group}/{item.category}/{item.no}  (解決表に存在しない)");
                            logged++;
                        }
                    }

                    if (item.child != null)
                        ResolveRecursive(item.child, info, ref total, ref resolved, ref missing, ref logged);
                    continue;
                }

                Studio.OIFolderInfo folder = o as Studio.OIFolderInfo;
                if (folder != null && folder.child != null)
                {
                    ResolveRecursive(folder.child, info, ref total, ref resolved, ref missing, ref logged);
                }
            }
        }

        /// <summary>
        /// kind から対応する ObjectInfo を生成する。
        /// 対応は SceneInfo.Import(BinaryReader, Version) の switch から確認したもの。
        /// コンストラクタ引数も本体と同じ値を渡す。
        /// </summary>
        private Studio.ObjectInfo CreateSceneObjectInfo(int kind, int newKey)
        {
            switch (kind)
            {
                case 0:
                    // OICharInfo のコンストラクタは Singleton<Studio.Info> に依存しており
                    // （IL 0x00DB）、Hシーンでは失敗する見込み。マップ取り込みでは本来不要。
                    return new Studio.OICharInfo(null, newKey);
                case 1: return new Studio.OIItemInfo(-1, -1, -1, newKey);
                case 2: return new Studio.OILightInfo(-1, newKey);
                case 3: return new Studio.OIFolderInfo(newKey);
                case 4: return new Studio.OIRouteInfo(newKey);
                case 5: return new Studio.OICameraInfo(newKey);
                default: return null;
            }
        }

        // ==================== シーンの環境光 (v0.15.0.0) ====================
        // スタジオの環境光は `SceneInfo` の3色として保存されていて、スタジオ側は
        // `SystemButtonCtrl/EnvironmentLightingInfo.Apply` でそれを
        // `RenderSettings.ambientSkyColor / EquatorColor / GroundColor` へ代入しているだけ。
        // Hシーンは既に ambientMode=Trilight なので、同じ3色を入れれば見え方が揃う。
        //
        // 3色は `mapInfo` の**すぐ後ろ**ではなく、ポストプロセス設定を40項目ほど
        // 挟んだ先にある。読み飛ばすしかないので `SceneInfo.Load` の順序を写経する。

        /// <summary>
        /// `mapInfo.ca` の直後から読み進めて環境光の3色を取る。
        ///
        /// バージョン分岐は3箇所（IL実読）。いずれも「そのバージョン以上なら読む」形。
        ///   >= 1.1.0 … mapInfo.light
        ///   >= 1.1.1 … vignetteIntensity
        ///   >= 1.1.0 … skyInfo（3色より後ろなので読まない）
        ///
        /// **ズレの自己検証**: 3色は JSON 文字列として保存されている。
        /// 読み位置がずれていれば JSON として成立しないので、その場で捨てられる。
        /// `JsonUtility` は BepInEx 下で壊れるため使わず、自前パーサで読む。
        /// </summary>
        private void TryReadSceneScreenEffect(BinaryReader reader, Version version)
        {
            try
            {
                reader.ReadBoolean();                                    // mapInfo.option
                if (version.CompareTo(new Version(1, 1, 0)) >= 0)
                    reader.ReadBoolean();                                // mapInfo.light

                // v0.22.0.0: 以前はここを読み捨てていた。**スタジオで編集した画面効果は
                // 全部この並びに入っている**ので、素直に拾って実体へ反映する。
                // 並び自体は従来どおり `SceneInfo.Load` の写経で、位置の正しさは
                // 末尾の環境光3色（JSON文字列）が成立するかで検証する。
                ScreenEffectData fx = new ScreenEffectData();

                int cgLut = reader.ReadInt32();          // cgLookupTexture
                float cgBlend = reader.ReadSingle();     // cgBlend（0 なら LUT 無効）
                int cgSat = reader.ReadInt32();          // cgSaturation
                int cgBri = reader.ReadInt32();          // cgBrightness
                int cgCon = reader.ReadInt32();          // cgContrast

                fx.aoEnable    = reader.ReadBoolean();   // enableAmbientOcclusion
                fx.aoIntensity = reader.ReadSingle();    // aoIntensity
                fx.aoThickness = reader.ReadSingle();    // aoThicknessModeifier
                string sAoCol  = reader.ReadString();    // aoColor

                fx.bloomEnable    = reader.ReadBoolean();
                fx.bloomIntensity = reader.ReadSingle();
                fx.bloomThreshold = reader.ReadSingle();
                fx.bloomSoftKnee  = reader.ReadSingle();
                fx.bloomClamp     = reader.ReadBoolean();   // ※float ではなく bool
                fx.bloomDiffusion = reader.ReadSingle();
                string sBloomCol  = reader.ReadString();

                fx.dofEnable    = reader.ReadBoolean();  // enableDepth
                reader.ReadInt32();                      // depthForcus（フォーカス対象。CMDは持たない）
                fx.dofFocalSize = reader.ReadSingle();
                fx.dofAperture  = reader.ReadSingle();

                fx.vignetteEnable = reader.ReadBoolean();
                if (version.CompareTo(new Version(1, 1, 1)) >= 0)
                    fx.vignetteIntensity = reader.ReadSingle();

                fx.ssr         = reader.ReadBoolean();   // enableSSR
                fx.rpEnable    = reader.ReadBoolean();   // enableReflectionProbe
                fx.rpKind      = reader.ReadInt32();     // reflectionProbeCubemap
                fx.rpIntensity = reader.ReadSingle();

                fx.fogEnable           = reader.ReadBoolean();
                fx.fogExcludeFarPixels = reader.ReadBoolean();
                fx.fogHeight           = reader.ReadSingle();
                fx.fogHeightDensity    = reader.ReadSingle();
                string sFogCol         = reader.ReadString();
                fx.fogDensity          = reader.ReadSingle();

                fx.sunShaftsEnable = reader.ReadBoolean();
                reader.ReadInt32();                      // sunCaster（光源オブジェクト。CMDは持たない）
                string sSunThr     = reader.ReadString();
                string sSunCol     = reader.ReadString();
                reader.ReadSingle();                     // sunDistanceFallOff（CMDは持たない）
                fx.sunBlurRadius   = reader.ReadSingle(); // sunBlurSize
                fx.sunIntensity    = reader.ReadSingle();

                fx.selfShadow = reader.ReadBoolean();    // enableShadow

                string sSky = reader.ReadString();
                string sEqu = reader.ReadString();
                string sGrd = reader.ReadString();

                Color cSky, cEqu, cGrd;
                if (!TryParseJsonColor(sSky, out cSky)
                    || !TryParseJsonColor(sEqu, out cEqu)
                    || !TryParseJsonColor(sGrd, out cGrd))
                {
                    Logger.LogWarning("[AMBIENT] 環境光の読み位置がずれている。適用しない " +
                                      $"sky='{Truncate(sSky, 40)}'");
                    return;
                }

                lastSceneAmbientSky = cSky;
                lastSceneAmbientEquator = cEqu;
                lastSceneAmbientGround = cGrd;
                lastSceneAmbientValid = true;

                // 3色がJSONとして成立した＝読み位置は正しい。
                // 手前で拾った色調整も画面効果も、同じ根拠で信用してよい。
                lastSceneCgLut = cgLut;
                lastSceneCgBlend = cgBlend;
                lastSceneCgSaturation = cgSat;
                lastSceneCgBrightness = cgBri;
                lastSceneCgContrast = cgCon;
                lastSceneCgValid = true;

                // 色は JSON 文字列。読めなければ既定色のまま残す（位置ズレは上で弾いている）
                Color c;
                if (TryParseJsonColor(sAoCol, out c)) fx.aoColor = c;
                if (TryParseJsonColor(sBloomCol, out c)) fx.bloomColor = c;
                if (TryParseJsonColor(sFogCol, out c)) fx.fogColor = c;
                if (TryParseJsonColor(sSunThr, out c)) fx.sunThreshold = c;
                if (TryParseJsonColor(sSunCol, out c)) fx.sunColor = c;
                fx.envSky = cSky; fx.envEquator = cEqu; fx.envGround = cGrd;
                lastSceneScreenEffect = fx;

                Logger.LogInfo($"[AMBIENT] シーンの環境光: sky={cSky} equator={cEqu} ground={cGrd}");
                Logger.LogInfo($"[GRADE] シーンの色調整: LUT={cgLut} blend={cgBlend:F2} " +
                               $"彩度={cgSat} 明度={cgBri} コントラスト={cgCon}");
                Logger.LogInfo($"[FX] シーンの画面効果: Bloom={fx.bloomEnable} AO={fx.aoEnable} "
                             + $"DOF={fx.dofEnable} Vignette={fx.vignetteEnable} SSR={fx.ssr} "
                             + $"Fog={fx.fogEnable} SunShafts={fx.sunShaftsEnable} "
                             + $"RP={fx.rpEnable} 自己影={fx.selfShadow}");

                // ここから先はキャラライト。失敗しても上の成果は捨てない
                TryReadSceneCharaLight(reader, version);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[AMBIENT] 環境光の読み取りに失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 環境光3色の直後から読み進めて、スタジオのキャラライト設定を取る。
        ///
        /// `SceneInfo.Load` の続き（IL実読）。**ここまでは全部固定長か長さ前置き**なので
        /// 素直に飛ばせる。
        /// <code>
        /// [ver>=1.1.0] skyInfo        int32 len + ReadBytes(len)   ※MessagePack。実測は常に18
        /// cameraSaveData + cameraData[10]   = **11件 × 44バイト = 484バイト固定**
        /// charaLight                  ★ string(JSONの色) + float×3 + bool
        ///     Studio.CameraLightCtrl.LightInfo { color, intensity, rot[2], shadow }
        /// </code>
        ///
        /// **`CameraData.Load` は 44 バイト。** IL を数えると `ReadInt32`×1 + `ReadSingle`×11 に
        /// 見えるが、**ReadSingle の1回は分岐の片側**で実行されるのは10回。
        /// フィールド構成 `pos(3) + rotate(3) + distance(3) + parse(1)` ＝ 10 float + int32 とも合う。
        /// 48 で計算すると11件で44バイト行き過ぎて `ReadString` が空を返す（実機で踏んだ）。
        /// シーンPNG3本で「環境光groundの終端 → 次のJSON色」が **常に 4+18+484 = 506 バイト**
        /// であることを実測して確定させた。
        ///
        /// **色が JSON 文字列なのがそのままズレ検出になる。** 環境光3色と同じ理屈で、
        /// 読み位置が狂っていれば成立しないので適用しない。
        /// </summary>
        private void TryReadSceneCharaLight(BinaryReader reader, Version version)
        {
            try
            {
                if (version.CompareTo(new Version(1, 1, 0)) >= 0)
                {
                    int skyLen = reader.ReadInt32();            // skyInfo の長さ
                    if (skyLen < 0 || skyLen > 1 << 22)
                    {
                        Logger.LogWarning($"[CHARALIGHT] skyInfo の長さが異常 ({skyLen})。読まない");
                        return;
                    }
                    if (skyLen > 0) reader.ReadBytes(skyLen);
                }

                // cameraSaveData 1件 ＋ cameraData 10件 ＝ 11件。1件 44バイト固定
                for (int i = 0; i < 11; i++)
                {
                    if (reader.ReadBytes(44).Length != 44)
                    {
                        Logger.LogWarning("[CHARALIGHT] カメラデータの途中で終端。読まない");
                        return;
                    }
                }

                string sCol = reader.ReadString();
                float intensity = reader.ReadSingle();
                float rotX = reader.ReadSingle();
                float rotY = reader.ReadSingle();
                bool shadow = reader.ReadBoolean();

                Color col;
                if (!TryParseJsonColor(sCol, out col))
                {
                    Logger.LogWarning("[CHARALIGHT] 読み位置がずれている。適用しない " +
                                      $"color='{Truncate(sCol, 40)}'");
                    return;
                }

                lastSceneCharaLightColor = col;
                lastSceneCharaLightIntensity = intensity;
                lastSceneCharaLightRotX = rotX;
                lastSceneCharaLightRotY = rotY;
                lastSceneCharaLightShadow = shadow;
                lastSceneCharaLightValid = true;

                Logger.LogInfo($"[CHARALIGHT] シーンのキャラライト: 色={col} 強度={intensity:F3} "
                             + $"向き=({rotX:F1}, {rotY:F1}) 影={shadow}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CHARALIGHT] 読み取りに失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static string Truncate(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return (s.Length <= n) ? s : s.Substring(0, n) + "…";
        }

        /// <summary>
        /// `JsonUtility.ToJson(Color)` が吐く {"r":..,"g":..,"b":..,"a":..} を読む。
        /// r/g/b が揃っていなければ失敗扱いにする（読み位置ズレの検出を兼ねる）。
        /// </summary>
        private static bool TryParseJsonColor(string s, out Color c)
        {
            c = Color.white;
            if (string.IsNullOrEmpty(s) || s[0] != '{') return false;

            try
            {
                int i = 0;
                JsonNode n = JsonParse(s, ref i);
                if (n == null || n.Obj == null) return false;
                if (!n.Obj.ContainsKey("r") || !n.Obj.ContainsKey("g") || !n.Obj.ContainsKey("b")) return false;

                c = new Color(n.GetFloat("r", 1f), n.GetFloat("g", 1f),
                              n.GetFloat("b", 1f), n.GetFloat("a", 1f));
                return true;
            }
            catch { return false; }
        }

        // ==================== シーンの色調整 (v0.17.0.0) ====================
        // 本編の `ScreenEffect.colorGrading` には**バニラマップ用のLUTが100%掛かっている**
        // （実測: profile='mcp hs2 lobby1', ldrLut=Lut_Default, ldrLutContribution=1）。
        // マップを隠して別空間に差し替えても、その色作りだけが残り続ける。
        //
        // スタジオ側は LUT を使わず (影響度0)、彩度/明度/コントラストだけを動かしている。
        // シーンPNGはその3値を記録しているので、同じものを本編へ入れて土台を揃える。
        //
        // PostProcessing のアセンブリは参照していないので全部リフレクション。
        //   ParameterOverride.overrideState … public フィールド (bool)
        //   ParameterOverride<T>.value      … public フィールド

        private static object FindScreenEffectColorGrading()
        {
            try
            {
                Type seType = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    seType = a.GetType("ScreenEffect", false);
                    if (seType != null) break;
                }
                if (seType == null) return null;

                UnityEngine.Object se = UnityEngine.Object.FindObjectOfType(seType);
                if (se == null) return null;

                FieldInfo fi = seType.GetField("colorGrading",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return (fi != null) ? fi.GetValue(se) : null;
            }
            catch { return null; }
        }

        private static FieldInfo GetParamField(object settings, string name, out object param)
        {
            param = null;
            if (settings == null) return null;

            FieldInfo f = settings.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public);
            if (f == null) return null;

            param = f.GetValue(settings);
            if (param == null) return null;

            return param.GetType().GetField("value", BindingFlags.Instance | BindingFlags.Public);
        }

        private static bool SetPPValue(object settings, string name, object value, bool markOverride)
        {
            try
            {
                object param;
                FieldInfo v = GetParamField(settings, name, out param);
                if (v == null) return false;

                v.SetValue(param, value);

                FieldInfo ov = param.GetType().GetField("overrideState",
                    BindingFlags.Instance | BindingFlags.Public);
                if (ov != null) ov.SetValue(param, markOverride);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// シーンの色調整を本編の ColorGrading へ流す。上書き直前に必ず元の値を控える。
        /// </summary>
        private void ApplySceneColorGrading()
        {
            if (ApplySceneColorGrade == null || !ApplySceneColorGrade.Value) return;
            if (!lastSceneCgValid) return;

            object cg = FindScreenEffectColorGrading();
            if (cg == null)
            {
                Logger.LogInfo("[GRADE] ScreenEffect.colorGrading が取れない。色調整は触らない");
                return;
            }

            try
            {
                if (cgSnapshot == null)
                {
                    cgSnapshot = new CgSnapshot { settings = cg };
                    foreach (string n in CgFields)
                    {
                        object param;
                        FieldInfo v = GetParamField(cg, n, out param);
                        if (v == null) continue;

                        FieldInfo ov = param.GetType().GetField("overrideState",
                            BindingFlags.Instance | BindingFlags.Public);

                        cgSnapshot.names.Add(n);
                        cgSnapshot.values.Add(v.GetValue(param));
                        cgSnapshot.overrides.Add(ov != null && (bool)ov.GetValue(param));
                    }

                    bool wasActive;
                    cgSnapshot.activeCaptured = TryGetPPActive(cg, out wasActive);
                    cgSnapshot.hadActive = wasActive;

                    var before = new List<string>();
                    for (int i = 0; i < cgSnapshot.names.Count; i++)
                        before.Add($"{cgSnapshot.names[i]}={cgSnapshot.values[i]}");
                    Logger.LogInfo($"[GRADE] バニラ値を保存: active={(cgSnapshot.activeCaptured ? wasActive.ToString() : "不明")}, "
                                   + string.Join(", ", before.ToArray()));
                }

                // LUT を外す。シーン側が LUT を使っている場合は中身まで再現できないので警告だけ出す
                if (lastSceneCgBlend > 0.001f)
                    Logger.LogWarning($"[GRADE] シーンがLUTを使用 (LUT={lastSceneCgLut} blend={lastSceneCgBlend:F2})。" +
                                      "テクスチャまでは再現できないため、本編のLUTがその強さで残る");

                SetPPValue(cg, "ldrLutContribution", lastSceneCgBlend, true);
                SetPPValue(cg, "saturation", lastSceneCgSaturation, true);
                SetPPValue(cg, "brightness", lastSceneCgBrightness, true);
                SetPPValue(cg, "contrast", lastSceneCgContrast, true);

                // スタジオが触らない項目は PPv2 の既定へ戻す。
                // 本編は gamma/gain の w を -0.1 にして暗部を沈めている（実測）
                Vector4 neutral = new Vector4(1f, 1f, 1f, 0f);
                SetPPValue(cg, "lift", neutral, true);
                SetPPValue(cg, "gamma", neutral, true);
                SetPPValue(cg, "gain", neutral, true);

                // **効果そのものを有効にする。** ここを立てないと上の値は全部無視される。
                // バニラマップは最初から active=1 なので今まで表面化しなかったが、
                // [CMD] Blank Stage は全効果を active=false で焼いてある
                SetPPActive(cg, true);

                Logger.LogInfo($"[GRADE] 適用: LUT寄与={lastSceneCgBlend:F2} " +
                               $"彩度={lastSceneCgSaturation:F0} 明度={lastSceneCgBrightness:F0} " +
                               $"コントラスト={lastSceneCgContrast:F0} lift/gamma/gain=既定");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[GRADE] 適用に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 本編の色調整を元に戻す。
        /// ※ プロファイルはマップ付属の共有アセットなので、戻し忘れると
        ///    そのセッション中ずっと他のマップにも残る。必ず通すこと。
        /// </summary>
        private static void RestoreVanillaColorGrading(string reason)
        {
            if (cgSnapshot == null) return;

            try
            {
                for (int i = 0; i < cgSnapshot.names.Count; i++)
                    SetPPValue(cgSnapshot.settings, cgSnapshot.names[i],
                               cgSnapshot.values[i], cgSnapshot.overrides[i]);

                // active も戻す。控えられていなければ触らない（勝手に消さない）
                if (cgSnapshot.activeCaptured) SetPPActive(cgSnapshot.settings, cgSnapshot.hadActive);

                Logger.LogInfo($"[GRADE] バニラへ復元 ({reason})"
                               + (cgSnapshot.activeCaptured ? $" active={cgSnapshot.hadActive}" : ""));
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[GRADE] 復元に失敗: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                cgSnapshot = null;
            }
        }

        private static Color ScaleColor(Color c, float k)
        {
            return new Color(c.r * k, c.g * k, c.b * k, c.a);
        }

        /// <summary>
        /// 生成済みライトの強度を倍率で掛け直す。破棄済みの要素はここで掃除する。
        /// </summary>
        private static void ApplySceneLightScale()
        {
            float k = EffectiveLightScale();   // v0.36.0.0: CMD補正 OFF・ADV 中は 1

            for (int i = sceneLights.Count - 1; i >= 0; i--)
            {
                Light l = sceneLights[i].light;
                if (l == null) { sceneLights.RemoveAt(i); continue; }   // 破棄済み
                l.intensity = sceneLights[i].baseIntensity * k;
            }
        }

        /// <summary>
        /// シーンPNGが記録している画面効果を実体へ流す。
        ///
        /// スタジオで編集した内容はそのまま反映するのが仕様意図なので、**設定による
        /// オンオフは設けない**。PNGに入っていれば当てる。
        ///
        /// **呼ぶのは ApplySceneAmbient / ApplySceneColorGrading の後。**
        /// 土台に今の実体の値を `CaptureScreenEffect` で取り、その上から PNG の9系統だけを
        /// 上書きする。`ApplyScreenEffect` は最後に `SetEffectSetting()` を呼んで
        /// **環境光も色調整も一括で書き戻す**ので、土台を取らずに当てると
        /// 明るさ補正の掛かった環境光や、外したバニラLUTを巻き戻してしまう。
        /// </summary>
        private void ApplySceneScreenEffect()
        {
            ScreenEffectData s = lastSceneScreenEffect;
            if (s == null) return;

            ScreenEffectData d = new ScreenEffectData();
            if (!CaptureScreenEffect(d)) return;   // 実体が取れないなら触らない

            d.bloomEnable = s.bloomEnable; d.bloomIntensity = s.bloomIntensity;
            d.bloomThreshold = s.bloomThreshold; d.bloomSoftKnee = s.bloomSoftKnee;
            d.bloomClamp = s.bloomClamp; d.bloomDiffusion = s.bloomDiffusion;
            d.bloomColor = s.bloomColor;

            d.aoEnable = s.aoEnable; d.aoIntensity = s.aoIntensity;
            d.aoThickness = s.aoThickness; d.aoColor = s.aoColor;

            d.dofEnable = s.dofEnable;
            d.dofFocalSize = s.dofFocalSize; d.dofAperture = s.dofAperture;

            d.vignetteEnable = s.vignetteEnable; d.vignetteIntensity = s.vignetteIntensity;

            d.ssr = s.ssr;
            d.rpEnable = s.rpEnable; d.rpKind = s.rpKind; d.rpIntensity = s.rpIntensity;

            d.fogEnable = s.fogEnable; d.fogExcludeFarPixels = s.fogExcludeFarPixels;
            d.fogHeight = s.fogHeight; d.fogHeightDensity = s.fogHeightDensity;
            d.fogColor = s.fogColor; d.fogDensity = s.fogDensity;

            d.sunShaftsEnable = s.sunShaftsEnable;
            d.sunThreshold = s.sunThreshold; d.sunColor = s.sunColor;
            d.sunBlurRadius = s.sunBlurRadius; d.sunIntensity = s.sunIntensity;
            // sunMaxRadius は PNG に対応する欄が無い（sunDistanceFallOff は別物）。実体の値を残す

            d.selfShadow = s.selfShadow;

            ApplyScreenEffect(d);
        }

        /// <summary>
        /// シーンPNGのキャラライトをHシーンの光源へ流す。
        ///
        /// `Manager.HSceneManager` / `HScene.infoLight` / `HScene.LightInfo` の全フィールドが
        /// public なので**リフレクションは要らない**（画面効果の `load○○Value` とは対照的）。
        ///
        /// 適用は `Studio.CameraLightCtrl.LightCalc.Reflect` の写経で、**実体へ直接**入れる。
        /// Hシーンのパネルは強度スライダを `minIntensity`〜`maxIntensity` の補間で動かすため
        /// スライダの表示位置とはずれるが、**ユーザーがパネルを触った瞬間にそちらが勝つ**
        /// という素直な挙動になる。
        /// </summary>
        private void ApplySceneCharaLight()
        {
            if (!lastSceneCharaLightValid) return;

            HScene hs = FindObjectOfType<HScene>();
            if (hs == null || hs.infoLight == null)
            {
                Logger.LogInfo("[CHARALIGHT] HScene.infoLight が取れない。光源は触らない");
                return;
            }
            HScene.LightInfo li = hs.infoLight;
            if (li.light == null || li.objCharaLight == null)
            {
                Logger.LogInfo("[CHARALIGHT] 光源の実体が無い。触らない");
                return;
            }

            try
            {
                TakeCharaLightSnapshot(hs);

                // v0.23.0.0: パネルの表示も合わせる。サブライトはPNGに無いので今の状態のまま
                CharaLightPanel panel = GetCharaLightPanel(hs);
                if (panel != null)
                    panel.SetDirPower(lastSceneCharaLightRotX / 360f, lastSceneCharaLightRotY / 360f,
                                      PowerOf(li, lastSceneCharaLightIntensity));

                li.light.color = lastSceneCharaLightColor;
                li.light.intensity = lastSceneCharaLightIntensity;
                li.objCharaLight.transform.localRotation =
                    Quaternion.Euler(lastSceneCharaLightRotX, lastSceneCharaLightRotY, 0f);
                li.light.shadows = lastSceneCharaLightShadow ? LightShadows.Soft : LightShadows.None;
                if (panel != null) panel.SetColorSample(lastSceneCharaLightColor);

                Logger.LogInfo($"[CHARALIGHT] 適用: 色={lastSceneCharaLightColor} "
                             + $"強度={lastSceneCharaLightIntensity:F3} "
                             + $"向き=({lastSceneCharaLightRotX:F1}, {lastSceneCharaLightRotY:F1}) "
                             + $"影={lastSceneCharaLightShadow}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CHARALIGHT] 適用に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ==================== キャラライトの保存・復元 (v0.23.0.0) ====================
        // CMD の設定（プレイ空間）ごとに、Hシーンの光源パネルの状態を持つ。
        // LCS は CMD の空間で tmp_Map への保存を止めているので（保存ガード）、
        // CMD の空間の光源は CMD の .json にしか残らない。→ LCS 仕様書 §8・§9
        //
        // **値はライトの実体から取る。スライダーは正本にしない。**
        // ApplySceneCharaLight は実体へ直接書くのでスライダーとずれることがあり、
        // スタジオの強度はパネルの範囲を超えることがある。
        // 書くときはパネル（スライダー・色見本・サブライトのトグル）も合わせ、
        // そのあと実体へ直接書いて確定させる。LCS の ApplyLight と同じ二段構え
        // （スライダー代入の onValueChanged はロード中バニラ側で弾かれるため）。
        //
        // パネルは HSceneSprite（HScene.sprite は private）。Toggle と Image は
        // UnityEngine.UI の型で、このプロジェクトは参照を持たないのでリフレクションで触る。

        private static readonly FieldInfo fiHSceneSprite = AccessTools.Field(typeof(HScene), "sprite");
        private static readonly FieldInfo fiLightColorSample = AccessTools.Field(typeof(HSceneSprite), "lightColorSample");
        private static readonly MethodInfo miGetLightToggle = AccessTools.Method(typeof(HSceneSpriteLightCategory), "GetToggle");

        private const HSceneSpriteLightCategory.CtrlLightMode LightDirPower = HSceneSpriteLightCategory.CtrlLightMode.DIRPOWER;

        /// <summary>光源パネルへの窓口。取れない部分は黙って飛ばす。</summary>
        private class CharaLightPanel
        {
            public HSceneSprite sprite;
            public HSceneSpriteLightCategory cat;
            public HScene.LightInfo info;

            public void SetDirPower(float dirX, float dirY, float power)
            {
                if (cat == null) return;
                cat.SetValue(LightDirPower, Mathf.Repeat(dirX, 1f), 0);
                cat.SetValue(LightDirPower, Mathf.Repeat(dirY, 1f), 1);
                cat.SetValue(LightDirPower, Mathf.Clamp01(power), 2);
            }

            public bool TryGetDirPower(out float dirX, out float dirY, out float power)
            {
                dirX = dirY = power = 0f;
                if (cat == null) return false;
                dirX = cat.GetValue(LightDirPower, 0);
                dirY = cat.GetValue(LightDirPower, 1);
                power = cat.GetValue(LightDirPower, 2);
                return true;
            }

            /// <summary>サブライトのトグル。取れなければ null</summary>
            public bool? GetSubLight()
            {
                try
                {
                    object tgl = cat != null && miGetLightToggle != null ? miGetLightToggle.Invoke(cat, null) : null;
                    if (tgl == null) return null;
                    PropertyInfo p = tgl.GetType().GetProperty("isOn");
                    return p != null ? (bool?)(bool)p.GetValue(tgl, null) : null;
                }
                catch { return null; }
            }

            public void SetSubLight(bool on)
            {
                // トグルの代入で OnValueSubEnableChanged が走るが、値が同じだと走らないので本体にも書く
                if (cat != null) cat.SetValueToggle(on);
                if (info != null && info.sublights != null)
                    foreach (Light l in info.sublights)
                        if (l != null) l.gameObject.SetActive(on);
            }

            public void SetColorSample(Color c)
            {
                try
                {
                    object img = sprite != null && fiLightColorSample != null ? fiLightColorSample.GetValue(sprite) : null;
                    PropertyInfo p = img != null ? img.GetType().GetProperty("color") : null;
                    if (p != null) p.SetValue(img, new Color(c.r, c.g, c.b, 1f), null);
                }
                catch { }
            }
        }

        private static CharaLightPanel GetCharaLightPanel(HScene hs)
        {
            try
            {
                HSceneSprite sprite = hs != null && fiHSceneSprite != null ? fiHSceneSprite.GetValue(hs) as HSceneSprite : null;
                if (sprite == null || sprite.categoryLightDir == null) return null;
                return new CharaLightPanel { sprite = sprite, cat = sprite.categoryLightDir, info = hs.infoLight };
            }
            catch { return null; }
        }

        /// <summary>強度 → 強さスライダー。バニラは Lerp(min, max, 値)。範囲外は端に張り付く</summary>
        private static float PowerOf(HScene.LightInfo li, float intensity)
        {
            if (li == null || Mathf.Approximately(li.maxIntensity, li.minIntensity)) return 0f;
            return Mathf.InverseLerp(li.minIntensity, li.maxIntensity, intensity);
        }

        /// <summary>
        /// 回転 → 向きスライダー（バニラは Euler(x*360, y*360, 0)）。
        /// `eulerAngles` は z=180 の表現で返すことがあるので (180-x, y+180, 0) に直す。
        /// 表せない回転でも実体は回転をそのまま書くので、ずれるのはパネルの表示だけ。
        /// </summary>
        private static void DirOf(Quaternion q, out float dirX, out float dirY)
        {
            Vector3 e = q.eulerAngles;
            float x = e.x, y = e.y;
            if (Mathf.Abs(Mathf.DeltaAngle(e.z, 180f)) < 90f) { x = 180f - e.x; y = e.y + 180f; }
            dirX = Mathf.Repeat(x, 360f) / 360f;
            dirY = Mathf.Repeat(y, 360f) / 360f;
        }

        /// <summary>上書きの直前に一度だけバニラ値を控える。パネルの状態も含む。</summary>
        private static void TakeCharaLightSnapshot(HScene hs)
        {
            if (charaLightSnapshotTaken) return;
            HScene.LightInfo li = hs.infoLight;
            savedCharaLightColor = li.light.color;
            savedCharaLightIntensity = li.light.intensity;
            savedCharaLightRot = li.objCharaLight.transform.localRotation;
            savedCharaLightShadows = li.light.shadows;

            CharaLightPanel panel = GetCharaLightPanel(hs);
            savedPanelValid = panel != null
                && panel.TryGetDirPower(out savedPanelDirX, out savedPanelDirY, out savedPanelPower);
            bool? sub = panel != null ? panel.GetSubLight() : null;
            savedSubLightValid = sub.HasValue;
            savedSubLight = sub ?? true;

            charaLightSnapshotTaken = true;
            Logger.LogInfo($"[CHARALIGHT] バニラ値を保存: 色={savedCharaLightColor} "
                         + $"強度={savedCharaLightIntensity:F3} 影={savedCharaLightShadows} "
                         + $"サブライト={(savedSubLightValid ? savedSubLight.ToString() : "不明")}");
        }

        /// <summary>今のキャラライトを取る。設定の保存時に呼ぶ。取れなければ false（設定には書かない）</summary>
        private static bool CaptureCharaLight(CharaLightData d)
        {
            HScene hs = FindObjectOfType<HScene>();
            HScene.LightInfo li = hs != null ? hs.infoLight : null;
            if (li == null || li.light == null || li.objCharaLight == null)
            {
                Logger.LogInfo("[CHARALIGHT] 光源が取れない。設定には記録しない");
                return false;
            }

            try
            {
                d.color = new Color(li.light.color.r, li.light.color.g, li.light.color.b, 1f);
                d.intensity = li.light.intensity;
                d.rotation = li.objCharaLight.transform.localRotation;
                d.shadow = li.light.shadows != LightShadows.None;

                CharaLightPanel panel = GetCharaLightPanel(hs);
                bool? sub = panel != null ? panel.GetSubLight() : null;
                if (sub.HasValue) d.subLight = sub.Value;
                else if (li.sublights != null && li.sublights.Length > 0 && li.sublights[0] != null)
                    d.subLight = li.sublights[0].gameObject.activeSelf;   // トグルが取れないときの代わり
                else d.subLight = true;

                Vector3 e = d.rotation.eulerAngles;
                Logger.LogInfo($"[CHARALIGHT] 取得: 色={d.color} 強度={d.intensity:F3} "
                             + $"向き=({e.x:F1}, {e.y:F1}, {e.z:F1}) 影={d.shadow} サブライト={d.subLight}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CHARALIGHT] 取得に失敗: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>保存値をキャラライトへ当てる。設定の復元の最後に呼ぶ。</summary>
        private static bool ApplyCharaLight(CharaLightData d)
        {
            if (d == null) return false;
            HScene hs = FindObjectOfType<HScene>();
            HScene.LightInfo li = hs != null ? hs.infoLight : null;
            if (li == null || li.light == null || li.objCharaLight == null)
            {
                Logger.LogWarning("[CHARALIGHT] 光源が取れない。保存値を当てられない");
                return false;
            }

            try
            {
                TakeCharaLightSnapshot(hs);

                // ① パネル（スライダーの onValueChanged が実体を書くことがあるので先に）
                CharaLightPanel panel = GetCharaLightPanel(hs);
                if (panel != null)
                {
                    float dx, dy;
                    DirOf(d.rotation, out dx, out dy);
                    panel.SetDirPower(dx, dy, PowerOf(li, d.intensity));
                    panel.SetSubLight(d.subLight);
                    panel.SetColorSample(d.color);
                }
                else if (li.sublights != null)
                {
                    foreach (Light l in li.sublights)
                        if (l != null) l.gameObject.SetActive(d.subLight);
                }

                // ② 実体へ直接。こちらが正本
                li.light.color = new Color(d.color.r, d.color.g, d.color.b, 1f);
                li.light.intensity = d.intensity;
                li.objCharaLight.transform.localRotation = d.rotation;
                li.light.shadows = d.shadow ? LightShadows.Soft : LightShadows.None;

                Vector3 e = d.rotation.eulerAngles;
                Logger.LogInfo($"[CHARALIGHT] 保存値を適用: 色={d.color} 強度={d.intensity:F3} "
                             + $"向き=({e.x:F1}, {e.y:F1}, {e.z:F1}) 影={d.shadow} サブライト={d.subLight}"
                             + (panel == null ? "（パネルは取れず。表示はずれる）" : ""));
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CHARALIGHT] 保存値の適用に失敗: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// キャラライトをバニラへ戻す。控えていなければ何もしない。
        /// ※ Hシーンの光源はゲーム側の実体なので、抜けるときは必ず通すこと。
        /// </summary>
        private static void RestoreVanillaCharaLight(string reason)
        {
            if (!charaLightSnapshotTaken) return;

            try
            {
                HScene hs = FindObjectOfType<HScene>();
                if (hs != null && hs.infoLight != null
                    && hs.infoLight.light != null && hs.infoLight.objCharaLight != null)
                {
                    // v0.23.0.0: パネルも控えた状態へ。スライダーが実体を書くことがあるので先に
                    CharaLightPanel panel = GetCharaLightPanel(hs);
                    if (panel != null)
                    {
                        if (savedPanelValid) panel.SetDirPower(savedPanelDirX, savedPanelDirY, savedPanelPower);
                        if (savedSubLightValid) panel.SetSubLight(savedSubLight);
                        panel.SetColorSample(savedCharaLightColor);
                    }

                    hs.infoLight.light.color = savedCharaLightColor;
                    hs.infoLight.light.intensity = savedCharaLightIntensity;
                    hs.infoLight.light.shadows = savedCharaLightShadows;
                    hs.infoLight.objCharaLight.transform.localRotation = savedCharaLightRot;
                    Logger.LogInfo($"[CHARALIGHT] バニラへ復元 ({reason}): 色={savedCharaLightColor} "
                                 + $"強度={savedCharaLightIntensity:F3}");
                }
                // Hシーンを抜けたあとは実体が無い。その場合は控えを捨てるだけでよい
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CHARALIGHT] 復元に失敗: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                charaLightSnapshotTaken = false;
            }
        }

        /// <summary>
        /// 明るさ補正を環境光とライトの両方へ掛け直す。スライダ操作から呼ぶ。
        /// </summary>
        private void ApplyBrightnessScale()
        {
            ApplySceneAmbient();
            ApplySceneLightScale();
        }

        /// <summary>
        /// 読めた環境光を RenderSettings へ流す。上書きの直前に必ずバニラ値を控える。
        /// </summary>
        private void ApplySceneAmbient()
        {
            if (ApplySceneAmbientLight == null || !ApplySceneAmbientLight.Value) return;
            if (!lastSceneAmbientValid) return;

            try
            {
                if (!ambientSnapshotTaken)
                {
                    savedAmbientMode = RenderSettings.ambientMode;
                    savedAmbientSky = RenderSettings.ambientSkyColor;
                    savedAmbientEquator = RenderSettings.ambientEquatorColor;
                    savedAmbientGround = RenderSettings.ambientGroundColor;
                    ambientSnapshotTaken = true;
                    Logger.LogInfo($"[AMBIENT] バニラ値を保存: mode={savedAmbientMode} " +
                                   $"sky={savedAmbientSky} equator={savedAmbientEquator} ground={savedAmbientGround}");
                }

                float k = EffectiveAmbientScale();   // v0.36.0.0: CMD補正 OFF・ADV 中は 1

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = ScaleColor(lastSceneAmbientSky, k);
                RenderSettings.ambientEquatorColor = ScaleColor(lastSceneAmbientEquator, k);
                RenderSettings.ambientGroundColor = ScaleColor(lastSceneAmbientGround, k);

                Logger.LogInfo($"[AMBIENT] 適用(倍率{k:F2}): sky={RenderSettings.ambientSkyColor} " +
                               $"equator={RenderSettings.ambientEquatorColor} " +
                               $"ground={RenderSettings.ambientGroundColor}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[AMBIENT] 適用に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// バニラの環境光へ戻す。控えていなければ何もしない。
        /// ※ RenderSettings はゲーム全体の設定なので、Hシーンを抜けるときは必ず通すこと。
        /// </summary>
        private static void RestoreVanillaAmbient(string reason)
        {
            if (!ambientSnapshotTaken) return;

            try
            {
                RenderSettings.ambientMode = savedAmbientMode;
                RenderSettings.ambientSkyColor = savedAmbientSky;
                RenderSettings.ambientEquatorColor = savedAmbientEquator;
                RenderSettings.ambientGroundColor = savedAmbientGround;
                Logger.LogInfo($"[AMBIENT] バニラへ復元 ({reason}): mode={savedAmbientMode} sky={savedAmbientSky}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[AMBIENT] 復元に失敗: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                ambientSnapshotTaken = false;
            }
        }

        private void CountObjects(IEnumerable<Studio.ObjectInfo> list,
                                  ref int nItem, ref int nChar, ref int nLight, ref int nFolder, ref int nOther)
        {
            foreach (Studio.ObjectInfo o in list)
            {
                if (o == null) continue;

                Studio.OIItemInfo item = o as Studio.OIItemInfo;
                if (item != null)
                {
                    nItem++;
                    if (item.child != null) CountObjects(item.child, ref nItem, ref nChar, ref nLight, ref nFolder, ref nOther);
                    continue;
                }

                Studio.OIFolderInfo folder = o as Studio.OIFolderInfo;
                if (folder != null)
                {
                    nFolder++;
                    if (folder.child != null) CountObjects(folder.child, ref nItem, ref nChar, ref nLight, ref nFolder, ref nOther);
                    continue;
                }

                if (o is Studio.OICharInfo) nChar++;
                else if (o is Studio.OILightInfo) nLight++;
                else nOther++;
            }
        }

        private void DumpObjectInfo(Studio.ObjectInfo o, int depth, ref int dumped)
        {
            if (o == null || dumped >= 8) return;

            string pad = new string(' ', depth * 2);
            Studio.ChangeAmount ca = o.changeAmount;
            string xform = (ca != null)
                ? $"pos={ca.pos} rot={ca.rot} scale={ca.scale}"
                : "(changeAmount NULL)";

            Studio.OIItemInfo item = o as Studio.OIItemInfo;
            if (item != null)
            {
                Logger.LogInfo($"[PROBE2]   {pad}Item key={o.dicKey} kind={o.kind} " +
                               $"group={item.group} category={item.category} no={item.no} " +
                               $"visible={o.visible} children={(item.child != null ? item.child.Count : 0)}");
                Logger.LogInfo($"[PROBE2]   {pad}     {xform}");
                dumped++;

                if (item.child != null)
                {
                    foreach (Studio.ObjectInfo c in item.child) DumpObjectInfo(c, depth + 1, ref dumped);
                }
                return;
            }

            Studio.OIFolderInfo folder = o as Studio.OIFolderInfo;
            if (folder != null)
            {
                Logger.LogInfo($"[PROBE2]   {pad}Folder key={o.dicKey} name='{folder.name}' " +
                               $"children={(folder.child != null ? folder.child.Count : 0)}  {xform}");
                dumped++;

                if (folder.child != null)
                {
                    foreach (Studio.ObjectInfo c in folder.child) DumpObjectInfo(c, depth + 1, ref dumped);
                }
                return;
            }

            Logger.LogInfo($"[PROBE2]   {pad}{o.GetType().Name} key={o.dicKey} kind={o.kind}  {xform}");
            dumped++;
        }

        // ==================== Harmony パッチ (v0.8.1.0) ====================
        // Studio.Info.LoadItemColorData が NullReferenceException を投げ、
        // LoadExcelDataCoroutine 全体が中断する（導入MODの ItemData_* の ColorDatas が null）。
        // その結果 Map_ / Light_ 以降が読まれず dicMapLoadInfo が空のままになり、
        // シーンのベースマップを解決できない。
        // 色情報は本プラグインで使わないため、例外だけを握り潰して後続を継続させる。
        [HarmonyPatch(typeof(Studio.Info), "LoadItemColorData", new[] { typeof(string), typeof(string) })]
        [HarmonyFinalizer]
        private static Exception Finalizer_LoadItemColorData(Exception __exception)
        {
            if (__exception != null)
            {
                Logger.LogWarning($"[PATCH] LoadItemColorData の例外を無視して継続: {__exception.Message}");
            }
            return null;   // 例外を抑止する
        }

        // ==================== HS2 Studio Map Editor の保存データ (v0.24.0.0) ====================
        // スタジオ用エディタ（StudioMapEditor/）がシーンに保存した編集を、本編で当てる。
        // 形式の定義は Shared/MapEditFormat.cs（エディタと同じファイルをリンクしている）。
        //
        // **アイテムのキー**: エントリはアイテムをシーンファイル上のキー（ObjectInfo.dicKey）で指す。
        // ところが CMD の解析は ObjectInfo.Load(_import: true) で読むので、ファイルのキーを読み捨てる
        // （本体は Studio.SetNewIndex で振り直すが、本編には Studio が無い）。子のアイテムは親の Load の中で
        // 読まれるので、外から先読みもできない。→ ObjectInfo.Load の入口で4バイト先読みして拾う。
        // 先頭の ReadInt32 が dicKey であることは IL で確認済み（_import でも読んでから捨てている）。
        // 前処理が効くのは CMD の解析中だけ（captureObjectKeys）。
        //
        // **データの取り出し**: シーン本体の後ろに ESF の塊がある。
        //   文字列 "KKEx"（長さ前置 0x04）/ int 版数（3）/ int 長さ / MessagePack: Dictionary<string, PluginData>
        // PluginData は [Key(0)] version, [Key(1)] data の配列形式。MessagePack は firstpass にある。

        private static bool captureObjectKeys;
        private static readonly Dictionary<Studio.ObjectInfo, int> fileKeyOf = new Dictionary<Studio.ObjectInfo, int>();

        [HarmonyPatch(typeof(Studio.ObjectInfo), "Load",
            new[] { typeof(BinaryReader), typeof(Version), typeof(bool), typeof(bool) })]
        [HarmonyPrefix]
        private static void Prefix_ObjectInfoLoad(Studio.ObjectInfo __instance, BinaryReader __0)
        {
            if (!captureObjectKeys || __0 == null || !__0.BaseStream.CanSeek) return;
            try
            {
                long pos = __0.BaseStream.Position;
                fileKeyOf[__instance] = __0.ReadInt32();
                __0.BaseStream.Position = pos;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[MAPEDIT] キーの先読みに失敗: {ex.Message}");
                captureObjectKeys = false;
            }
        }

        // 直前に解析したシーンPNGの、エディタの編集
        private HS2MapEdit.MapEditMapInfo lastMapEditMap;
        private List<HS2MapEdit.MapEditEntry> lastMapEditEntries = new List<HS2MapEdit.MapEditEntry>();
        private List<HS2MapEdit.MapEditClone> lastMapEditClones = new List<HS2MapEdit.MapEditClone>();   // v0.27.0.0: マップの中の物の複製
        private int mapEditItemApplied, mapEditItemMissed;

        /// <summary>シーンPNGからエディタのデータを読む。無ければ空のまま</summary>
        private void ReadMapEditData(string pngPath)
        {
            lastMapEditMap = null;
            lastMapEditEntries = new List<HS2MapEdit.MapEditEntry>();
            lastMapEditClones = new List<HS2MapEdit.MapEditClone>();
            mapEditItemApplied = mapEditItemMissed = 0;

            try
            {
                byte[] bytes = File.ReadAllBytes(pngPath);
                byte[] marker = { 0x04, (byte)'K', (byte)'K', (byte)'E', (byte)'x' };

                // 後ろから探し、版数と長さが筋の通るものを採る
                for (int at = bytes.Length - marker.Length - 8; at >= 0; at--)
                {
                    if (bytes[at] != marker[0] || bytes[at + 1] != marker[1] || bytes[at + 2] != marker[2]
                        || bytes[at + 3] != marker[3] || bytes[at + 4] != marker[4]) continue;
                    int ver = BitConverter.ToInt32(bytes, at + 5);
                    int len = BitConverter.ToInt32(bytes, at + 9);
                    if (ver != 3 || len <= 0 || at + 13 + len > bytes.Length) continue;

                    var block = new byte[len];
                    Array.Copy(bytes, at + 13, block, 0, len);
                    var root = MessagePack.MessagePackSerializer.Deserialize<object>(block) as System.Collections.IDictionary;
                    if (root == null || !root.Contains(HS2MapEdit.MapEditFormat.ExtendedDataId))
                    {
                        Logger.LogInfo("[MAPEDIT] エディタの編集なし");
                        return;
                    }

                    var pd = root[HS2MapEdit.MapEditFormat.ExtendedDataId] as System.Collections.IList;
                    if (pd == null || pd.Count < 2)
                    {
                        Logger.LogWarning("[MAPEDIT] PluginData の形が想定と違う。読まない");
                        return;
                    }
                    int version = Convert.ToInt32(pd[0]);
                    var errors = new List<string>();
                    HS2MapEdit.MapEditMapInfo map;
                    List<HS2MapEdit.MapEditEntry> entries;
                    if (!HS2MapEdit.MapEditFormat.FromData(version, pd[1] as System.Collections.IDictionary, out map, out entries, errors))
                    {
                        foreach (string e in errors) Logger.LogWarning($"[MAPEDIT] {e}。このシーンの編集は読まない");
                        return;
                    }
                    lastMapEditClones = HS2MapEdit.MapEditFormat.ClonesFromData(pd[1] as System.Collections.IDictionary, errors);
                    foreach (string e in errors) Logger.LogWarning($"[MAPEDIT] 壊れたエントリを飛ばした: {e}");

                    lastMapEditMap = map;
                    lastMapEditEntries = entries;
                    int mapCount = entries.Count(e => e.itemKey < 0);
                    Logger.LogInfo($"[MAPEDIT] エディタの編集 {entries.Count} 件（マップ {mapCount} 件 {map}、" +
                                   $"アイテム {entries.Count - mapCount} 件）" + (lastMapEditClones.Count > 0 ? $"、複製 {lastMapEditClones.Count} 個" : ""));
                    return;
                }
                Logger.LogInfo("[MAPEDIT] ESF のデータが無い");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[MAPEDIT] 読み込みに失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// マップのシーンに当てる。保存時のマップと違えば当てない。
        /// v0.26.0.0: unbatch が準備済みなら、位置・回転・拡縮を当てるノードの配下の静的バッチのものを先に外す
        /// （外さないと Transform を動かしても見た目が動かない）
        /// </summary>
        private void ApplyMapEditToMap(Studio.Info.MapLoadInfo mi, GameObject[] roots, HS2MapEdit.Unbatch.MapBundleSource unbatch)
        {
            List<HS2MapEdit.MapEditEntry> entries = lastMapEditEntries.Where(e => e.itemKey < 0).ToList();
            if (entries.Count == 0 && lastMapEditClones.Count == 0) return;

            var here = new HS2MapEdit.MapEditMapInfo { no = lastMapNo, name = mi.name ?? "", bundle = mi.bundlePath ?? "", asset = mi.fileName ?? "" };
            if (lastMapEditMap == null || !lastMapEditMap.SameMap(here))
            {
                Logger.LogWarning($"[MAPEDIT] マップが違う。保存時 {lastMapEditMap}、今 {here}。マップの編集 {entries.Count} 件" +
                                  (lastMapEditClones.Count > 0 ? $"・複製 {lastMapEditClones.Count} 個" : "") + "は当てない");
                return;
            }

            List<Transform> rootTs = roots.Where(r => r != null).Select(r => r.transform).ToList();
            int applied = 0, missed = 0, unbatched = 0;
            var unbatchErrors = new List<string>();
            bool canUnbatch = unbatch != null && unbatch.Status == HS2MapEdit.Unbatch.MapBundleSource.State.Ready;

            // v0.27.0.0: 複製を先に作る（編集には複製の中のノードへのものもある）。元の物が未編集のうちに、保存された順に写す。
            // 元が静的バッチなら先に外す（外せなければ作らない）
            int made = 0;
            foreach (HS2MapEdit.MapEditClone c in lastMapEditClones)
            {
                Transform src;
                string err;
                Transform t = HS2MapEdit.MapEditFormat.CreateClone(rootTs, c, null,
                    s => { if (canUnbatch) unbatched += unbatch.UnbatchSubtree(s, rootTs, null, unbatchErrors); }, out src, out err);
                if (t == null) Logger.LogWarning($"[MAPEDIT] 複製 '{c.name}' を作れない: {err}");
                else made++;
            }

            foreach (HS2MapEdit.MapEditEntry e in entries)
            {
                int failedAt;
                Transform t = HS2MapEdit.MapEditFormat.ResolveFromRoots(rootTs, e.names, e.dups, null, out failedAt);
                if (t == null)
                {
                    if (++missed <= 10) Logger.LogWarning($"[MAPEDIT] マップの中に見つからない: {e.PathText}（{failedAt + 1} 段目）");
                    continue;
                }
                if (canUnbatch && (e.flags & (HS2MapEdit.EditFlags.Position | HS2MapEdit.EditFlags.Rotation | HS2MapEdit.EditFlags.Scale)) != 0)
                    unbatched += unbatch.UnbatchSubtree(t, rootTs, null, unbatchErrors);
                HS2MapEdit.MapEditFormat.Apply(t, e);
                // v0.39.0.0: SME のライトのオン・オフ（Light の部品だけ）。どのライトを消したかを残す
                if ((e.flags & HS2MapEdit.EditFlags.Light) != 0)
                    Logger.LogInfo($"[MAPEDIT] マップのライトを{(e.lightOn ? "点けた" : "消した")}: {e.PathText}");
                applied++;
            }
            Logger.LogInfo($"[MAPEDIT] マップ {here}: {applied}/{entries.Count} 件を適用" + (missed > 10 ? $"（見つからない {missed} 件）" : "")
                           + (lastMapEditClones.Count > 0 ? $"、複製 {made}/{lastMapEditClones.Count} 個" : "")
                           + (unbatched > 0 ? $"（静的バッチから外した {unbatched} 個）" : ""));
            foreach (string err in unbatchErrors.Take(10)) Logger.LogWarning("[UNBATCH] " + err);
        }

        /// <summary>同じマップへの位置・回転・拡縮の編集があり、マップに静的バッチのものがあるか</summary>
        private bool NeedsUnbatch(Studio.Info.MapLoadInfo mi, GameObject[] roots)
        {
            var here = new HS2MapEdit.MapEditMapInfo { no = lastMapNo, name = mi.name ?? "", bundle = mi.bundlePath ?? "", asset = mi.fileName ?? "" };
            if (lastMapEditMap == null || !lastMapEditMap.SameMap(here)) return false;
            const HS2MapEdit.EditFlags moves = HS2MapEdit.EditFlags.Position | HS2MapEdit.EditFlags.Rotation | HS2MapEdit.EditFlags.Scale;
            // v0.27.0.0: 複製も、元が静的バッチなら外してから写すので準備が要る
            if (!lastMapEditEntries.Any(e => e.itemKey < 0 && (e.flags & moves) != 0) && lastMapEditClones.Count == 0) return false;
            return HS2MapEdit.Unbatch.MapBundleSource.HasStaticBatched(roots.Where(r => r != null).Select(r => r.transform));
        }

        /// <summary>エディタで「マップの焼き込み照明を外す」が立っていれば、このマップの全 Renderer のライトマップを外す</summary>
        private void ApplyNoLightmap(Studio.Info.MapLoadInfo mi, GameObject[] roots)
        {
            var here = new HS2MapEdit.MapEditMapInfo { no = lastMapNo, name = mi.name ?? "", bundle = mi.bundlePath ?? "", asset = mi.fileName ?? "" };
            if (lastMapEditMap == null || !lastMapEditMap.noLightmap || !lastMapEditMap.SameMap(here)) return;
            HS2MapEdit.Unbatch.LightmapToggle.Forget();   // 前に置いたマップの控え（もう要らない）を捨てる
            int n = HS2MapEdit.Unbatch.LightmapToggle.Disable(roots.Where(r => r != null).Select(r => r.transform));
            Logger.LogInfo($"[LIGHTMAP] マップ {here}: 焼き込み照明を外した（{n} 個）");
        }

        /// <summary>
        /// 生成したアイテムに当てる。生成直後（子のスタジオオブジェクトを付ける前）に呼ぶので、
        /// アイテムの中身だけを辿れる（スタジオ側はほかのスタジオオブジェクトを除外して数えている）
        /// </summary>
        private void ApplyMapEditToItem(Studio.ObjectInfo o, GameObject go)
        {
            if (lastMapEditEntries.Count == 0 || go == null) return;
            int key;
            if (!fileKeyOf.TryGetValue(o, out key)) return;

            foreach (HS2MapEdit.MapEditEntry e in lastMapEditEntries)
            {
                if (e.itemKey != key) continue;
                int failedAt;
                Transform t = HS2MapEdit.MapEditFormat.Resolve(go.transform, e.names, e.dups, null, out failedAt);
                if (t == null)
                {
                    if (++mapEditItemMissed <= 10)
                        Logger.LogWarning($"[MAPEDIT] アイテム '{go.name}'（キー {key}）の中に見つからない: {e.PathText}（{failedAt + 1} 段目）");
                    continue;
                }
                HS2MapEdit.MapEditFormat.Apply(t, e);
                mapEditItemApplied++;
            }
        }

        // ==================== 古い Map Controller のデータの変換 (v0.25.0.0) ====================
        // 配布先には Map Controller で作った古いシーンがある。Map Controller のデータは
        // 「並び順」と「ワールドでの移動量」で持っているので、マップを実際に読み込んだ状態でしか
        // 新しい形式（ローカルの絶対値）に直せない。CMD は本編でまさにその状態を作るので、ここで変換する。
        //   読み込み時: Map Controller のデータを当て（回転は値が 0 でないときだけ）、当てた結果を控える
        //   ボタン   : 控えた結果とエディタの編集を合わせ、元の PNG の拡張データだけを作り直して
        //              同じフォルダへ「元の名前_cmd.png」で書き出す（2026-10-13 作者 の指定）。元のファイルには触らない
        // 拡張データの組み直しは、スタジオが保存するときと同じ ExtendedSave の型と MessagePack を使う
        // （ほかのプラグインのデータは、スタジオで保存し直したときと同じように持ち越される）。

        private const string MapControllerId = "mikke.MapController";

        private class SceneConversion
        {
            public MapEditMapInfo map;
            public List<MapEditEntry> entries;   // 書き出すエントリ全部（変換したマップの編集＋エディタの編集）
            public List<MapEditClone> clones;    // エディタの複製（v0.27.0.0。そのまま持ち越す）
            public int fromMapController;         // Map Controller から変換したノードの数
            public int lost;                      // パスを作れなかったノードの数。1件でもあれば書き出さない
        }

        private readonly Dictionary<string, SceneConversion> sceneConversions =
            new Dictionary<string, SceneConversion>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// マップに Map Controller のデータとエディタの編集を当て終えた時点で呼ぶ。
        /// どちらも当て終わっているので、変えた項目の値は今の Transform を読めばよい
        /// </summary>
        private void RecordSceneConversion(Studio.Info.MapLoadInfo mi, GameObject[] roots)
        {
            string png = lastParsedPngPath;
            if (string.IsNullOrEmpty(png)) return;
            if (mapVisConverted.Count == 0) { sceneConversions.Remove(png); return; }

            List<Transform> rootTs = roots.Where(r => r != null).Select(r => r.transform).ToList();
            var here = new MapEditMapInfo { no = lastMapNo, name = mi.name ?? "", bundle = mi.bundlePath ?? "", asset = mi.fileName ?? "" };

            // ノードごとに、変えた項目を合わせる（Map Controller の分 ＋ エディタの分）
            var flagsOf = new Dictionary<Transform, EditFlags>();
            foreach (KeyValuePair<Transform, EditFlags> kv in mapVisConverted)
            {
                EditFlags f;
                flagsOf.TryGetValue(kv.Key, out f);
                flagsOf[kv.Key] = f | kv.Value;
            }

            var keep = new List<MapEditEntry>();   // 辿れなかったエディタのエントリはそのまま残す
            bool sameMap = lastMapEditMap != null && lastMapEditMap.SameMap(here);
            foreach (MapEditEntry e in lastMapEditEntries)
            {
                if (e.itemKey >= 0 || !sameMap) { keep.Add(e); continue; }
                int failedAt;
                Transform t = MapEditFormat.ResolveFromRoots(rootTs, e.names, e.dups, null, out failedAt);
                if (t == null) { keep.Add(e); continue; }
                EditFlags f;
                flagsOf.TryGetValue(t, out f);
                flagsOf[t] = f | e.flags;
            }

            var entries = new List<MapEditEntry>();
            int lost = 0;
            foreach (KeyValuePair<Transform, EditFlags> kv in flagsOf)
            {
                Transform t = kv.Key;
                string[] names;
                int[] dups;
                if (t == null || !MapEditFormat.TryBuildPathFromRoots(rootTs, t, null, out names, out dups)) { lost++; continue; }
                entries.Add(new MapEditEntry
                {
                    names = names, dups = dups, flags = kv.Value,
                    active = t.gameObject.activeSelf, pos = t.localPosition, rot = t.localRotation, scl = t.localScale
                });
            }
            entries.AddRange(keep);

            sceneConversions[png] = new SceneConversion { map = here, entries = entries, clones = lastMapEditClones, fromMapController = mapVisConverted.Count, lost = lost };
            Logger.LogInfo($"[MAPCONV] '{Path.GetFileName(png)}': Map Controller のデータ {mapVisConverted.Count} 件を変換できる" +
                           $"（書き出すエントリ {entries.Count} 件）。読み込みモードの「_cmd で書き出す」で保存できる" +
                           (lost > 0 ? $"（パスを作れなかったもの {lost} 件）" : ""));
        }

        /// <summary>シーンPNGの ESF の塊の位置。見つからなければ false</summary>
        private static bool FindEsfBlock(byte[] bytes, out int at, out int len)
        {
            at = -1;
            len = 0;
            for (int i = bytes.Length - 13; i >= 0; i--)
            {
                if (bytes[i] != 0x04 || bytes[i + 1] != (byte)'K' || bytes[i + 2] != (byte)'K'
                    || bytes[i + 3] != (byte)'E' || bytes[i + 4] != (byte)'x') continue;
                int ver = BitConverter.ToInt32(bytes, i + 5);
                int l = BitConverter.ToInt32(bytes, i + 9);
                if (ver != 3 || l <= 0 || i + 13 + l > bytes.Length) continue;
                at = i;
                len = l;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 変換した結果を入れたシーンPNGを「元の名前_cmd.png」で書き出す。
        /// 画像とシーン本体はバイト単位でそのまま、拡張データの塊だけを作り直す
        /// </summary>
        private void ExportConvertedScene(string pngPath)
        {
            SceneConversion conv;
            if (!sceneConversions.TryGetValue(pngPath, out conv)) return;
            if (conv.lost > 0)
            {
                Logger.LogWarning($"[MAPCONV] 変換できないノードが {conv.lost} 件ある。{Path.GetFileName(pngPath)} は書き出さない");
                return;
            }

            string outPath = Path.Combine(Path.GetDirectoryName(pngPath),
                                          Path.GetFileNameWithoutExtension(pngPath) + "_cmd.png");
            try
            {
                byte[] bytes = File.ReadAllBytes(pngPath);
                int at, len;
                if (!FindEsfBlock(bytes, out at, out len))
                {
                    Logger.LogWarning($"[MAPCONV] 拡張データが見つからない: {Path.GetFileName(pngPath)}。書き出さない");
                    return;
                }

                var block = new byte[len];
                Array.Copy(bytes, at + 13, block, 0, len);
                var dict = MessagePack.MessagePackSerializer.Deserialize<Dictionary<string, ExtensibleSaveFormat.PluginData>>(block);
                bool hadMc = dict.Remove(MapControllerId);

                var pd = new ExtensibleSaveFormat.PluginData { version = MapEditFormat.Version };
                foreach (KeyValuePair<string, object> kv in MapEditFormat.ToData(conv.map, conv.entries, conv.clones))
                    pd.data[kv.Key] = kv.Value;
                dict[MapEditFormat.ExtendedDataId] = pd;
                byte[] newBlock = MessagePack.MessagePackSerializer.Serialize(dict);

                int tailStart = at + 13 + len;
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write(bytes, 0, at);                 // PNG 本体とシーン本体はそのまま
                    bw.Write("KKEx");                       // ESF と同じ書き方（長さ前置の文字列）
                    bw.Write(3);
                    bw.Write(newBlock.Length);
                    bw.Write(newBlock);
                    if (tailStart < bytes.Length) bw.Write(bytes, tailStart, bytes.Length - tailStart);
                    bw.Flush();

                    bool overwrite = File.Exists(outPath);
                    File.WriteAllBytes(outPath, ms.ToArray());
                    Logger.LogInfo($"[MAPCONV] 書き出した: {Path.GetFileName(outPath)}" + (overwrite ? "（上書き）" : "") +
                                   $"  Map Controller の項目 {(hadMc ? "を外した" : "は無かった")}、エディタの編集 {conv.entries.Count} 件");
                }

                // 書き出したものを読み直して確かめる
                ReadMapEditData(outPath);
                Logger.LogInfo($"[MAPCONV] 確認: 書き出したファイルからエディタの編集 {lastMapEditEntries.Count} 件を読めた");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[MAPCONV] 書き出しに失敗: {ex.GetType().Name}: {ex.Message}");
                return;
            }

            // 一覧を読み直し、書き出したファイルを選ぶ
            RefreshScenePngList();
            int idx = scenePngList.FindIndex(e => string.Equals(e.path, outPath, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) selectedScenePngIndex = idx;
        }

        // ==================== シーン取り込み (v0.8.0.0) ====================
        // シーンPNGを解析し、各アイテムを実体化してHシーンへ配置する。
        // アセット取得は本体の CommonLib.LoadAsset を使う。
        // Sideloader のリダイレクトに乗るため、zipmod 内のアセットもそのまま取れる。

        private bool importRunning = false;

        /// <summary>設定フォルダからシーンPNGの実パスを解決する（サブフォルダも探す）。</summary>
        private string ResolveScenePngPath(string fileName)
        {
            try
            {
                string folder = SceneFolder.Value;
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;

                string direct = Path.Combine(folder, fileName);
                if (File.Exists(direct)) return direct;

                string[] found = Directory.GetFiles(folder, fileName, SearchOption.AllDirectories);
                return (found.Length > 0) ? found[0] : null;
            }
            catch (Exception ex)
            {
                Logger.LogError($"[CONFIG] シーンPNGのパス解決に失敗 ({fileName}): {ex.Message}");
                return null;
            }
        }

        // 直近に解析したシーンのベースマップ情報
        private int lastMapNo = -1;
        private Studio.ChangeAmount lastMapCa;

        // シーンPNGが記録しているスタジオの環境光（Trilight の3色）。
        // 読めなかった場合は valid=false のままで、RenderSettings には一切触らない。
        private bool lastSceneAmbientValid;
        private Color lastSceneAmbientSky, lastSceneAmbientEquator, lastSceneAmbientGround;

        /// <summary>
        /// v0.35.0.0: 設定の環境光3色（倍率を掛けた後の色）を倍率で割り戻し、明るさ補正の元の色にする。
        /// こうしておかないと、設定を読んだ後に環境光のスライダーを動かしたとき、
        /// シーン PNG の色に倍率を掛けた色で、保存した3色を上書きしてしまう。
        /// H シーンの環境光はもともと Trilight なので、元の色を差し替えても見え方は変わらない。
        /// ScaleColor は丸めないので、割り戻しても元に戻る
        /// </summary>
        private void RebaseSceneAmbientFromConfig(ScreenEffectData d)
        {
            float k = (AmbientScale != null) ? AmbientScale.Value : 1f;
            if (k < 0.01f) return;
            lastSceneAmbientSky = ScaleColor(d.envSky, 1f / k);
            lastSceneAmbientEquator = ScaleColor(d.envEquator, 1f / k);
            lastSceneAmbientGround = ScaleColor(d.envGround, 1f / k);
            lastSceneAmbientValid = true;
            Logger.LogInfo($"[AMBIENT] 明るさ補正の元の色を設定の環境光から取った（÷{k:F2}）: sky={lastSceneAmbientSky}");
        }

        // シーンが記録している色調整。環境光と同じ読み位置チェックで妥当性を担保する
        private bool lastSceneCgValid;
        private int lastSceneCgLut;
        private float lastSceneCgBlend, lastSceneCgSaturation, lastSceneCgBrightness, lastSceneCgContrast;

        /// <summary>
        /// v0.22.0.0: シーンPNGが記録している画面効果一式。読めていなければ null。
        /// **環境光と色調整は ApplySceneAmbient / ApplySceneColorGrading の担当**なので、
        /// ここから当てるのは Bloom / AO / DOF / Vignette / SSR / ReflectionProbe /
        /// Fog / SunShafts / 自己影 の9系統だけ。→ <see cref="ApplySceneScreenEffect"/>
        /// </summary>
        private ScreenEffectData lastSceneScreenEffect;

        /// <summary>
        /// v0.22.0.0: シーンPNGが記録しているスタジオのキャラライト
        /// （`Studio.CameraLightCtrl.LightInfo`）。→ <see cref="ApplySceneCharaLight"/>
        /// </summary>
        private bool lastSceneCharaLightValid;
        private Color lastSceneCharaLightColor = Color.white;
        private float lastSceneCharaLightIntensity, lastSceneCharaLightRotX, lastSceneCharaLightRotY;
        private bool lastSceneCharaLightShadow;

        // キャラライトのバニラ値。上書きの直前に一度だけ控える
        private static bool charaLightSnapshotTaken;
        private static Color savedCharaLightColor;
        private static float savedCharaLightIntensity;
        private static Quaternion savedCharaLightRot;
        private static LightShadows savedCharaLightShadows;
        // v0.23.0.0: 光源パネルの状態も控える（スライダーとサブライト）
        private static bool savedPanelValid, savedSubLightValid, savedSubLight;
        private static float savedPanelDirX, savedPanelDirY, savedPanelPower;

        // 本編 ColorGrading の元の値。最初に上書きする直前で1度だけ控える
        private class CgSnapshot
        {
            public object settings;
            public readonly List<string> names = new List<string>();
            public readonly List<object> values = new List<object>();
            public readonly List<bool> overrides = new List<bool>();

            // v0.21.2.0: PostProcessEffectSettings.active も控える。
            // **これを戻さないと、配置を初期化しても色調整が点いたままになる。**
            public bool hadActive;
            public bool activeCaptured;
        }

        /// <summary>
        /// `PostProcessEffectSettings.active` の読み書き。PPv2 の public フィールド。
        ///
        /// **効果は `active` が false だと、値を書いても一切反映されない。**
        /// バニラマップや本編用MODマップは ColorGrading を `active=1` で焼いているので
        /// 今まで気づかなかったが、[CMD] Blank Stage は全部オフで焼いてある。
        /// マップ側の既定に依存しないよう、こちらで明示的に立てる（2026-10-05 実測）。
        /// </summary>
        private static bool TryGetPPActive(object settings, out bool value)
        {
            value = false;
            if (settings == null) return false;
            FieldInfo f = settings.GetType().GetField("active",
                BindingFlags.Instance | BindingFlags.Public);
            if (f == null) return false;
            try { value = (bool)f.GetValue(settings); return true; }
            catch { return false; }
        }

        private static void SetPPActive(object settings, bool value)
        {
            if (settings == null) return;
            FieldInfo f = settings.GetType().GetField("active",
                BindingFlags.Instance | BindingFlags.Public);
            if (f == null) return;
            try { f.SetValue(settings, value); } catch { }
        }
        private static CgSnapshot cgSnapshot;

        // 触る項目。LDRモードで実効のあるものだけ。
        // tonemapper / toneCurve* / postExposure は HDR 専用なので含めない
        private static readonly string[] CgFields =
            { "ldrLutContribution", "saturation", "brightness", "contrast", "lift", "gamma", "gain" };

        // 生成したライトと「素の強度」。倍率スライダで掛け直すために控える。
        // Dictionary にすると UnityEngine.Object の等値比較が絡むので List にしてある
        // （破棄済みのオブジェクト同士が等しいと判定されうるため）。
        private struct SceneLightRef { public Light light; public float baseIntensity; }
        private static readonly List<SceneLightRef> sceneLights = new List<SceneLightRef>();

        // バニラの環境光。最初に上書きする直前で1度だけ控える
        private static bool ambientSnapshotTaken;
        private static UnityEngine.Rendering.AmbientMode savedAmbientMode;
        private static Color savedAmbientSky, savedAmbientEquator, savedAmbientGround;
        private Studio.Info.MapLoadInfo mapPending;

        private string lastParsedPngPath;

        // ==================== マップ内オブジェクトの編集状態 (v0.11.3.0) ====================
        // Studio上でマップ内オブジェクトを触った結果は MapController プラグイン
        // （mikke.MapController）がESFへ保存している。MessagePack内だが中身は平文。
        //
        // 書式は MapController.InfoNode.WriteToString のILで確定させた。
        //   § <Children.Count> % <Name> % <Dirty?1:0> % <Inactive?1:0> % NewPos % NewRot % NewScl
        // 先頭は深さではなく**子の数**。深さ優先の前順で並ぶので、そのまま木を再構成できる。
        //
        // **Dirty と Inactive は別物。**
        //   Dirty    = このノードにユーザーの変更があるか（移動でも非表示でも立つ）
        //   Inactive = 非表示かどうか。こちらが表示状態
        // v0.8.4.0〜v0.11.2.0 は Dirty を表示状態と誤認し、しかも反転して適用していたため
        // 「移動しただけで消していないオブジェクト」が消えていた。
        // 当時の検証シーンは Dirty が立つノードが全て Inactive でもあったため見抜けなかった。

        private class MapVisEntry
        {
            public int childCount;
            public string name;
            public bool dirty;
            public bool inactive;
            public Vector3 newPos;
            public Vector3 newRot;
            public Vector3 newScl;
        }

        private List<MapVisEntry> ParseMapVisibility()
        {
            var list = new List<MapVisEntry>();
            if (string.IsNullOrEmpty(lastParsedPngPath)) return list;

            try
            {
                string blob = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(lastParsedPngPath));
                int at = blob.IndexOf("mikke.MapController", StringComparison.Ordinal);
                if (at < 0)
                {
                    Logger.LogInfo("[MAPVIS] MapController のデータが無い（編集なし）");
                    return list;
                }

                var rx = new System.Text.RegularExpressions.Regex(
                    @"(\d+)%([^%]*)%([01])%([01])%([-\d.,eE+]*)%([-\d.,eE+]*)%([-\d.,eE+]*)");

                foreach (System.Text.RegularExpressions.Match m in rx.Matches(blob.Substring(at)))
                {
                    list.Add(new MapVisEntry
                    {
                        childCount = int.Parse(m.Groups[1].Value),
                        name = m.Groups[2].Value,
                        dirty = m.Groups[3].Value == "1",
                        inactive = m.Groups[4].Value == "1",
                        newPos = ParseVec3(m.Groups[5].Value),
                        newRot = ParseVec3(m.Groups[6].Value),
                        newScl = ParseVec3(m.Groups[7].Value)
                    });
                }

                int dirty = list.Count(e => e.dirty);
                int hidden = list.Count(e => e.dirty && e.inactive);
                Logger.LogInfo($"[MAPVIS] MapController エントリ {list.Count} 件" +
                               $"（変更あり {dirty} 件 / うち非表示 {hidden} 件）");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[MAPVIS] 解析に失敗: {ex.Message}");
            }

            return list;
        }

        /// <summary>
        /// "x,y,z" を Vector3 に。小数点は必ず '.'（',' はフィールド区切りに使われているため
        /// MapController 自身がロケール依存にできない）。
        /// </summary>
        private static Vector3 ParseVec3(string s)
        {
            if (string.IsNullOrEmpty(s)) return Vector3.zero;

            string[] p = s.Split(',');
            if (p.Length < 3) return Vector3.zero;

            float x, y, z;
            float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x);
            float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
            float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
            return new Vector3(x, y, z);
        }

        // v0.25.0.0: Map Controller のデータを当てた結果（ノードと、当てた項目）。エディタの形式への変換に使う
        private readonly List<KeyValuePair<Transform, EditFlags>> mapVisConverted = new List<KeyValuePair<Transform, EditFlags>>();

        /// <summary>
        /// エントリ列とUnity階層を並走させ、変更のあったノードに編集内容を適用する。
        /// MapController.InfoNode.TraverseOnLoad をそのまま写している（v0.25.0.0 から回転だけ本家と違う）。
        ///
        /// 適用時点でコンテナは原点・無回転・等倍なので、Space.World と絶対回転が
        /// Studio上と同じ意味になる。コンテナの移動はこの後なので子は追従する。
        /// </summary>
        private void ApplyMapVisibility(Transform t, List<MapVisEntry> entries, ref int idx,
                                        ref int applied, ref int mismatched)
        {
            if (t == null || idx >= entries.Count) return;

            MapVisEntry e = entries[idx++];

            // 本家は名前照合より先に適用する（対応付けは親がインデックスで済ませているため）
            if (e.dirty)
            {
                bool before = t.gameObject.activeSelf;

                // v0.25.0.0: 本家の不具合 #1 は再現しない。本家は Dirty なら必ず
                // rotation = Euler(NewRot) を当てるので、移動しただけのものの回転がワールドで 0 になり倒れる。
                // NewRot に値が入るのは回転を操作したときだけなので、0 でないときだけ当てる（構想 §4）。
                // 当てた項目は、エディタの形式へ変換するために控える（mapVisConverted）
                EditFlags flags = EditFlags.None;
                t.gameObject.SetActive(!e.inactive);         // 代入。Inactive=1 が非表示
                if (before != t.gameObject.activeSelf || e.inactive) flags |= EditFlags.Active;
                if (e.newPos != Vector3.zero) { t.Translate(e.newPos, Space.World); flags |= EditFlags.Position; }   // ワールド相対の移動
                if (e.newRot != Vector3.zero) { t.rotation = Quaternion.Euler(e.newRot); flags |= EditFlags.Rotation; } // ワールド回転の絶対値
                if (e.newScl != Vector3.zero) { t.localScale = t.localScale + e.newScl; flags |= EditFlags.Scale; }  // 加算デルタ
                if (flags != EditFlags.None) mapVisConverted.Add(new KeyValuePair<Transform, EditFlags>(t, flags));

                applied++;
                Logger.LogInfo($"[MAPVIS]   '{e.name}' active {before}→{t.gameObject.activeSelf}  " +
                               $"move={e.newPos}  rot={e.newRot}  scl+={e.newScl}");
            }

            if (e.name != t.name)
            {
                mismatched++;
                if (mismatched <= 5)
                    Logger.LogWarning($"[MAPVIS] 名前不一致: データ='{e.name}' 実際='{t.name}' — このサブツリーはスキップ");
                SkipSubtree(entries, ref idx, e.childCount);
                return;
            }

            // 子の数が違ったらサブツリー全体に触らない（本家と同じ判断）。
            // 以前はインデックスで丸めていたため、ズレたまま別のオブジェクトへ適用し得た。
            if (t.childCount != e.childCount)
            {
                mismatched++;
                if (mismatched <= 5)
                    Logger.LogWarning($"[MAPVIS] 子数不一致: '{e.name}' データ={e.childCount} 実際={t.childCount}" +
                                      " — このサブツリーはスキップ");
                SkipSubtree(entries, ref idx, e.childCount);
                return;
            }

            for (int i = 0; i < e.childCount; i++)
                ApplyMapVisibility(t.GetChild(i), entries, ref idx, ref applied, ref mismatched);
        }

        private void SkipSubtree(List<MapVisEntry> entries, ref int idx, int childCount)
        {
            for (int i = 0; i < childCount; i++) SkipOne(entries, ref idx);
        }

        private void SkipOne(List<MapVisEntry> entries, ref int idx)
        {
            if (idx >= entries.Count) return;
            int c = entries[idx++].childCount;
            SkipSubtree(entries, ref idx, c);
        }

        // ==================== カメラ操作の抑止 (v0.8.4.0) ====================
        // IMGUIのスライダーをドラッグすると、ゲーム側もマウスドラッグとして扱い
        // 画面が回ってしまう。UI上にマウスがある間、またはIMGUIが操作中の間は
        // カメラ制御コンポーネントを止める。
        // HS2のカメラ制御は BaseCameraControl / BaseCameraControl_Ver2 派生。

        private readonly List<Behaviour> suppressedCameras = new List<Behaviour>();
        private bool cameraSuppressed = false;

        private void UpdateCameraSuppression()
        {
            if (!isInHScene || !showUI) { RestoreCameras(); return; }

            // IMGUIはY反転座標。さらに v0.21.1.0 以降は GUI.matrix で s 倍しているので、
            // **矩形との突き合わせには 1/s した座標を使う。**
            // ここを素の Screen 座標のままにすると、倍率を変えた瞬間に
            // 「パネルの上にいるのにカメラが回る」ズレ方をする。
            Vector2 mp = GuiMousePosition();

            bool overUI = windowRect.Contains(mp)
                          || (showZipmodDropdown && zipmodDropdownRect.Contains(mp))
                          || padDragging                     // v0.30.0.0: パッドのドラッグ中（カーソルは押した位置に戻している）
                          || GUIUtility.hotControl != 0;   // ドラッグがUI外へ出ても掴んだままにする

            if (overUI) SuppressCameras();
            else RestoreCameras();
        }

        private void SuppressCameras()
        {
            if (cameraSuppressed) return;

            suppressedCameras.Clear();
            try
            {
                foreach (BaseCameraControl c in FindObjectsOfType<BaseCameraControl>())
                    if (c != null && c.enabled) { c.enabled = false; suppressedCameras.Add(c); }

                foreach (BaseCameraControl_Ver2 c in FindObjectsOfType<BaseCameraControl_Ver2>())
                    if (c != null && c.enabled) { c.enabled = false; suppressedCameras.Add(c); }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CAM] 抑止に失敗: {ex.Message}");
            }

            cameraSuppressed = true;
        }

        private void RestoreCameras()
        {
            if (!cameraSuppressed) return;

            foreach (Behaviour b in suppressedCameras)
                if (b != null) b.enabled = true;

            suppressedCameras.Clear();
            cameraSuppressed = false;
        }

        /// <summary>
        /// シーンPNGの追記領域（ExtensibleSaveFormat ブロック）から、MOD の GUID らしき
        /// 文字列を抜き出す。ブロックは MessagePack だが GUID は平文ASCIIで入っているため、
        /// パーサを書かずに拾える。ベースマップがどのMODのものかの特定に使う。
        /// </summary>
        /// <summary>
        /// ESFブロックから Sideloader が記録したベースマップのGUIDを取り出す。
        ///
        /// Studioで保存すると Sideloader が自分のセクションに
        ///   "mapInfoGUID" → "(Mas75) Genda Law Office"
        ///   "mapInfoAuthor" / "mapInfoWebsite" / "mapInfoName"
        /// を書く。**これがベースマップの唯一の確実な手掛かり。**
        /// MODマップは保存時にMOD内スロットへ戻されるため mapInfo.no は衝突しており
        /// （実測: slot 0 に122件）、番号だけでは絶対に特定できない。
        ///
        /// 値は MessagePack の fixstr / str8。#MAP_importer の33枚を実測した範囲では
        /// すべて fixstr だったが、念のため str8 も見る。
        /// キーの直後が値なので、長さプレフィクスを1バイト読むだけで済み
        /// MessagePackパーサは要らない。
        /// </summary>
        private string ExtractMapInfoGuid()
        {
            if (string.IsNullOrEmpty(lastParsedPngPath)) return null;

            try
            {
                byte[] all = File.ReadAllBytes(lastParsedPngPath);
                byte[] key = Encoding.ASCII.GetBytes("mapInfoGUID");

                int at = IndexOfBytes(all, key);
                if (at < 0)
                {
                    Logger.LogInfo("[IMPORT]   mapInfoGUID なし（ベースマップ未使用、またはバニラマップ）");
                    return null;
                }

                int p = at + key.Length;
                if (p >= all.Length) return null;

                int len;
                byte prefix = all[p];
                if (prefix >= 0xA0 && prefix <= 0xBF) { len = prefix & 0x1F; p += 1; }        // fixstr
                else if (prefix == 0xD9 && p + 1 < all.Length) { len = all[p + 1]; p += 2; }  // str8
                else
                {
                    Logger.LogWarning($"[IMPORT]   mapInfoGUID の値が未知の形式 (prefix=0x{prefix:X2})");
                    return null;
                }

                if (len <= 0 || p + len > all.Length) return null;

                string guid = Encoding.UTF8.GetString(all, p, len);
                Logger.LogInfo($"[IMPORT]   mapInfoGUID = '{guid}'");
                return guid;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[IMPORT]   mapInfoGUID の抽出に失敗: {ex.Message}");
                return null;
            }
        }

        private static int IndexOfBytes(byte[] haystack, byte[] needle)
        {
            int last = haystack.Length - needle.Length;
            for (int i = 0; i <= last; i++)
            {
                int j = 0;
                while (j < needle.Length && haystack[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        private HashSet<string> ExtractSceneGuids()
        {
            var found = new HashSet<string>();
            if (string.IsNullOrEmpty(lastParsedPngPath)) return found;

            try
            {
                byte[] all = File.ReadAllBytes(lastParsedPngPath);
                string latin = Encoding.GetEncoding(28591).GetString(all);

                int start = latin.IndexOf("KKEx", StringComparison.Ordinal);
                if (start < 0) { Logger.LogInfo("[IMPORT]   ESFブロック(KKEx)が見つからない"); return found; }

                int i = start;
                while (i < latin.Length)
                {
                    if (latin[i] < 0x20 || latin[i] > 0x7E) { i++; continue; }
                    int j = i;
                    while (j < latin.Length && latin[j] >= 0x20 && latin[j] <= 0x7E) j++;

                    string s = latin.Substring(i, j - i);
                    i = j;

                    // GUIDらしさ: ドット区切り・空白や引用符を含まない・長さ6〜80
                    if (s.Length >= 6 && s.Length <= 80 && s.IndexOf('.') > 0
                        && s.IndexOf(' ') < 0 && s.IndexOf('"') < 0
                        && !s.StartsWith("com.bepis") && !s.StartsWith("com.deathweasel"))
                    {
                        found.Add(s);
                    }
                }

                if (found.Count == 0)
                    Logger.LogInfo("[IMPORT]   シーンが参照するMOD GUID: 検出なし");
                else
                {
                    Logger.LogInfo($"[IMPORT]   シーンが参照するMOD GUID候補 ({found.Count}件): " +
                                   string.Join(", ", found.Take(12).Select(x => "'" + x + "'").ToArray()));
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[IMPORT]   GUID抽出に失敗: {ex.Message}");
            }

            return found;
        }

        /// <summary>
        /// 同一 slot に紐づくマップ候補を列挙する。
        /// バニラマップとMODマップで slot が衝突していないかの確認用。
        /// </summary>
        private void DumpMapCandidates(Studio.Info info, int slot)
        {
            try
            {
                if (studioSlotMap == null) studioSlotMap = BuildStudioSlotMap();

                List<KeyValuePair<int, string>> cands;
                if (!studioSlotMap.TryGetValue(slot, out cands))
                {
                    Logger.LogInfo($"[IMPORT]   slot={slot} に対応する MOD解決情報は無し（バニラマップと判断）");
                    return;
                }

                Logger.LogWarning($"[IMPORT]   ★ slot={slot} に MOD候補が {cands.Count} 件ある:");
                int shown = 0;
                foreach (KeyValuePair<int, string> c in cands)
                {
                    Studio.Info.MapLoadInfo m;
                    bool inMapTable = info.dicMapLoadInfo != null && info.dicMapLoadInfo.TryGetValue(c.Key, out m) && m != null;
                    string what = inMapTable
                        ? $"マップ '{info.dicMapLoadInfo[c.Key].name}' bundle='{info.dicMapLoadInfo[c.Key].bundlePath}'"
                        : "(マップ表に無い＝アイテム等)";
                    Logger.LogWarning($"[IMPORT]     local={c.Key} guid='{c.Value}'  {what}");
                    if (++shown >= 10) break;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[IMPORT]   候補列挙に失敗: {ex.Message}");
            }
        }

        // ==================== MOD の依存バンドル (v0.23.3.0) ====================
        // hooh 系のマップMODはテクスチャ等を別のバンドルに分け、manifest.xml の
        // <hs2-scene-dependency> と自前の AssetBundleManifest で依存を宣言している。
        // それを読むのは別プラグイン HS2_DependencyLoader で、
        //   BaseMap.ChangeAsync（本編）/ Map.LoadMap（スタジオ）/ AddObjectItem.GetLoadInfo（アイテム）
        // の Prefix で `Dependency.LoadDependency(bundlePath, manifest)` を呼び、依存バンドルを先に読ませている。
        // **CMD はどれも通らない**（シーンを SceneManager で直接読む）ので依存が読まれず、
        // マップの材質がテクスチャを見失っていた（[hooh] Gymnasium-J で壁・床がのっぺりし、
        // 床に別の面の絵が貼り付いたように見えた。光のデータはスタジオと全部一致、2026-10-12）。
        // → 同じ関数を型名で探して呼ぶ。スタジオとまったく同じ処理になる。
        //   バニラの manifest（abdata / studioNN / addNN）は呼ばない。**判定は向こうの GameHooks 側に
        //   あり、LoadDependency 自身は弾かない**ので、同じ正規表現（Cursed.IsCursedManifest）をここで写す。
        //   プラグインが無い環境では何もしない（その環境ではスタジオでも同じように崩れる）。
        //   読ませた依存バンドルは解放しない（スタジオも解放しない。二重読みは AssetBundleManager が防ぐ）

        private static MethodInfo depLoadMethod;
        private static bool depResolveTried;
        private static readonly System.Text.RegularExpressions.Regex VanillaManifestRx =
            new System.Text.RegularExpressions.Regex("abdata|add[0-9]+|studio[0-9]+",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static void LoadModDependencies(string bundlePath, string manifest, string tag)
        {
            if (string.IsNullOrEmpty(bundlePath) || string.IsNullOrEmpty(manifest)
                || manifest.Trim().Length == 0 || VanillaManifestRx.IsMatch(manifest)) return;

            if (!depResolveTried)
            {
                depResolveTried = true;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t;
                    try { t = a.GetType("IL_DependencyLoader.Dependency", false); }
                    catch { continue; }
                    if (t == null) continue;
                    depLoadMethod = t.GetMethod("LoadDependency", BindingFlags.Public | BindingFlags.Static,
                                                null, new[] { typeof(string), typeof(string) }, null);
                    if (depLoadMethod != null) break;
                }
                Logger.LogInfo(depLoadMethod != null
                    ? "[DEP] HS2_DependencyLoader を検出。MOD の依存バンドルを先に読む"
                    : "[DEP] HS2_DependencyLoader が無い。依存バンドルは読まない（hooh 系のマップは材質が崩れることがある）");
            }
            if (depLoadMethod == null) return;

            try
            {
                depLoadMethod.Invoke(null, new object[] { bundlePath, manifest });
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Logger.LogWarning($"[{tag}] 依存バンドルの読み込みに失敗 bundle='{bundlePath}' manifest='{manifest}': " +
                                  $"{inner.GetType().Name}: {inner.Message}");
            }
        }

        /// <summary>
        /// マップを生成する。マップは prefab ではなく <b>ストリームドシーンAssetBundle</b> なので
        /// LoadAsset では取れない（InvalidOperationException になる）。
        /// CommonLib.LoadAsset を一度呼んでバンドルをロードさせ、
        /// そのうえで Additive でシーンを読み、ルートをコンテナ配下へ移す。
        /// </summary>
        private IEnumerator SpawnMapSceneRoutine(Studio.Info.MapLoadInfo mi, Transform parent, Action<bool> onComplete)
        {
            // ① バンドルをロードさせる（シーンバンドルなので LoadAsset 自体は必ず失敗する）
            //    v0.23.3.0: その前に依存バンドル（テクスチャ等）を読ませる。スタジオの Map.LoadMap と同じ
            LoadModDependencies(mi.bundlePath, mi.manifest, "IMPORT");
            try
            {
                CommonLib.LoadAsset<GameObject>(mi.bundlePath, mi.fileName, false, mi.manifest);
            }
            catch (Exception ex)
            {
                Logger.LogInfo($"[IMPORT]   (想定内) LoadAsset は失敗: {ex.GetType().Name} — シーンとして読み直す");
            }

            // ② Additive でシーンをロードする
            HashSet<int> before = new HashSet<int>();
            for (int i = 0; i < SceneManager.sceneCount; i++) before.Add(SceneManager.GetSceneAt(i).handle);

            AsyncOperation op = null;
            try
            {
                op = SceneManager.LoadSceneAsync(mi.fileName, LoadSceneMode.Additive);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[IMPORT] マップのシーンロードに失敗 {ex.GetType().Name}: {ex.Message}");
            }

            if (op == null)
            {
                Logger.LogError($"[IMPORT] シーン '{mi.fileName}' をロードできなかった");
                if (onComplete != null) onComplete(false);
                yield break;
            }

            while (!op.isDone) yield return null;

            Scene loaded = default(Scene);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!before.Contains(s.handle)) { loaded = s; break; }
            }

            if (!loaded.IsValid() || !loaded.isLoaded)
            {
                Logger.LogError($"[IMPORT] マップシーンが見つからない: '{mi.fileName}'");
                if (onComplete != null) onComplete(false);
                yield break;
            }

            // ③ ルートをコンテナ配下へ移す
            GameObject[] roots = loaded.GetRootGameObjects();
            int moved = 0;
            foreach (GameObject r in roots)
            {
                if (r == null) continue;
                r.transform.SetParent(parent, true);
                moved++;
            }

            // マップのTransformは mapInfo.ca を持つが、通常は単位変換
            Logger.LogInfo($"[IMPORT] マップシーン '{loaded.name}' をロード（ルート {moved} 個をコンテナへ移動）");

            // Studio上でマップ内オブジェクトに加えた編集（表示/非表示・移動・回転・拡縮）を反映する
            mapVisConverted.Clear();
            List<MapVisEntry> vis = ParseMapVisibility();
            if (vis.Count > 0)
            {
                int idx = 0, applied = 0, mismatched = 0;

                // v0.23.2.0: **データのルートは1本とは限らない。** MapController はマップのシーンの
                // ルートを全部記録する（NODECOUNT 本）。hooh のマップは Bakery の残骸
                // '!ftraceLightmaps' が先頭に来て、本体の 'Map' は2本目になる。
                // 旧実装は先頭のルートだけを辿って終わっていたため、'Map' の下の編集が
                // 黙って全部捨てられていた（[hooh] Gymnasium-J で確認、2026-10-12）。
                // → データのルートを順に、同名のシーンのルートへ対応付けて全部辿る。
                //   同名のルートが複数あれば、まだ使っていないものを前から順に当てる。
                var used = new HashSet<GameObject>();
                int dataRoots = 0;
                var unmatched = new List<string>();
                while (idx < vis.Count)
                {
                    string rootName = vis[idx].name;
                    dataRoots++;

                    GameObject start = null;
                    foreach (GameObject r in roots)
                    {
                        if (r != null && !used.Contains(r) && r.name == rootName) { start = r; break; }
                    }

                    if (start == null)
                    {
                        // スタジオ側にだけあったルート（他プラグインが足したもの等）。このルートの分だけ飛ばす
                        unmatched.Add(rootName);
                        SkipOne(vis, ref idx);
                        continue;
                    }

                    used.Add(start);
                    ApplyMapVisibility(start.transform, vis, ref idx, ref applied, ref mismatched);
                }

                if (unmatched.Count > 0)
                    Logger.LogWarning($"[MAPVIS] 対応するルートが無いデータ {unmatched.Count} 本を飛ばした: " +
                                      $"{string.Join(", ", unmatched.Take(8).ToArray())}" +
                                      $"（シーンのルート: {string.Join(", ", roots.Where(r => r != null).Select(r => r.name).Take(8).ToArray())}）");
                Logger.LogInfo($"[MAPVIS] 編集内容を適用: {applied} 件（データのルート {dataRoots} 本）" +
                               (mismatched > 0 ? $"（不一致 {mismatched} 件はスキップ）" : ""));
            }

            // v0.26.0.0: 静的バッチのマップで位置・回転・拡縮の編集があれば、元のバンドルを準備してから当てる。
            // 初回はキャッシュ作り（Unity の再圧縮）で待つ。スタジオで作ってあれば共有（BepInEx/cache）
            HS2MapEdit.Unbatch.MapBundleSource unbatch = null;
            if (NeedsUnbatch(mi, roots))
            {
                string why;
                unbatch = HS2MapEdit.Unbatch.MapBundleSource.Create(mi.bundlePath, mi.fileName, s => Logger.LogInfo("[UNBATCH] " + s), out why);
                if (unbatch == null) Logger.LogWarning($"[UNBATCH] 静的バッチのものは動かせない（{why}）");
                else yield return unbatch.Prepare();
            }

            // v0.24.0.0: スタジオ用エディタの編集。Map Controller のデータより後に当てる（新しいほうが勝つ）
            ApplyMapEditToMap(mi, roots, unbatch);
            if (unbatch != null) unbatch.Dispose();

            // v0.26.0.0: マップの焼き込み照明を外す（エディタのマップ全体の設定）
            ApplyNoLightmap(mi, roots);

            // v0.25.0.0: Map Controller のデータがあったシーンは、変換した結果を控える（「_cmd で書き出す」用）
            RecordSceneConversion(mi, roots);

            if (onComplete != null) onComplete(true);
        }

        /// <summary>
        /// シーンのベースマップを生成してコンテナ配下に置く。
        /// マップはアイテムと別系統で、Studio上も別窓で管理される。
        /// 解決表は Info.dicMapLoadInfo（LoadExcelDataCoroutine の後半で読まれる）。
        /// </summary>
        private bool SpawnSceneMap(Studio.Info info, Transform parent)
        {
            if (lastMapNo < 0)
            {
                Logger.LogWarning("[IMPORT] マップ情報が無いためスキップ");
                return false;
            }

            try
            {
                if (info.dicMapLoadInfo == null || info.dicMapLoadInfo.Count == 0)
                {
                    Logger.LogWarning("[IMPORT] dicMapLoadInfo が空。マップを解決できない");
                    return false;
                }

                // シーンが参照しているMODのGUID集合（ESFブロックから平文抽出）
                HashSet<string> sceneGuids = ExtractSceneGuids();

                // Sideloader が明示的に記録しているベースマップのGUID。最も確実な手掛かり。
                string mapGuid = ExtractMapInfoGuid();

                Studio.Info.MapLoadInfo mi = null;

                if (studioSlotMap == null) studioSlotMap = BuildStudioSlotMap();

                List<KeyValuePair<int, string>> cands;
                bool hasCands = studioSlotMap.TryGetValue(lastMapNo, out cands);

                // --- 戦略0: mapInfoGUID と完全一致させる ---
                // ExtractSceneGuids() の「GUIDらしさ」判定（ドット必須・空白不可）は
                // 名前をそのままGUIDにしているMOD（例: (Mas75) Genda Law Office）を弾く。
                // 明示的な記録があるならそれを使う。
                if (!string.IsNullOrEmpty(mapGuid))
                {
                    // (a) 同一slotの候補から拾う
                    if (hasCands)
                    {
                        foreach (KeyValuePair<int, string> c in cands)
                        {
                            if (!string.Equals(c.Value, mapGuid, StringComparison.Ordinal)) continue;

                            Studio.Info.MapLoadInfo m0;
                            if (!info.dicMapLoadInfo.TryGetValue(c.Key, out m0) || m0 == null) continue;

                            mi = m0;
                            Logger.LogInfo($"[IMPORT] マップ解決(戦略0a): mapInfoGUID '{mapGuid}' → local {c.Key} '{mi.name}'");
                            break;
                        }
                    }

                    // (b) slotが合わない場合の保険。manifest で全走査する
                    if (mi == null)
                    {
                        foreach (KeyValuePair<int, Studio.Info.MapLoadInfo> kv in info.dicMapLoadInfo)
                        {
                            if (kv.Value == null) continue;
                            if (!string.Equals(kv.Value.manifest, mapGuid, StringComparison.Ordinal)) continue;

                            mi = kv.Value;
                            Logger.LogInfo($"[IMPORT] マップ解決(戦略0b): manifest一致 local={kv.Key} '{mi.name}'");
                            break;
                        }
                    }
                }

                // --- 戦略1: Sideloader の解決情報で slot → LocalSlot 変換し、
                //            かつシーンが参照しているGUIDのものだけ採る ---
                if (mi == null && hasCands)
                {
                    foreach (KeyValuePair<int, string> c in cands)
                    {
                        Studio.Info.MapLoadInfo m;
                        if (!info.dicMapLoadInfo.TryGetValue(c.Key, out m) || m == null) continue;  // マップでない
                        if (sceneGuids.Count > 0 && !string.IsNullOrEmpty(c.Value) && !sceneGuids.Contains(c.Value)) continue;

                        mi = m;
                        Logger.LogInfo($"[IMPORT] マップ解決(戦略1): slot {lastMapNo} → local {c.Key} guid='{c.Value}'");
                        break;
                    }
                }

                // --- 戦略2: dicMapLoadInfo を走査し、manifest がシーンのGUID集合に
                //            含まれるマップを探す（Sideloader注入分の manifest は zipmod GUID） ---
                if (mi == null && sceneGuids.Count > 0)
                {
                    var hits = new List<KeyValuePair<int, Studio.Info.MapLoadInfo>>();
                    foreach (var kv in info.dicMapLoadInfo)
                    {
                        if (kv.Value == null || string.IsNullOrEmpty(kv.Value.manifest)) continue;
                        if (sceneGuids.Contains(kv.Value.manifest))
                            hits.Add(new KeyValuePair<int, Studio.Info.MapLoadInfo>(kv.Key, kv.Value));
                    }

                    if (hits.Count == 1)
                    {
                        mi = hits[0].Value;
                        Logger.LogInfo($"[IMPORT] マップ解決(戦略2): manifest一致 local={hits[0].Key} " +
                                       $"manifest='{mi.manifest}' name='{mi.name}'");
                    }
                    else if (hits.Count > 1)
                    {
                        Logger.LogWarning($"[IMPORT] 戦略2: manifest一致が {hits.Count} 件あり一意に決まらない:");
                        foreach (var h in hits.Take(8))
                            Logger.LogWarning($"[IMPORT]     local={h.Key} name='{h.Value.name}' manifest='{h.Value.manifest}'");
                    }
                }

                // --- 戦略3: 素引き（バニラマップのときだけ） ---
                // mapInfoGUID があるのにここまで来た＝MODマップの解決に失敗している。
                // その状態で素引きすると、衝突しているslotの別マップを必ず掴む
                // （実例: slot 0 → バニラの『孤島』）。だからやらない。
                if (mi == null && string.IsNullOrEmpty(mapGuid))
                {
                    if (info.dicMapLoadInfo.TryGetValue(lastMapNo, out mi) && mi != null)
                        Logger.LogInfo($"[IMPORT] マップ解決(戦略3): バニラ no={lastMapNo}");
                }

                if (mi == null)
                {
                    if (!string.IsNullOrEmpty(mapGuid))
                    {
                        // 誤ったマップを黙って出すより、出さずに理由を言う方がマシ。
                        // アイテムの配置は従来どおり続行される。
                        Logger.LogError($"[IMPORT] ベースマップ '{mapGuid}' を解決できない。" +
                                        "該当MODが導入されているか確認してください（マップはスキップします）");
                        DumpMapCandidates(info, lastMapNo);
                    }
                    else
                    {
                        Logger.LogWarning($"[IMPORT] マップ no={lastMapNo} を解決できない " +
                                          $"(dicMapLoadInfo {info.dicMapLoadInfo.Count}件, sceneGuids {sceneGuids.Count}件)");
                    }
                    return false;
                }

                Logger.LogInfo($"[IMPORT] マップ: no={lastMapNo} name='{mi.name}' bundle='{mi.bundlePath}' file='{mi.fileName}' manifest='{mi.manifest}'");

                // 同じ slot の候補列挙は、解決できた後は騒がしいだけなのでデバッグ時のみ。
                // （MODマップは slot が衝突する。実測で slot 0 に122件）
                if (ShowDebugInfo.Value) DumpMapCandidates(info, lastMapNo);

                mapPending = mi;
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"[IMPORT] マップ生成に失敗 {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private void RunSceneImport(string pngPath)
        {
            if (importRunning || probeRunning)
            {
                Logger.LogWarning("[IMPORT] 既に実行中");
                return;
            }
            StartCoroutine(SceneImportRoutine(pngPath));
        }

        private IEnumerator SceneImportRoutine(string pngPath)
        {
            yield return StartCoroutine(SceneImportRoutine(pngPath, null, null));
        }

        /// <summary>
        /// v0.9.0.0: Config復元から呼べるよう、保存済みTransformを受け取れるようにした。
        /// savedTransform が null なら新規取り込み（既定座標）。
        /// </summary>
        private IEnumerator SceneImportRoutine(string pngPath, MapItemData savedTransform, Action<bool> onComplete)
        {
            importRunning = true;

            string label = Path.GetFileName(pngPath);
            Logger.LogInfo($"[IMPORT] ===== シーン取り込み開始: {label} =====");
            float importStarted = Time.realtimeSinceStartup;   // v0.29.3.0: 所要時間をログへ
            int importStartFrame = Time.frameCount;

            // ① アイテム解決表を用意する（初回のみ数秒）
            bool infoReady = false;
            yield return StartCoroutine(EnsureStudioInfoRoutine(r => infoReady = r));

            if (!infoReady)
            {
                Logger.LogError("[IMPORT] Studio.Info が利用不可のため中止");
                importRunning = false;
                if (onComplete != null) onComplete(false);
                yield break;
            }

            // ② PNGを解析
            List<Studio.ObjectInfo> roots = ProbeParseScenePng(pngPath);
            captureObjectKeys = false;   // 解析が途中で例外になっても前処理を残さない
            ReadMapEditData(pngPath);    // v0.24.0.0: スタジオ用エディタの編集

            // スタジオでマップだけ選んで何も置かずに保存すると objectCount=0 になる。
            // 背景として敷くだけなら正当な使い方なので、マップさえ読めていれば続行する。
            // （mapInfo の読み取りはオブジェクト0件でも実行済み）
            if (roots.Count == 0 && lastMapCa == null)
            {
                Logger.LogError("[IMPORT] オブジェクトもマップも取得できなかったため中止");
                importRunning = false;
                if (onComplete != null) onComplete(false);
                yield break;
            }

            if (roots.Count == 0)
                Logger.LogInfo("[IMPORT] オブジェクト0件。マップのみのシーンとして続行する");

            // ③ 親コンテナを作る。既存のTransform UIでシーン全体を動かせるようにするため、
            //    zipmodロード時と同じく原点・無回転・等倍で生成する。
            GameObject container = new GameObject($"HS2Importer_Scene_{Path.GetFileNameWithoutExtension(pngPath)}");
            container.transform.position = Vector3.zero;
            container.transform.rotation = Quaternion.identity;
            container.transform.localScale = Vector3.one;

            // ④ 実体化
            Studio.Info info = Singleton<Studio.Info>.Instance;
            int spawned = 0, failed = 0, skipped = 0, lights = 0;

            // ベースマップを先に置く（アイテムはこの上に載る）
            mapPending = null;
            bool mapOk = false;
            if (SpawnSceneMap(info, container.transform) && mapPending != null)
            {
                yield return StartCoroutine(SpawnMapSceneRoutine(mapPending, container.transform, r => mapOk = r));
            }
            yield return null;

            foreach (Studio.ObjectInfo o in roots)
            {
                SpawnObjectRecursive(o, container.transform, info, ref spawned, ref failed, ref skipped, ref lights);
                yield return null;   // ルート毎に1フレーム譲り、大規模シーンでの固まりを避ける
            }

            int itemEdits = lastMapEditEntries.Count(e => e.itemKey >= 0);
            if (itemEdits > 0)
                Logger.LogInfo($"[MAPEDIT] アイテム: {mapEditItemApplied}/{itemEdits} 件を適用" +
                               (mapEditItemMissed > 0 ? $"（見つからない {mapEditItemMissed} 件）" : ""));

            // ⑤ 既存のアイテム管理に載せる（Transform UI / 保存の対象になる）
            StudioMapItem item = new StudioMapItem
            {
                zipmodFileName = label,
                modName = label,
                isScenePng = true,
                loadedBundle = null,
                position = (savedTransform != null)
                    ? new Vector3(savedTransform.posX, savedTransform.posY, savedTransform.posZ)
                    : Vector3.zero,
                rotationY = (savedTransform != null) ? savedTransform.rotationY : 0f,
                scale = (savedTransform != null && savedTransform.scale > 0.001f) ? savedTransform.scale : 1f,
                containerObject = container
            };
            item.rootObjects.Add(container);
            loadedItems.Add(item);
            // 読み込んだ直後は、そのまま座標調整に移れるよう単独選択にする。
            // 設定名はここでは落とさない（一部追加が対応を壊すかはユーザーの判断）
            if (!isConfigLoading) SelectOnly(item);

            ApplyItemTransform(item);
            RebindStaticBatchRoot(item, "IMPORT");

            Logger.LogInfo($"[IMPORT] 完了: マップ={(mapOk ? "OK" : "なし")}, 生成={spawned}, " +
                           $"ライト={lights}, 失敗={failed}, 非対応={skipped}" +
                           $"  所要 {Time.realtimeSinceStartup - importStarted:F2}秒 / {Time.frameCount - importStartFrame} フレーム");

            // ライトを置いたのに光らない場合、レイヤーが合っていない可能性がある。
            // cullingMask と突き合わせられるよう、取り込んだ側のレイヤーも出す
            if (lights > 0) DumpContainerLayers(container.transform);

            // シーンが記録している環境光と色調整を流す。スタジオ側も同じ3色を
            // RenderSettings へ代入しているだけなので、これで土台が揃う。
            // 色調整はバニラマップ用のLUTを外さないとトーンカーブが揃わない。
            //
            // **v0.21.0.0: これは「シーンPNGを新規に読み込んだとき」の機能。**
            // 保存済み設定の復元中で、その設定が画面効果を持っているなら当てない。
            // 設定の保存値のほうが正本で、復元の最後に ApplyScreenEffect が当てる。
            // 画面効果を持たない旧設定(v2以前)の復元では、従来どおりここが効く。
            //
            // **v0.22.0.0: 画面効果もここで当てる。** スタジオで編集した Bloom / AO /
            // DOF / Vignette / SSR / 反射 / Fog / サンシャフト / 自己影 はPNGに
            // 記録されているので、そのまま実体へ流す。順序は環境光・色調整のあと。
            //
            // **v0.28.2.0: 設定を読み込んだ（保存した）あとの追加読み込みでも、設定の値を優先する。**
            // 設定が持っている項目は PNG で上書きしない。持っていない項目だけ PNG の値を当てる
            bool keepFx = suppressSceneGrading || (!isConfigLoading && configHasScreenEffect);
            bool keepLight = suppressSceneGrading || (!isConfigLoading && configHasCharaLight);
            if (!keepFx)
            {
                ApplySceneAmbient();
                ApplySceneColorGrading();
                ApplySceneScreenEffect();
            }
            if (!keepLight) ApplySceneCharaLight();
            if (!isConfigLoading && (keepFx || keepLight))
                Logger.LogInfo($"[CONFIG] 設定 '{CurrentConfigName}' の値を優先。シーンの" +
                               (keepFx ? "環境光・色調整・画面効果" : "") + (keepFx && keepLight ? "と" : "") +
                               (keepLight ? "キャラライト" : "") + "は当てない");

            // 1件目ならバニラマップを隠す（zipmodロードと同じ扱い）
            if (!isConfigLoading && loadedItems.Count == 1)
            {
                SetVanillaMapVisible(false);
                SetVanillaAmbientLight(false);
            }

            importRunning = false;
            if (onComplete != null) onComplete(true);
        }

        // ==================== シーン内ライトの実体化 (v0.14.0.0) ====================
        // `Studio.AddObjectLight.Load` の写経。ただし**スタジオ専用の処理は意図的に外してある**。
        //
        //   除外したもの（踏むとHシーンでは落ちる、または無意味）
        //     GuideObjectManager.Add / GuideObject 各種  … 操作ギズモ
        //     Studio.AddInfo / AddObjectCtrlInfo / AddNode / AddCtrlInfo … スタジオの管理台帳
        //     OCILight.SetDrawTarget                     … GuideObjectManager.drawLightLine を踏む
        //
        // `OCILight` インスタンスも作らない。`ObjectCtrlInfo` 派生で
        // スタジオに登録される前提の型なので、必要な代入だけ直接書く。
        //
        // 値の流し込みは `OCILight.Update()` と同じ。`SetDrawTarget` を除く6項目は
        // すべて Light への素の代入だった（IL確認済み）。

        /// <summary>
        /// ライトを1灯生成する。生成できなければ null。
        ///
        /// MOD由来のライト（Hooah/Aura2 の no=10〜18）はここで弾かれる。
        /// あちらは `HooahPlugin.Start` が `GetCurrentGameMode() == Studio` で
        /// 打ち切られるため、Hシーンでは `dicLightLoadInfo` に登録されておらず、
        /// そもそも Aura2 のランタイム自体が立ち上がっていない。
        /// </summary>
        private GameObject SpawnSceneLight(Studio.OILightInfo li, Studio.Info info)
        {
            Studio.Info.LightLoadInfo def = null;
            if (info == null || info.dicLightLoadInfo == null
                || !info.dicLightLoadInfo.TryGetValue(li.no, out def) || def == null)
            {
                Logger.LogInfo($"[LIGHT] 未対応のライト no={li.no}（解決表に無い）。" +
                               "MOD由来のライトはHシーンでは生成できない");
                return null;
            }

            GameObject go = null;
            try
            {
                // アイテムと同じ取り方。Studio.Utility.LoadAsset は clone:true の薄いラッパ
                GameObject prefab = CommonLib.LoadAsset<GameObject>(def.bundlePath, def.fileName, false, def.manifest);
                if (prefab == null)
                {
                    Logger.LogWarning($"[LIGHT] アセット取得失敗 no={li.no} " +
                                      $"bundle='{def.bundlePath}' file='{def.fileName}' manifest='{def.manifest}'");
                    return null;
                }

                go = UnityEngine.Object.Instantiate(prefab);
                go.name = string.IsNullOrEmpty(def.name) ? def.fileName : def.name;

                // OCILight.light と同じ取り方。**Light はプレハブの子にぶら下がっていることがある**
                Light l = go.GetComponentInChildren<Light>();
                if (l == null)
                {
                    Logger.LogWarning($"[LIGHT] Light コンポーネントが見つからない no={li.no} '{go.name}'");
                    UnityEngine.Object.Destroy(go);
                    return null;
                }

                // --- cullingMask: AddObjectLight.Load の switch をそのまま写す ---
                // ジャンプテーブルを実読した結果 case 0(All) は XOR なし
                int before = l.cullingMask;
                int tgt = (int)def.target;                     // 0=All, 1=Chara, 2=Map
                if (tgt == 1) l.cullingMask ^= LayerMask.GetMask("Map", "MapNoShadow");
                else if (tgt == 2) l.cullingMask ^= LayerMask.GetMask("Chara");

                // --- OCILight.Update() の6項目（SetDrawTarget は除外）---
                l.color = li.color;
                l.intensity = li.intensity;
                l.range = li.range;
                l.spotAngle = li.spotAngle;
                l.enabled = li.enable;
                l.shadows = li.shadow ? LightShadows.Soft : LightShadows.None;

                // LightColor は目印メッシュの材質を染めるだけのもの。
                // Awake は自分の直列化済み renderer しか見ないので安全
                Studio.LightColor lc = go.GetComponent<Studio.LightColor>();
                if (lc != null) lc.color = li.color;

                // スタジオ用の目印メッシュ（球・円錐）はHシーンには要らない
                int hidden = 0;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    r.enabled = false;
                    hidden++;
                }

                // 倍率の掛け直しに備えて素の強度を控えてから掛ける
                sceneLights.Add(new SceneLightRef { light = l, baseIntensity = li.intensity });
                float lk = EffectiveLightScale();   // v0.36.0.0: CMD補正 OFF・ADV 中は 1
                l.intensity = li.intensity * lk;

                Logger.LogInfo($"[LIGHT] 生成 no={li.no} '{go.name}' target={def.target} type={l.type}");
                Logger.LogInfo($"[LIGHT]   cullingMask 0x{before:X} ({DescribeLayerMask(before)})" +
                               (before != l.cullingMask
                                   ? $" → 0x{l.cullingMask:X} ({DescribeLayerMask(l.cullingMask)})"
                                   : "  ※XORなし"));
                Logger.LogInfo($"[LIGHT]   intensity={l.intensity:F2}" +
                               (Math.Abs(lk - 1f) > 0.001f ? $"(素{li.intensity:F2}×{lk:F2})" : "") +
                               $" range={l.range:F1} " +
                               $"spotAngle={l.spotAngle:F1} enabled={l.enabled} shadows={l.shadows}");

                if (ShowDebugInfo.Value)
                {
                    var names = new List<string>();
                    foreach (Component c in go.GetComponentsInChildren<Component>(true))
                        if (c != null && !(c is Transform)) names.Add(c.GetType().Name);
                    Logger.LogInfo($"[LIGHT]   構成: {string.Join(", ", names.ToArray())}" +
                                   $"  （目印メッシュ {hidden} 個を非表示）");
                }

                return go;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[LIGHT] 生成に失敗 no={li.no} {ex.GetType().Name}: {ex.Message}");
                if (go != null) UnityEngine.Object.Destroy(go);
                return null;
            }
        }

        /// <summary>
        /// 取り込んだオブジェクトがどのレイヤーに乗っているかを数える。
        ///
        /// ライトの `cullingMask` がこのレイヤーを含んでいなければ、
        /// 生成が正しくても一切照らされない。「光らない」ときに
        /// レイヤーが原因かどうかを即断するために出す。
        /// </summary>
        private void DumpContainerLayers(Transform container)
        {
            try
            {
                var hist = new Dictionary<int, int>();
                foreach (Renderer r in container.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    int layer = r.gameObject.layer;
                    int n;
                    hist[layer] = hist.TryGetValue(layer, out n) ? n + 1 : 1;
                }

                if (hist.Count == 0)
                {
                    Logger.LogInfo("[LIGHT] コンテナ内にレンダラが無い");
                    return;
                }

                var parts = new List<string>();
                foreach (var kv in hist)
                {
                    string ln = LayerMask.LayerToName(kv.Key);
                    parts.Add($"{(string.IsNullOrEmpty(ln) ? kv.Key.ToString() : ln)}({kv.Key})={kv.Value}");
                }
                Logger.LogInfo($"[LIGHT] 取り込んだレンダラのレイヤー内訳: {string.Join(", ", parts.ToArray())}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[LIGHT] レイヤー内訳の取得に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// ObjectInfo を再帰的に実体化する。
        /// changeAmount は親からの相対値なので、SetParent(worldPositionStays:false) の後に
        /// localPosition / localEulerAngles / localScale として適用する。
        /// </summary>
        private void SpawnObjectRecursive(Studio.ObjectInfo o, Transform parent, Studio.Info info,
                                          ref int spawned, ref int failed, ref int skipped, ref int lights)
        {
            if (o == null) return;

            GameObject go = null;
            Studio.OIItemInfo item = o as Studio.OIItemInfo;
            Studio.OIFolderInfo folder = o as Studio.OIFolderInfo;

            if (item != null)
            {
                Studio.Info.ItemLoadInfo li;
                string note;

                if (TryResolveItemLoadInfo(info, item, out li, out note))
                {
                    try
                    {
                        // v0.23.3.0: スタジオの AddObjectItem.GetLoadInfo と同じく、依存バンドルを先に読ませる
                        LoadModDependencies(li.bundlePath, li.manifest, "IMPORT");
                        GameObject prefab = CommonLib.LoadAsset<GameObject>(li.bundlePath, li.fileName, false, li.manifest);
                        if (prefab != null)
                        {
                            go = UnityEngine.Object.Instantiate(prefab);
                            go.name = string.IsNullOrEmpty(li.name) ? li.fileName : li.name;
                            spawned++;
                        }
                        else
                        {
                            failed++;
                            Logger.LogWarning($"[IMPORT] アセット取得失敗 bundle='{li.bundlePath}' file='{li.fileName}' manifest='{li.manifest}'");
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Logger.LogWarning($"[IMPORT] 生成失敗 '{li.fileName}' {ex.GetType().Name}: {ex.Message}");
                    }
                }
                else
                {
                    failed++;
                    Logger.LogWarning($"[IMPORT] 未解決 {item.group}/{item.category}/{item.no} — スキップ");
                }
            }
            else if (folder != null)
            {
                // フォルダは空のGameObjectで階層だけ再現する
                go = new GameObject(string.IsNullOrEmpty(folder.name) ? "Folder" : folder.name);
            }
            else
            {
                Studio.OILightInfo lightInfo = o as Studio.OILightInfo;

                if (lightInfo != null && SpawnSceneLights != null && SpawnSceneLights.Value)
                {
                    go = SpawnSceneLight(lightInfo, info);
                    if (go != null) lights++;
                    else skipped++;
                }
                else
                {
                    // Camera / Route / Char は未対応。ライトも設定でオフなら素通し
                    skipped++;
                    if (lightInfo == null)
                        Logger.LogInfo($"[IMPORT] 未対応のオブジェクト: {o.GetType().Name} (kind={o.kind})");
                }
            }

            Transform childParent = parent;

            if (go != null)
            {
                go.transform.SetParent(parent, false);

                Studio.ChangeAmount ca = o.changeAmount;
                if (ca != null)
                {
                    go.transform.localPosition = ca.pos;
                    go.transform.localEulerAngles = ca.rot;
                    go.transform.localScale = ca.scale;

                    // v0.24.1.0: **スタジオの拡縮は「ワールドでの大きさ」。** GuideObject.LateUpdate が毎フレーム
                    //   localScale = localScale ÷ lossyScale × changeAmount.scale
                    // として親の拡縮を打ち消している（calcScale。OCIItem/OCIFolder.OnLoadAttach が子に true を立てる。
                    // 例外はパーティクルを並べるアイテムの子だけ。CMD では判定できないので扱わない）。
                    // 旧実装はローカルにそのまま入れていたため、拡縮したテーブルにぶら下げた椅子まで
                    // テーブルの拡縮が掛かっていた（2026-10-13 作者 報告）。
                    // 生成の時点では CMD のコンテナは等倍なので、打ち消すのは親のアイテム・フォルダの拡縮だけ。
                    // シーン全体の拡縮（ApplyItemTransform）は後から全体に掛かる。
                    if (parent != null && parent.parent != null)
                    {
                        Vector3 ps = parent.lossyScale;
                        Vector3 s = ca.scale;
                        go.transform.localScale = new Vector3(
                            Mathf.Abs(ps.x) > 1e-6f ? s.x / ps.x : s.x,
                            Mathf.Abs(ps.y) > 1e-6f ? s.y / ps.y : s.y,
                            Mathf.Abs(ps.z) > 1e-6f ? s.z / ps.z : s.z);
                    }
                }

                go.SetActive(o.visible);

                // v0.24.1.0: 子のぶら下げ先はスタジオと同じく childRoot（プレハブに ItemComponent.childRoot が
                // あればそこ、無ければルート）。AddObjectItem.Load と OCIItem.OnLoadAttach の写し
                Studio.ItemComponent ic = item != null ? go.GetComponent<Studio.ItemComponent>() : null;
                childParent = ic != null && ic.childRoot != null ? ic.childRoot : go.transform;

                // v0.24.0.0: スタジオ用エディタの編集。子のスタジオオブジェクトを付ける前に当てる
                if (item != null) ApplyMapEditToItem(o, go);
            }

            if (item != null && item.child != null)
            {
                foreach (Studio.ObjectInfo c in item.child)
                    SpawnObjectRecursive(c, childParent, info, ref spawned, ref failed, ref skipped, ref lights);
            }
            else if (folder != null && folder.child != null)
            {
                foreach (Studio.ObjectInfo c in folder.child)
                    SpawnObjectRecursive(c, childParent, info, ref spawned, ref failed, ref skipped, ref lights);
            }
        }

        private void RefreshScenePngList()
        {
            ClearScenePngThumbnails();
            scenePngList.Clear();
            selectedScenePngIndex = -1;

            string folder = SceneFolder.Value;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                Logger.LogWarning($"[SCENE] Scene PNG フォルダが未設定または存在しません: '{folder}'");
                return;
            }

            try
            {
                foreach (string f in Directory.GetFiles(folder, "*.png", SearchOption.AllDirectories))
                {
                    scenePngList.Add(new ScenePngEntry { path = f, fileName = Path.GetFileName(f) });
                }
                Logger.LogInfo($"[SCENE] Found {scenePngList.Count} scene PNG files in {folder}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[SCENE] フォルダ走査に失敗: {ex.Message}");
            }
        }

        private void ClearScenePngThumbnails()
        {
            foreach (ScenePngEntry e in scenePngList)
            {
                if (e.thumbnail != null)
                {
                    UnityEngine.Object.Destroy(e.thumbnail);
                    e.thumbnail = null;
                }
            }
        }

        // ==================== zipmod プルダウン ====================

        private void DrawZipmodDropdown(int windowID)
        {
            PanelContentBackground();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Filter:", GUILayout.Width(45));
            filterText = GUILayout.TextField(filterText);
            if (GUILayout.Button("×", GUILayout.Width(26))) filterText = "";
            GUILayout.EndHorizontal();

            List<string> shown = string.IsNullOrEmpty(filterText)
                ? zipmodList
                : zipmodList.Where(x => x.ToLower().Contains(filterText.ToLower())).ToList();

            GUILayout.Label($"{shown.Count} / {zipmodList.Count}");

            zipmodDropdownScroll = GUILayout.BeginScrollView(zipmodDropdownScroll);
            foreach (string name in shown)
            {
                int index = zipmodList.IndexOf(name);
                if (GUILayout.Toggle(index == selectedZipmodIndex, name, GUI.skin.button))
                {
                    if (selectedZipmodIndex != index)
                    {
                        selectedZipmodIndex = index;
                        showZipmodDropdown = false;
                    }
                }
            }
            GUILayout.EndScrollView();

            if (GUILayout.Button("Close", GUILayout.Height(24))) showZipmodDropdown = false;

            GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }

        // ==================== 最小JSONユーティリティ ====================
        // v0.6.7.0: Unity の JsonUtility は BepInEx でランタイムロードされたアセンブリ内の型を
        // 解決できず、ToJson() が "{}" を返すことが実機で確認された（v0.6.6.0で保存した設定
        // ファイルが 2バイトの "{}" になっていた）。JsonUtility への依存を外し自前で読み書きする。

        private static string JsonEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";

            StringBuilder sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        // ロケールに左右されないよう必ず InvariantCulture で書く
        private static string JsonFloat(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string SerializeConfig(MapConfig config)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"configVersion\": \"{JsonEscape(config.configVersion)}\",");
            sb.AppendLine($"  \"pluginVersion\": \"{JsonEscape(config.pluginVersion)}\",");
            sb.AppendLine($"  \"savedAt\": \"{JsonEscape(config.savedAt)}\",");
            sb.AppendLine($"  \"itemCount\": {config.itemCount},");
            sb.AppendLine($"  \"vanillaMapVisible\": {(config.vanillaMapVisible ? "true" : "false")},");
            sb.AppendLine($"  \"vanillaAmbientLight\": {(config.vanillaAmbientLight ? "true" : "false")},");
            // v0.35.0.0: 明るさ補正
            if (config.hasBrightness)
            {
                sb.AppendLine($"  \"ambientScale\": {JsonFloat(config.ambientScale)},");
                sb.AppendLine($"  \"lightScale\": {JsonFloat(config.lightScale)},");
            }
            if (config.hasShadowScale) sb.AppendLine($"  \"shadowScale\": {JsonFloat(config.shadowScale)},");   // v0.37.0.0

            // v0.21.0.0: 画面効果。取得できなかったときはキーごと書かない
            // （旧形式と同じ扱いになり、読み込み側でシーンPNG由来が効く）
            if (config.hasScreenEffect) AppendScreenEffectJson(sb, config.screenEffect);
            // v0.23.0.0: キャラライト。取れなかったときはキーごと書かない
            if (config.hasCharaLight) AppendCharaLightJson(sb, config.charaLight);
            // v0.28.0.0: 元のマップの編集。版数と中身を分けて持つ（中身はエディタの保存形式のまま）
            if (config.mapEdit != null)
            {
                sb.Append("  \"mapEdit\": ");
                AppendJsonValue(sb, new Dictionary<string, object> { ["version"] = config.mapEditVersion, ["data"] = config.mapEdit }, 1);
                sb.AppendLine(",");
            }

            sb.AppendLine("  \"loadedMaps\": [");

            for (int i = 0; i < config.loadedMaps.Count; i++)
            {
                MapItemData m = config.loadedMaps[i];
                sb.AppendLine("    {");
                sb.AppendLine($"      \"type\": \"{JsonEscape(string.IsNullOrEmpty(m.type) ? "zipmod" : m.type)}\",");
                sb.AppendLine($"      \"zipmodFileName\": \"{JsonEscape(m.zipmodFileName)}\",");
                sb.AppendLine($"      \"guid\": \"{JsonEscape(m.guid)}\",");
                sb.AppendLine($"      \"modName\": \"{JsonEscape(m.modName)}\",");
                sb.AppendLine($"      \"posX\": {JsonFloat(m.posX)},");
                sb.AppendLine($"      \"posY\": {JsonFloat(m.posY)},");
                sb.AppendLine($"      \"posZ\": {JsonFloat(m.posZ)},");
                sb.AppendLine($"      \"rotationY\": {JsonFloat(m.rotationY)},");
                sb.AppendLine($"      \"scale\": {JsonFloat(m.scale)}");
                sb.AppendLine(i < config.loadedMaps.Count - 1 ? "    }," : "    }");
            }

            sb.AppendLine("  ]");
            sb.Append("}");
            return sb.ToString();
        }

        /// <summary>
        /// 素の型（辞書・配列・文字列・真偽・数）の木を JSON にする（v0.28.0.0、マップの編集用）。
        /// 名前の並びのような短い配列は1行に、辞書と辞書の配列は字下げして書く
        /// </summary>
        private static void AppendJsonValue(StringBuilder sb, object v, int depth)
        {
            string pad = new string(' ', depth * 2), inner = new string(' ', depth * 2 + 2);
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { sb.Append('"').Append(JsonEscape((string)v)).Append('"'); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is float) { sb.Append(JsonFloat((float)v)); return; }
            if (v is double) { sb.Append(((double)v).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (v is int || v is long || v is short || v is byte || v is uint) { sb.Append(Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture)); return; }
            var dict = v as IDictionary;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (DictionaryEntry kv in dict)
                {
                    sb.Append(inner).Append('"').Append(JsonEscape(Convert.ToString(kv.Key, CultureInfo.InvariantCulture))).Append("\": ");
                    AppendJsonValue(sb, kv.Value, depth + 1);
                    sb.Append(++i < dict.Count ? ",\n" : "\n");
                }
                sb.Append(pad).Append('}');
                return;
            }
            var list = v as IList;
            if (list != null)
            {
                bool nested = false;
                foreach (object o in list) if (o is IDictionary || (o is IList && !(o is string))) { nested = true; break; }
                if (!nested)
                {
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++) { if (i > 0) sb.Append(", "); AppendJsonValue(sb, list[i], depth + 1); }
                    sb.Append(']');
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < list.Count; i++)
                {
                    sb.Append(inner);
                    AppendJsonValue(sb, list[i], depth + 1);
                    sb.Append(i < list.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(pad).Append(']');
                return;
            }
            sb.Append('"').Append(JsonEscape(Convert.ToString(v, CultureInfo.InvariantCulture))).Append('"');
        }

        /// <summary>JsonNode を素の型（Dictionary / List / string / double）に戻す。MapEditFormat.FromData に渡す用（v0.28.0.0）</summary>
        private static object JsonToPlain(JsonNode n)
        {
            if (n == null) return null;
            if (n.Obj != null)
            {
                var d = new Dictionary<string, object>();
                foreach (KeyValuePair<string, JsonNode> kv in n.Obj) d[kv.Key] = JsonToPlain(kv.Value);
                return d;
            }
            if (n.Arr != null) return n.Arr.Select(JsonToPlain).ToList();
            if (n.Str != null) return n.Str;
            if (n.IsNum) return n.Num;
            return null;
        }

        private class JsonNode
        {
            public Dictionary<string, JsonNode> Obj;
            public List<JsonNode> Arr;
            public string Str;
            public double Num;
            public bool IsNum;

            public string GetStr(string key)
            {
                JsonNode n;
                if (Obj != null && Obj.TryGetValue(key, out n) && n != null && n.Str != null) return n.Str;
                return "";
            }

            public float GetFloat(string key, float fallback)
            {
                JsonNode n;
                if (Obj != null && Obj.TryGetValue(key, out n) && n != null && n.IsNum) return (float)n.Num;
                return fallback;
            }

            /// <summary>入れ子のオブジェクト。無ければ null（v0.21.0.0 で追加）</summary>
            public JsonNode GetObj(string key)
            {
                JsonNode n;
                if (Obj != null && Obj.TryGetValue(key, out n) && n != null && n.Obj != null) return n;
                return null;
            }

            public List<JsonNode> GetArr(string key)
            {
                JsonNode n;
                if (Obj != null && Obj.TryGetValue(key, out n) && n != null && n.Arr != null) return n.Arr;
                return new List<JsonNode>();
            }
        }

        private static void JsonSkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static string JsonParseString(string s, ref int i)
        {
            StringBuilder sb = new StringBuilder();
            if (i >= s.Length || s[i] != '"') return "";
            i++;

            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                    switch (s[i])
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 < s.Length)
                            {
                                int code;
                                if (int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber,
                                                 CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                }
                                i += 4;
                            }
                            break;
                        default: sb.Append(s[i]); break;
                    }
                }
                else
                {
                    sb.Append(s[i]);
                }
                i++;
            }

            if (i < s.Length) i++;  // 閉じ引用符
            return sb.ToString();
        }

        private static JsonNode JsonParse(string s, ref int i)
        {
            JsonSkipWs(s, ref i);
            if (i >= s.Length) return null;

            char c = s[i];

            if (c == '{')
            {
                i++;
                JsonNode node = new JsonNode { Obj = new Dictionary<string, JsonNode>() };
                JsonSkipWs(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return node; }

                while (i < s.Length)
                {
                    JsonSkipWs(s, ref i);
                    string key = JsonParseString(s, ref i);
                    JsonSkipWs(s, ref i);
                    if (i < s.Length && s[i] == ':') i++;
                    node.Obj[key] = JsonParse(s, ref i);
                    JsonSkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; }
                    break;
                }
                return node;
            }

            if (c == '[')
            {
                i++;
                JsonNode node = new JsonNode { Arr = new List<JsonNode>() };
                JsonSkipWs(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return node; }

                while (i < s.Length)
                {
                    node.Arr.Add(JsonParse(s, ref i));
                    JsonSkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; }
                    break;
                }
                return node;
            }

            if (c == '"') return new JsonNode { Str = JsonParseString(s, ref i) };
            if (c == 't') { i += 4; return new JsonNode { Num = 1, IsNum = true }; }
            if (c == 'f') { i += 5; return new JsonNode { Num = 0, IsNum = true }; }
            if (c == 'n') { i += 4; return new JsonNode(); }

            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' ||
                                    s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            double d;
            double.TryParse(s.Substring(start, i - start), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out d);
            return new JsonNode { Num = d, IsNum = true };
        }

        private static MapConfig DeserializeConfig(string json)
        {
            MapConfig config = new MapConfig();
            if (string.IsNullOrEmpty(json)) return config;

            int i = 0;
            JsonNode root = JsonParse(json, ref i);
            if (root == null || root.Obj == null) return config;

            config.configVersion = root.GetStr("configVersion");
            config.pluginVersion = root.GetStr("pluginVersion");
            config.savedAt = root.GetStr("savedAt");

            // キーが無い旧形式と false を区別する必要があるため、三値で受ける。
            // JsonParse は true/false を IsNum の 1/0 として読むのでこれで足りる。
            float vm = root.GetFloat("vanillaMapVisible", -1f);
            config.hasVanillaMapState = (vm >= 0f);
            config.vanillaMapVisible = (vm > 0.5f);

            float va = root.GetFloat("vanillaAmbientLight", -1f);
            config.hasVanillaAmbientState = (va >= 0f);
            config.vanillaAmbientLight = (va > 0.5f);

            // v0.35.0.0: 明るさ補正。両方そろっているときだけ持つ扱い（旧形式は今の倍率のまま）
            float asc = root.GetFloat("ambientScale", -1f);
            float lsc = root.GetFloat("lightScale", -1f);
            if (asc > 0f && lsc > 0f)
            {
                config.hasBrightness = true;
                config.ambientScale = Mathf.Clamp(asc, 0.1f, 3f);
                config.lightScale = Mathf.Clamp(lsc, 0.1f, 3f);
            }
            // v0.37.0.0: 影の倍率
            float ssc = root.GetFloat("shadowScale", -1f);
            if (ssc >= 0f)
            {
                config.hasShadowScale = true;
                config.shadowScale = Mathf.Clamp01(ssc);
            }

            // v0.21.0.0: 画面効果。キーが無い旧形式では hasScreenEffect が false のままになり、
            // 読み込み側はシーンPNG由来の環境光・色調整を従来どおり適用する
            JsonNode fx = root.GetObj("screenEffect");
            if (fx != null)
            {
                config.hasScreenEffect = true;
                config.screenEffect = ParseScreenEffect(fx);
            }

            // v0.23.0.0: キャラライト。キーが無い設定ではシーンPNG由来が効く
            JsonNode cl = root.GetObj("charaLight");
            if (cl != null)
            {
                config.hasCharaLight = true;
                config.charaLight = ParseCharaLight(cl);
            }

            // v0.28.0.0: 元のマップの編集
            JsonNode me = root.GetObj("mapEdit");
            if (me != null)
            {
                config.mapEditVersion = (int)me.GetFloat("version", MapEditFormat.Version);
                config.mapEdit = JsonToPlain(me.GetObj("data")) as Dictionary<string, object>;
            }

            foreach (JsonNode n in root.GetArr("loadedMaps"))
            {
                if (n == null || n.Obj == null) continue;

                string t = n.GetStr("type");
                config.loadedMaps.Add(new MapItemData
                {
                    // type が無い旧形式は zipmod とみなす（後方互換）
                    type = string.IsNullOrEmpty(t) ? "zipmod" : t,
                    zipmodFileName = n.GetStr("zipmodFileName"),
                    guid = n.GetStr("guid"),
                    modName = n.GetStr("modName"),
                    posX = n.GetFloat("posX", 0f),
                    posY = n.GetFloat("posY", 0f),
                    posZ = n.GetFloat("posZ", 0f),
                    rotationY = n.GetFloat("rotationY", 0f),
                    scale = n.GetFloat("scale", 1f)
                });
            }

            config.itemCount = config.loadedMaps.Count;
            return config;
        }

        // ---- 画面効果の JSON 入出力 (v0.21.0.0) ----
        // Color は既存の TryParseJsonColor と同じ {"r":..,"g":..,"b":..,"a":..} 形式に合わせる。

        private static string JsonColor(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{{ \"r\": {0}, \"g\": {1}, \"b\": {2}, \"a\": {3} }}", c.r, c.g, c.b, c.a);
        }

        private static string JsonF(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string JsonB(bool v) { return v ? "true" : "false"; }

        private static void AppendScreenEffectJson(StringBuilder sb, ScreenEffectData d)
        {
            sb.AppendLine("  \"screenEffect\": {");
            sb.AppendLine($"    \"bloomEnable\": {JsonB(d.bloomEnable)},");
            sb.AppendLine($"    \"bloomIntensity\": {JsonF(d.bloomIntensity)},");
            sb.AppendLine($"    \"bloomThreshold\": {JsonF(d.bloomThreshold)},");
            sb.AppendLine($"    \"bloomSoftKnee\": {JsonF(d.bloomSoftKnee)},");
            sb.AppendLine($"    \"bloomClamp\": {JsonB(d.bloomClamp)},");
            sb.AppendLine($"    \"bloomDiffusion\": {JsonF(d.bloomDiffusion)},");
            sb.AppendLine($"    \"bloomColor\": {JsonColor(d.bloomColor)},");
            sb.AppendLine($"    \"aoEnable\": {JsonB(d.aoEnable)},");
            sb.AppendLine($"    \"aoIntensity\": {JsonF(d.aoIntensity)},");
            sb.AppendLine($"    \"aoThickness\": {JsonF(d.aoThickness)},");
            sb.AppendLine($"    \"aoColor\": {JsonColor(d.aoColor)},");
            sb.AppendLine($"    \"dofEnable\": {JsonB(d.dofEnable)},");
            sb.AppendLine($"    \"dofFocalSize\": {JsonF(d.dofFocalSize)},");
            sb.AppendLine($"    \"dofAperture\": {JsonF(d.dofAperture)},");
            sb.AppendLine($"    \"cgActive\": {d.cgActive},");
            sb.AppendLine($"    \"cgKind\": {d.cgKind},");
            sb.AppendLine($"    \"cgBlend\": {JsonF(d.cgBlend)},");
            sb.AppendLine($"    \"cgSaturation\": {JsonF(d.cgSaturation)},");
            sb.AppendLine($"    \"cgBrightness\": {JsonF(d.cgBrightness)},");
            sb.AppendLine($"    \"cgContrast\": {JsonF(d.cgContrast)},");
            sb.AppendLine($"    \"fogEnable\": {JsonB(d.fogEnable)},");
            sb.AppendLine($"    \"fogExcludeFarPixels\": {JsonB(d.fogExcludeFarPixels)},");
            sb.AppendLine($"    \"fogHeight\": {JsonF(d.fogHeight)},");
            sb.AppendLine($"    \"fogHeightDensity\": {JsonF(d.fogHeightDensity)},");
            sb.AppendLine($"    \"fogDensity\": {JsonF(d.fogDensity)},");
            sb.AppendLine($"    \"fogColor\": {JsonColor(d.fogColor)},");
            sb.AppendLine($"    \"sunShaftsEnable\": {JsonB(d.sunShaftsEnable)},");
            sb.AppendLine($"    \"sunThreshold\": {JsonColor(d.sunThreshold)},");
            sb.AppendLine($"    \"sunColor\": {JsonColor(d.sunColor)},");
            sb.AppendLine($"    \"sunMaxRadius\": {JsonF(d.sunMaxRadius)},");
            sb.AppendLine($"    \"sunBlurRadius\": {JsonF(d.sunBlurRadius)},");
            sb.AppendLine($"    \"sunIntensity\": {JsonF(d.sunIntensity)},");
            sb.AppendLine($"    \"envSky\": {JsonColor(d.envSky)},");
            sb.AppendLine($"    \"envEquator\": {JsonColor(d.envEquator)},");
            sb.AppendLine($"    \"envGround\": {JsonColor(d.envGround)},");
            sb.AppendLine($"    \"rpEnable\": {JsonB(d.rpEnable)},");
            sb.AppendLine($"    \"rpKind\": {d.rpKind},");
            sb.AppendLine($"    \"rpIntensity\": {JsonF(d.rpIntensity)},");
            sb.AppendLine($"    \"vignetteEnable\": {JsonB(d.vignetteEnable)},");
            sb.AppendLine($"    \"vignetteIntensity\": {JsonF(d.vignetteIntensity)},");
            sb.AppendLine($"    \"ssr\": {JsonB(d.ssr)},");
            sb.AppendLine($"    \"selfShadow\": {JsonB(d.selfShadow)}");
            sb.AppendLine("  },");
        }

        // ---- キャラライトの JSON 入出力 (v0.23.0.0) ----

        private static void AppendCharaLightJson(StringBuilder sb, CharaLightData d)
        {
            Quaternion q = d.rotation;
            sb.AppendLine("  \"charaLight\": {");
            sb.AppendLine($"    \"color\": {JsonColor(d.color)},");
            sb.AppendLine($"    \"intensity\": {JsonF(d.intensity)},");
            sb.AppendLine($"    \"rotation\": {{ \"x\": {JsonF(q.x)}, \"y\": {JsonF(q.y)}, \"z\": {JsonF(q.z)}, \"w\": {JsonF(q.w)} }},");
            sb.AppendLine($"    \"shadow\": {JsonB(d.shadow)},");
            sb.AppendLine($"    \"subLight\": {JsonB(d.subLight)}");
            sb.AppendLine("  },");
        }

        private static CharaLightData ParseCharaLight(JsonNode n)
        {
            CharaLightData d = new CharaLightData();
            d.color = NodeColor(n, "color", Color.white);
            d.intensity = n.GetFloat("intensity", 1f);
            JsonNode r = n.GetObj("rotation");
            if (r != null)
            {
                Quaternion q = new Quaternion(r.GetFloat("x", 0f), r.GetFloat("y", 0f),
                                              r.GetFloat("z", 0f), r.GetFloat("w", 1f));
                // 手で壊された値で NaN の回転を作らない
                float len = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                d.rotation = len > 1e-4f
                    ? new Quaternion(q.x / len, q.y / len, q.z / len, q.w / len)
                    : Quaternion.identity;
            }
            d.shadow = NodeBool(n, "shadow", true);
            d.subLight = NodeBool(n, "subLight", true);
            return d;
        }

        private static Color NodeColor(JsonNode n, string key, Color fallback)
        {
            JsonNode c = n.GetObj(key);
            if (c == null) return fallback;
            return new Color(c.GetFloat("r", fallback.r), c.GetFloat("g", fallback.g),
                             c.GetFloat("b", fallback.b), c.GetFloat("a", fallback.a));
        }

        private static bool NodeBool(JsonNode n, string key, bool fallback)
        {
            // JsonParse は true/false を数値 1/0 として読む
            return n.GetFloat(key, fallback ? 1f : 0f) > 0.5f;
        }

        private static ScreenEffectData ParseScreenEffect(JsonNode n)
        {
            ScreenEffectData d = new ScreenEffectData();
            if (n == null) return d;

            d.bloomEnable = NodeBool(n, "bloomEnable", false);
            d.bloomIntensity = n.GetFloat("bloomIntensity", 0f);
            d.bloomThreshold = n.GetFloat("bloomThreshold", 0f);
            d.bloomSoftKnee = n.GetFloat("bloomSoftKnee", 0f);
            d.bloomClamp = NodeBool(n, "bloomClamp", false);
            d.bloomDiffusion = n.GetFloat("bloomDiffusion", 0f);
            d.bloomColor = NodeColor(n, "bloomColor", Color.white);

            d.aoEnable = NodeBool(n, "aoEnable", false);
            d.aoIntensity = n.GetFloat("aoIntensity", 0f);
            d.aoThickness = n.GetFloat("aoThickness", 0f);
            d.aoColor = NodeColor(n, "aoColor", Color.black);

            d.dofEnable = NodeBool(n, "dofEnable", false);
            d.dofFocalSize = n.GetFloat("dofFocalSize", 0f);
            d.dofAperture = n.GetFloat("dofAperture", 0f);

            d.cgActive = (int)n.GetFloat("cgActive", -1f);   // 記録が無ければ -1 のまま＝触らない
            d.cgKind = (int)n.GetFloat("cgKind", 0f);
            d.cgBlend = n.GetFloat("cgBlend", 0f);
            d.cgSaturation = n.GetFloat("cgSaturation", 0f);
            d.cgBrightness = n.GetFloat("cgBrightness", 0f);
            d.cgContrast = n.GetFloat("cgContrast", 0f);

            d.fogEnable = NodeBool(n, "fogEnable", false);
            d.fogExcludeFarPixels = NodeBool(n, "fogExcludeFarPixels", false);
            d.fogHeight = n.GetFloat("fogHeight", 0f);
            d.fogHeightDensity = n.GetFloat("fogHeightDensity", 0f);
            d.fogDensity = n.GetFloat("fogDensity", 0f);
            d.fogColor = NodeColor(n, "fogColor", Color.gray);

            d.sunShaftsEnable = NodeBool(n, "sunShaftsEnable", false);
            d.sunThreshold = NodeColor(n, "sunThreshold", Color.gray);
            d.sunColor = NodeColor(n, "sunColor", Color.white);
            d.sunMaxRadius = n.GetFloat("sunMaxRadius", 0f);
            d.sunBlurRadius = n.GetFloat("sunBlurRadius", 0f);
            d.sunIntensity = n.GetFloat("sunIntensity", 0f);

            d.envSky = NodeColor(n, "envSky", Color.gray);
            d.envEquator = NodeColor(n, "envEquator", Color.gray);
            d.envGround = NodeColor(n, "envGround", Color.gray);

            d.rpEnable = NodeBool(n, "rpEnable", false);
            d.rpKind = (int)n.GetFloat("rpKind", 0f);
            d.rpIntensity = n.GetFloat("rpIntensity", 0f);

            d.vignetteEnable = NodeBool(n, "vignetteEnable", false);
            d.vignetteIntensity = n.GetFloat("vignetteIntensity", 0f);

            d.ssr = NodeBool(n, "ssr", false);
            d.selfShadow = NodeBool(n, "selfShadow", false);
            return d;
        }

        // ==================== バニラ画面効果の保存・復元 (v0.21.0.0) ====================
        // 根拠は `ScreenEffect.SetEffectSetting()` の IL。あれは
        // `load○○Value` を実体へ流し込むだけの関数だった。
        //
        //   **適用**: `load○○Value` を書いて `SetEffectSetting()` を1回呼ぶ。
        //             バニラ自身の経路に乗るので、
        //               BloomValue.clamp → ParameterOverride.overrideState
        //               ColorGradingValue.blend → PostProcessVolume(color).weight
        //             といった癖を自前で再現しなくて済む。
        //   **取得**: 実体から読む。**バニラのUIは `load○○Value` を書かず実体を直接いじる**ので、
        //             保存時にあれを読んでも編集内容が入っていない。
        //
        // `ScreenEffect` 型と `○○Value` 型は public。private なのは実体を保持する
        // フィールドだけなので、そこだけリフレクションで掴めば後は型付きで触れる。
        //
        // **マップがポストプロセスのボリュームを持っていないと `ScreenEffect.Init()` は
        // 何もせず抜ける**（processVolume == null で early return）。その環境では
        // 実体が全部 null になるので、保存も復元も黙って諦める。

        private static FieldInfo seBloom, seAo, seDof, seVignette, seSsr, seFog,
                                 seSunShafts, seColorGrading, seReflectionProbe, seVolumeColor;
        private static FieldInfo seLdBloom, seLdAo, seLdDof, seLdColor, seLdFog,
                                 seLdSunShafts, seLdEnv, seLdRp, seLdVignet, seLdSsr, seLdSelfShadow;
        private static bool seFieldsResolved, seResolveTried;

        private static FieldInfo SeField(string name)
        {
            FieldInfo f = typeof(ScreenEffect).GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) Logger.LogWarning($"[FX] ScreenEffect.{name} が見つからない");
            return f;
        }

        private static bool ResolveScreenEffectFields()
        {
            if (seResolveTried) return seFieldsResolved;
            seResolveTried = true;
            try
            {
                seBloom = SeField("bloom"); seAo = SeField("ao"); seDof = SeField("dof");
                seVignette = SeField("vignette"); seSsr = SeField("ssr"); seFog = SeField("fog");
                seSunShafts = SeField("sunShafts"); seColorGrading = SeField("colorGrading");
                seReflectionProbe = SeField("reflectionProbe"); seVolumeColor = SeField("processVolumeColor");

                seLdBloom = SeField("loadBloomValue"); seLdAo = SeField("loadAmbientValue");
                seLdDof = SeField("loadDoFValue"); seLdColor = SeField("loadColorValue");
                seLdFog = SeField("loadFogValue"); seLdSunShafts = SeField("loadSunShaftsValue");
                seLdEnv = SeField("loadEnvironmentValue"); seLdRp = SeField("loadRPValue");
                seLdVignet = SeField("loadVignetValue"); seLdSsr = SeField("loadSSRValue");
                seLdSelfShadow = SeField("loadSelfShadowValue");

                seFieldsResolved = seBloom != null && seLdBloom != null && seVolumeColor != null;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[FX] ScreenEffect の解決に失敗: {ex.Message}");
                seFieldsResolved = false;
            }
            return seFieldsResolved;
        }

        /// <summary>
        /// ScreenEffect の実体。**Hシーンの初期化中は一瞬 null になる**ので、
        /// 呼ぶ側は「取れなかった」を正常系として扱うこと。
        /// </summary>
        private static ScreenEffect FindScreenEffect()
        {
            try { return FindObjectOfType<ScreenEffect>(); }
            catch { return null; }
        }

        private static T SeGet<T>(FieldInfo f, ScreenEffect se) where T : class
        {
            if (f == null || se == null) return null;
            try { return f.GetValue(se) as T; } catch { return null; }
        }

        /// <summary>
        /// 今の画面効果を読み取る。取れなければ false（設定には書かない）。
        /// </summary>
        private static bool CaptureScreenEffect(ScreenEffectData d)
        {
            ScreenEffect se = FindScreenEffect();
            if (se == null || !ResolveScreenEffectFields())
            {
                Logger.LogInfo("[FX] 画面効果を取得できない。設定には記録しない");
                return false;
            }

            try
            {
                PP.Bloom bloom = SeGet<PP.Bloom>(seBloom, se);
                if (bloom != null)
                {
                    d.bloomEnable = bloom.active;
                    d.bloomIntensity = bloom.intensity.value;
                    d.bloomThreshold = bloom.threshold.value;
                    d.bloomSoftKnee = bloom.softKnee.value;
                    d.bloomClamp = bloom.clamp.overrideState;   // バニラは clamp を override として使う
                    d.bloomDiffusion = bloom.diffusion.value;
                    d.bloomColor = bloom.color.value;
                }

                PP.AmbientOcclusion ao = SeGet<PP.AmbientOcclusion>(seAo, se);
                if (ao != null)
                {
                    d.aoEnable = ao.active;
                    d.aoIntensity = ao.intensity.value;
                    d.aoThickness = ao.thicknessModifier.value;
                    d.aoColor = ao.color.value;
                }

                IE.DepthOfField dof = SeGet<IE.DepthOfField>(seDof, se);
                if (dof != null)
                {
                    d.dofEnable = dof.enabled;
                    d.dofFocalSize = dof.focalSize;
                    d.dofAperture = dof.aperture;
                }

                PP.ColorGrading cg = SeGet<PP.ColorGrading>(seColorGrading, se);
                if (cg != null)
                {
                    d.cgSaturation = cg.saturation.value;
                    d.cgBrightness = cg.brightness.value;
                    d.cgContrast = cg.contrast.value;
                }
                bool cgOn;
                d.cgActive = TryGetPPActive(cg, out cgOn) ? (cgOn ? 1 : 0) : -1;
                d.cgKind = se.NowColoGradingKind;
                PP.PostProcessVolume volColor = SeGet<PP.PostProcessVolume>(seVolumeColor, se);
                d.cgBlend = volColor != null ? volColor.weight : 0f;   // LUTの掛かり具合 ＝ weight

                IE.GlobalFog fog = SeGet<IE.GlobalFog>(seFog, se);
                if (fog != null)
                {
                    d.fogEnable = fog.enabled;
                    d.fogExcludeFarPixels = fog.excludeFarPixels;
                    d.fogHeight = fog.height;
                    d.fogHeightDensity = fog.heightDensity;
                }
                d.fogColor = RenderSettings.fogColor;
                d.fogDensity = RenderSettings.fogDensity;

                IE.SunShafts sun = SeGet<IE.SunShafts>(seSunShafts, se);
                if (sun != null)
                {
                    d.sunShaftsEnable = sun.enabled;
                    d.sunThreshold = sun.sunThreshold;
                    d.sunColor = sun.sunColor;
                    d.sunMaxRadius = sun.maxRadius;
                    d.sunBlurRadius = sun.sunShaftBlurRadius;
                    d.sunIntensity = sun.sunShaftIntensity;
                }

                d.envSky = RenderSettings.ambientSkyColor;
                d.envEquator = RenderSettings.ambientEquatorColor;
                d.envGround = RenderSettings.ambientGroundColor;

                ReflectionProbe rp = SeGet<ReflectionProbe>(seReflectionProbe, se);
                if (rp != null)
                {
                    d.rpEnable = rp.enabled;
                    d.rpIntensity = rp.intensity;
                }
                d.rpKind = se.NowReflectionKind;

                PP.Vignette vig = SeGet<PP.Vignette>(seVignette, se);
                if (vig != null)
                {
                    d.vignetteEnable = vig.active;
                    d.vignetteIntensity = vig.intensity.value;
                }

                PP.ScreenSpaceReflections ssr = SeGet<PP.ScreenSpaceReflections>(seSsr, se);
                d.ssr = ssr != null && ssr.active;
                d.selfShadow = se.NowSelfShadowEnable;

                // v0.22.1.0: オンオフは実体ではなくパネルの enables から取る。
                // 実体は `Config.GraphicData && enables` の結果なので、オプション画面で
                // 切ってある系統はパネルで点けていても false に見える。記録したいのはパネルの意図
                ScreenEffectUI ui = FindScreenEffectUI();
                if (ui != null && ResolveScreenEffectUIMembers() && seuiEffectInfos.GetValue(ui) != null)
                {
                    HScreenEffectEnable e = ui.Enables;
                    d.bloomEnable = e.Bloom; d.aoEnable = e.AO; d.dofEnable = e.DOF;
                    d.vignetteEnable = e.Vignette; d.ssr = e.SSR; d.rpEnable = e.RP;
                    d.fogEnable = e.Fog; d.sunShaftsEnable = e.SunShaft; d.selfShadow = e.SelfShadow;
                }

                Logger.LogInfo($"[FX] 取得: Bloom={d.bloomEnable} AO={d.aoEnable} Vignette={d.vignetteEnable} "
                             + $"LUT(kind={d.cgKind} blend={d.cgBlend:F2}) Fog={d.fogEnable} SSR={d.ssr}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[FX] 取得に失敗: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 保存値を画面効果へ戻す。load○○Value を書いて SetEffectSetting() を呼ぶ。
        /// </summary>
        private static bool ApplyScreenEffect(ScreenEffectData d)
        {
            if (d == null) return false;

            ScreenEffect se = FindScreenEffect();
            if (se == null || !ResolveScreenEffectFields())
            {
                Logger.LogWarning("[FX] 画面効果を適用できない (ScreenEffect が取れない)");
                return false;
            }

            try
            {
                seLdBloom.SetValue(se, new ScreenEffect.BloomValue
                {
                    enable = d.bloomEnable, intensity = d.bloomIntensity, threshold = d.bloomThreshold,
                    softKnee = d.bloomSoftKnee, clamp = d.bloomClamp,
                    diffusion = d.bloomDiffusion, color = d.bloomColor
                });
                seLdAo.SetValue(se, new ScreenEffect.AOValue
                {
                    enable = d.aoEnable, intensity = d.aoIntensity,
                    thicknessModifier = d.aoThickness, color = d.aoColor
                });
                seLdDof.SetValue(se, new ScreenEffect.DOFValue
                {
                    enable = d.dofEnable, focalSize = d.dofFocalSize, aperture = d.dofAperture
                });
                seLdColor.SetValue(se, new ScreenEffect.ColorGradingValue
                {
                    kind = d.cgKind, blend = d.cgBlend, saturation = d.cgSaturation,
                    brightness = d.cgBrightness, contrast = d.cgContrast
                });
                seLdFog.SetValue(se, new ScreenEffect.FogValue
                {
                    enable = d.fogEnable, excludeFarPixels = d.fogExcludeFarPixels,
                    height = d.fogHeight, heightDensity = d.fogHeightDensity,
                    color = d.fogColor, density = d.fogDensity
                });
                seLdSunShafts.SetValue(se, new ScreenEffect.SunShaftsValue
                {
                    enable = d.sunShaftsEnable, sunThreshold = d.sunThreshold, sunColor = d.sunColor,
                    maxRadius = d.sunMaxRadius, sunShaftBlurRadius = d.sunBlurRadius,
                    sunShaftIntensity = d.sunIntensity
                });
                seLdEnv.SetValue(se, new ScreenEffect.EnvironmentValue
                {
                    sky = d.envSky, equator = d.envEquator, ground = d.envGround
                });
                seLdRp.SetValue(se, new ScreenEffect.ReflectionProbeValue
                {
                    enable = d.rpEnable, kind = d.rpKind, intensity = d.rpIntensity
                });
                seLdVignet.SetValue(se, new ScreenEffect.VignetValue
                {
                    enable = d.vignetteEnable, intensity = d.vignetteIntensity
                });
                if (seLdSsr != null) seLdSsr.SetValue(se, d.ssr);
                if (seLdSelfShadow != null) seLdSelfShadow.SetValue(se, d.selfShadow);

                se.SetEffectSetting();   // public。ここで実体へ一括反映される

                // v0.23.1.0: **RP のオンオフはバニラ自身が2箇所に分けて書いている。**
                //   SetEffectSetting      … プローブの GameObject を SetActive(enable)
                //   パネルの LoadPresetParam … コンポーネントの enabled を読む
                //   ConfigEffectorVolume  … コンポーネントの enabled を毎フレーム書く
                // オフを当てると GameObject だけが消え、パネルは enabled=true を読んで
                // 「オン」と記録する。保存し直すたびにオフがオンへ化け、しかも GameObject が
                // 非アクティブなのでパネルでオンにしても点かない（2026-10-12 IL・実機で確認）。
                // → GameObject は常にアクティブにし、オンオフはコンポーネントの enabled だけで表す
                ReflectionProbe rpObj = SeGet<ReflectionProbe>(seReflectionProbe, se);
                if (rpObj != null)
                {
                    rpObj.gameObject.SetActive(true);
                    rpObj.enabled = d.rpEnable;
                }

                // **SetEffectSetting は colorGrading.active を触らない**（ColorGradingValue に
                // enable 欄が無いため）。マップ側が active=false のままだと、上で入れた
                // 彩度・明度・コントラストが一切効かない。記録があるときだけ立て直す
                if (d.cgActive >= 0)
                {
                    object cgObj = SeGet<PP.ColorGrading>(seColorGrading, se);
                    SetPPActive(cgObj, d.cgActive == 1);
                }

                Logger.LogInfo($"[FX] 適用: Bloom={d.bloomEnable} AO={d.aoEnable} Vignette={d.vignetteEnable} "
                             + $"LUT(kind={d.cgKind} blend={d.cgBlend:F2}) Fog={d.fogEnable} SSR={d.ssr}");

                // v0.22.1.0: ここまでで書いたオンオフは**次のフレームで消える**。→ SyncScreenEffectPanel
                SyncScreenEffectPanel(d);
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[FX] 適用に失敗: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        // ==================== 画面効果パネルとの同期 (v0.22.1.0) ====================
        // **オンオフの真の在処は `ScreenEffectUI.enables`（HScreenEffectEnable 構造体）。**
        // Hシーン中は毎フレーム、
        //   ConfigEffectorVolume.Refresh : Bloom / AO / SSR / Vignette / RP
        //   ConfigEffectorWet.Refresh    : DOF / Fog / SunShafts / 自己影
        // が `.active` / `.enabled` を `Config.GraphicData.X && enables.X` で上書きする。
        // `SetEffectSetting()` が書いた `.active` は1フレームで消える（2026-10-12 IL・実機で確定）。
        //
        // `enables` を書くのはバニラのパネルだけ（`UpdateEnable` が各 Info の enableX から写す）。
        // `Config.GraphicData` はオプション画面の**ゲーム全体の設定**で、パネルは触らない。
        // → CMD もパネルと同じ層だけを書く。GraphicData は触らないので復元も要らない。
        //   オプションで切ってある系統はバニラのパネルと同様に点かない（警告だけ出す）。
        //
        // 手順はバニラの `ScreenEffectUI.Init` と同じ:
        //   SetEffectSetting() → 各 Info.LoadPresetParam() → Info.UpdateInfo() → UpdateEnable()
        // **ただし ColorGrading / EnvironmentLighting / Preset の Info は通さない。**
        // ColorGradingInfo.LoadPresetParam は彩度・明度・コントラストを int に切り捨て、
        // Apply で LUT を貼り直すので、ApplySceneColorGrading の結果が壊れる。
        // 通す9系統は「実体から読む → 同じ値を書き戻す」だけで往復しても値が変わらない。

        private static readonly string[] SeuiToggleInfoFields =
        {
            "ambientOcclusionInfo", "bloomInfo", "dofInfo", "vignetteInfo", "screenSpaceReflectionInfo",
            "reflectionProbeInfo", "fogInfo", "sunShaftsInfo", "selfShadowInfo"
        };
        private static FieldInfo[] seuiInfoFields;
        private static FieldInfo seuiEffectInfos;
        private static MethodInfo seuiLoadPresetParam, seuiInfoUpdateInfo, seuiUpdateEnable;
        private static bool seuiResolved, seuiResolveTried;

        private static bool ResolveScreenEffectUIMembers()
        {
            if (seuiResolveTried) return seuiResolved;
            seuiResolveTried = true;
            try
            {
                const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                Type ui = typeof(ScreenEffectUI);
                // EffectInfo は private の入れ子型なので型名では書けない
                Type info = ui.GetNestedType("EffectInfo", BindingFlags.NonPublic | BindingFlags.Public);
                seuiInfoFields = SeuiToggleInfoFields.Select(n => ui.GetField(n, inst)).ToArray();
                seuiEffectInfos = ui.GetField("effectInfos", inst);
                seuiUpdateEnable = ui.GetMethod("UpdateEnable", inst);
                if (info != null)
                {
                    // virtual なので基底の MethodInfo で Invoke すれば派生側が呼ばれる
                    seuiLoadPresetParam = info.GetMethod("LoadPresetParam", inst);
                    seuiInfoUpdateInfo = info.GetMethod("UpdateInfo", inst);
                }
                seuiResolved = seuiInfoFields.All(f => f != null) && seuiEffectInfos != null
                            && seuiUpdateEnable != null && seuiLoadPresetParam != null && seuiInfoUpdateInfo != null;
                if (!seuiResolved) Logger.LogWarning("[FX] ScreenEffectUI のメンバが解決できない");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[FX] ScreenEffectUI の解決に失敗: {ex.Message}");
                seuiResolved = false;
            }
            return seuiResolved;
        }

        /// <summary>
        /// Hシーンの画面効果パネル。**パネルを閉じているとオブジェクトが非アクティブなので
        /// `FindObjectOfType<ScreenEffectUI>` では取れない。** HScene 経由で取る。
        /// </summary>
        private static ScreenEffectUI FindScreenEffectUI()
        {
            try
            {
                HScene hs = FindObjectOfType<HScene>();
                return hs != null ? hs.screenEffectUI : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// `SetEffectSetting()` 直後の実体をパネルへ吸い上げ、`enables` を確定させる。
        /// 同じフレームのうちに呼ぶこと（次の Refresh で `.active` が消える前）。
        /// </summary>
        private static bool SyncScreenEffectPanel(ScreenEffectData d)
        {
            ScreenEffectUI ui = FindScreenEffectUI();
            if (ui == null || !ResolveScreenEffectUIMembers())
            {
                Logger.LogWarning("[FX] 画面効果パネルが取れない。オンオフは次のフレームで戻る");
                return false;
            }

            try
            {
                // effectInfos はパネルの Init で作られる。null ならまだ初期化前
                if (seuiEffectInfos.GetValue(ui) == null)
                {
                    Logger.LogWarning("[FX] 画面効果パネルが初期化前。オンオフは反映できない");
                    return false;
                }

                foreach (FieldInfo f in seuiInfoFields)
                {
                    object info = f.GetValue(ui);
                    if (info == null) continue;
                    seuiLoadPresetParam.Invoke(info, null);   // 実体 → enableX
                    seuiInfoUpdateInfo.Invoke(info, null);    // enableX → トグルの見た目
                }
                seuiUpdateEnable.Invoke(ui, null);            // enableX → enables（権威）

                HScreenEffectEnable e = ui.Enables;
                Logger.LogInfo($"[FX] パネルへ同期: Bloom={e.Bloom} AO={e.AO} DOF={e.DOF} Vignette={e.Vignette} "
                             + $"SSR={e.SSR} RP={e.RP} Fog={e.Fog} SunShaft={e.SunShaft} SelfShadow={e.SelfShadow}");

                // オプション画面で切ってある系統は AND で落ちる。バニラのパネルと同じ挙動なので触らない
                var g = global::Manager.Config.GraphicData;
                var blocked = new List<string>();
                if (d.bloomEnable && !g.Bloom) blocked.Add("Bloom");
                if (d.aoEnable && !g.SSAO) blocked.Add("AO");
                if (d.dofEnable && !g.DepthOfField) blocked.Add("DOF");
                if (d.vignetteEnable && !g.Vignette) blocked.Add("Vignette");
                if (d.ssr && !g.SSR) blocked.Add("SSR");
                if (d.rpEnable && !g.RP) blocked.Add("RP");
                if (d.fogEnable && !g.Fog) blocked.Add("Fog");
                if (d.sunShaftsEnable && !g.SunShaft) blocked.Add("SunShaft");
                if (d.selfShadow && !g.SelfShadow) blocked.Add("SelfShadow");
                if (blocked.Count > 0)
                    Logger.LogWarning($"[FX] オプション画面でオフのため点かない: {string.Join(" / ", blocked.ToArray())}");
                return true;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Logger.LogWarning($"[FX] パネルへの同期に失敗: {inner.GetType().Name}: {inner.Message}");
                return false;
            }
        }

        // ==================== Config Save/Load ====================
        private void SaveConfig(string fileName)
        {
            // v0.28.0.0: アイテムが無くても、元のマップの編集があれば保存できる
            Dictionary<string, object> mapEdit = MapEditorBridge.Export();
            if (loadedItems.Count == 0 && mapEdit == null)
            {
                Logger.LogWarning("[CONFIG] No items to save!");
                return;
            }

            try
            {
                MapConfig config = new MapConfig
                {
                    configVersion = ConfigFormatVersion,
                    pluginVersion = Version,
                    savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    hasVanillaMapState = true,
                    vanillaMapVisible = IsVanillaMapVisible(),
                    hasVanillaAmbientState = true,
                    vanillaAmbientLight = IsVanillaAmbientLightOn()
                };

                // v0.21.0.0: 今の画面効果を一緒に記録する。
                // 取れなかったら hasScreenEffect は false のまま ＝ キーごと書かない。
                config.hasScreenEffect = CaptureScreenEffect(config.screenEffect);
                if (config.hasScreenEffect) EnvColorsForSave(config.screenEffect);   // v0.36.0.0: CMD補正 OFF でも保存する色は変えない
                // v0.23.0.0: キャラライトも。光源パネルで弄った値はここでしか残らない
                config.hasCharaLight = CaptureCharaLight(config.charaLight);
                // v0.35.0.0: 明るさ補正（パネルの倍率）
                config.hasBrightness = true;
                config.ambientScale = (AmbientScale != null) ? AmbientScale.Value : 1f;
                config.lightScale = (LightScale != null) ? LightScale.Value : 1f;
                // v0.37.0.0: 影の倍率
                config.hasShadowScale = true;
                config.shadowScale = (ShadowScale != null) ? ShadowScale.Value : 1f;

                // v0.6.7.0: 「読み込んでいたMOD」と「その座標」を1件ずつ対で保存する。
                // 保存した順序も配列の順序として保持され、復元時に同じ順で読み直す。
                foreach (var item in loadedItems)
                {
                    config.loadedMaps.Add(new MapItemData
                    {
                        type = item.isScenePng ? "scenePng" : "zipmod",
                        zipmodFileName = item.zipmodFileName,
                        guid = item.guid,
                        modName = item.modName,
                        posX = item.position.x,
                        posY = item.position.y,
                        posZ = item.position.z,
                        rotationY = item.rotationY,
                        scale = item.scale
                    });

                    Logger.LogInfo($"[CONFIG]   + {item.zipmodFileName} " +
                                   $"pos=({item.position.x:F2},{item.position.y:F2},{item.position.z:F2}) " +
                                   $"rotY={item.rotationY:F1} scale={item.scale:F3}");
                }

                config.itemCount = config.loadedMaps.Count;
                config.mapEdit = mapEdit;

                string json = SerializeConfig(config);
                string filePath = Path.Combine(configFolderPath, fileName + ".json");

                File.WriteAllText(filePath, json, new UTF8Encoding(false));

                // 書き戻して検証する。v0.6.6.0は空の "{}" を黙って書いており、
                // 読み込むまで失敗に気づけなかった。
                MapConfig verify = DeserializeConfig(File.ReadAllText(filePath));
                if (verify.loadedMaps.Count != config.itemCount || (config.mapEdit != null) != (verify.mapEdit != null))
                {
                    Logger.LogError($"[CONFIG] Save verification FAILED: " +
                                    $"wrote {config.itemCount} items but read back {verify.loadedMaps.Count}");
                    return;
                }

                // v0.31.0.0: 今の DHH の見た目を同じ名前で保存し、**保存では DHH に何も読ませない。**
                // 名前の公開で MapKey が変わると RefreshDhhPreset が同名の .dhs を探して当て直すが、
                // 当てるのは今の見た目そのものなので意味が無く、.dhs が書けなかったときは既定へ戻して
                // 詰めた設定を消してしまう（2026-12-18 作者 報告）。lastDhhKey を先に合わせて止める
                SaveDhhPresetFor(fileName);
                lastDhhKey = fileName;

                // 名前を付けて保存した ＝ この構成は名前を持つものになった、という宣言。
                // 読み出しと同格に扱う。これが無いと「手で組んで保存した直後」に名前が
                // 立たず、CD側でSAVEするとバニラのMapKeyファイルを汚してしまう。
                PublishConfigName(fileName, config.hasScreenEffect, config.hasCharaLight);

                Logger.LogInfo($"[CONFIG] Saved {config.itemCount} items to: {filePath} (verified) " +
                               $"vanillaMap={(config.vanillaMapVisible ? "表示" : "非表示")} " +
                               $"ambient={(config.vanillaAmbientLight ? "ON" : "OFF")} " +
                               $"明るさ補正=環境光×{config.ambientScale:F2}・ライト×{config.lightScale:F2}・影×{config.shadowScale:F2}" + (config.mapEdit != null ? "、マップの編集あり" : ""));
            }
            catch (Exception ex)
            {
                Logger.LogError($"[CONFIG] Save failed: {ex.Message}");
            }
        }

        private void LoadConfig(string fileName)
        {
            try
            {
                string filePath = Path.Combine(configFolderPath, fileName + ".json");

                if (!File.Exists(filePath))
                {
                    Logger.LogError($"[CONFIG] File not found: {filePath}");
                    return;
                }

                string json = File.ReadAllText(filePath);
                MapConfig config = DeserializeConfig(json);

                if (config == null || config.loadedMaps == null)
                {
                    Logger.LogError($"[CONFIG] Invalid or unreadable config: {filePath}");
                    return;
                }

                if (config.loadedMaps.Count == 0 && config.mapEdit == null)
                {
                    Logger.LogWarning($"[CONFIG] {Path.GetFileName(filePath)} にMODが1件も記録されていません。" +
                                      "v0.6.6.0以前で保存されたファイルは中身が空のため復元できません。保存し直してください。");
                    return;
                }

                string ver = string.IsNullOrEmpty(config.configVersion) ? "1 (旧形式)" : config.configVersion;
                Logger.LogInfo($"[CONFIG] Reading {Path.GetFileName(filePath)} " +
                               $"(format={ver}, savedAt={config.savedAt}, items={config.loadedMaps.Count})");

                foreach (var m in config.loadedMaps)
                {
                    Logger.LogInfo($"[CONFIG]   - {m.zipmodFileName} " +
                                   $"pos=({m.posX:F2},{m.posY:F2},{m.posZ:F2}) rotY={m.rotationY:F1} scale={m.scale:F3}");
                }

                // v0.6.7.0: アンロード完了を待ってから1件ずつ順番に復元する。
                // 旧実装はここで UnloadAllItems() の完了を待たずに並列ロードしており、
                // AssetBundleの二重ロード判定で復元に失敗していた。
                StartCoroutine(LoadConfigRoutine(config, filePath));
            }
            catch (Exception ex)
            {
                Logger.LogError($"[CONFIG] Load failed: {ex.Message}");
            }
        }

        private void RefreshConfigList()
        {
            existingConfigs.Clear();

            try
            {
                if (Directory.Exists(configFolderPath))
                {
                    string[] files = Directory.GetFiles(configFolderPath, "*.json");
                    existingConfigs.AddRange(files);
                    Logger.LogInfo($"[CONFIG] Found {existingConfigs.Count} config files");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[CONFIG] Failed to refresh config list: {ex.Message}");
            }
        }

        /// <summary>
        /// v0.6.7.0: Config復元の本体。
        /// 旧実装は UnloadAllItems() の完了を待たずに再ロードを開始し、さらに複数MODを
        /// 同一フレームで並列起動していたため、AssetBundleの二重ロード判定やシーン取り違えで
        /// 復元に失敗していた（保存したMODが表示されない）。
        /// アンロード完了を待ち、1件ずつ順番にロードすることで保存時の状態をそのまま再現する。
        /// </summary>
        private IEnumerator LoadConfigRoutine(MapConfig config, string filePath)
        {
            isConfigLoading = true;
            // 画面効果を持つ設定なら、PNG由来の環境光・色調整は当てない（保存値が正本）
            suppressSceneGrading = config.hasScreenEffect;

            // v0.35.0.0: 明るさ補正は**アイテムを読む前に**合わせる。シーン内のライトは作るときに倍率を掛けるため
            if (config.hasBrightness)
            {
                if (AmbientScale != null) AmbientScale.Value = config.ambientScale;
                if (LightScale != null) LightScale.Value = config.lightScale;
                Logger.LogInfo($"[CONFIG] 明るさ補正を設定の値に: 環境光×{config.ambientScale:F2}・ライト×{config.lightScale:F2}");
            }
            // v0.37.0.0: 影の倍率も先に合わせる（当てるのは UpdateShadowStrength が毎 0.25 秒）
            if (config.hasShadowScale && ShadowScale != null)
            {
                ShadowScale.Value = config.shadowScale;
                Logger.LogInfo($"[CONFIG] 影の倍率を設定の値に: ×{config.shadowScale:F2}");
            }
            else if (ShadowScale != null)
                Logger.LogInfo($"[CONFIG] 影の倍率の記録が無い設定。今の値のまま: ×{ShadowScale.Value:F2}");

            if (!config.hasBrightness)
            {
                Logger.LogInfo($"[CONFIG] 明るさ補正の記録が無い設定（旧形式）。今の値のまま: " +
                               $"環境光×{(AmbientScale != null ? AmbientScale.Value : 1f):F2}・ライト×{(LightScale != null ? LightScale.Value : 1f):F2}");
            }

            // ① 既存アイテムを完全に破棄し終えるまで待つ
            yield return StartCoroutine(UnloadAllItemsRoutine());

            // v0.23.0.0: 前に読んだシーンPNGのキャラライトを持ち越さない。
            // zipmod だけの設定で、最後のフォールバックが別の空間の光を当ててしまうため
            lastSceneCharaLightValid = false;

            // ② 1件ずつ順番に復元する。並列にすると SceneManager が競合する
            int restored = 0;
            List<string> failed = new List<string>();

            foreach (MapItemData mapData in config.loadedMaps)
            {
                bool ok = false;

                // v0.9.0.0: type で復元経路を振り分ける。
                // 旧形式（type無し）は DeserializeConfig 側で "zipmod" に埋められている。
                if (mapData.type == "scenePng")
                {
                    string png = ResolveScenePngPath(mapData.zipmodFileName);
                    if (png == null)
                        Logger.LogError($"[CONFIG] シーンPNGが見つからない: {mapData.zipmodFileName}");
                    else
                        yield return StartCoroutine(SceneImportRoutine(png, mapData, r => ok = r));
                }
                else
                {
                    yield return StartCoroutine(
                        LoadZipmodRoutine(mapData.zipmodFileName, mapData, "CONFIG", r => ok = r));
                }

                if (ok) restored++;
                else failed.Add(mapData.zipmodFileName);
            }

            isConfigLoading = false;
            suppressSceneGrading = false;

            // ③ バニラマップの表示状態は最後に1回だけ整える。
            //    保存された状態があればそれを再現し、無い旧形式は従来の自動判定にする。
            if (config.hasVanillaMapState) SetVanillaMapVisible(config.vanillaMapVisible);
            else SetVanillaMapVisible(loadedItems.Count == 0);

            // 旧形式には項目が無い。その場合はマップと同じ扱いにする
            if (config.hasVanillaAmbientState) SetVanillaAmbientLight(config.vanillaAmbientLight);
            else SetVanillaAmbientLight(loadedItems.Count == 0);

            // v0.21.0.0: 画面効果は**全アイテムを読み終えてから最後に**当てる。
            // 途中で当てると、後続のシーンPNG読み込みが環境光・色調整を上書きしてしまう。
            if (config.hasScreenEffect)
            {
                ApplyScreenEffect(config.screenEffect);
                RebaseSceneAmbientFromConfig(config.screenEffect);   // v0.35.0.0
                // v0.36.0.0: CMD補正が OFF なら、設定の色（倍率込み）ではなく元の色 ×1 にする
                if (!CorrectionActive()) ApplySceneAmbient();
            }
            ApplySceneLightScale();   // v0.35.0.0: 念のため今の倍率で揃える（作った時点で掛かっているはず）

            // v0.23.0.0: キャラライトも最後に。保存値があればそれが正本。
            // 無い設定のうち画面効果を持つもの（v3）は、上の suppressSceneGrading で
            // シーンPNGのキャラライトまで止まっていたので、ここで PNG の値を当てる。
            // （v2以前は読み込みの途中で PNG の値が既に当たっている）
            if (config.hasCharaLight) ApplyCharaLight(config.charaLight);
            else if (config.hasScreenEffect) ApplySceneCharaLight();

            Logger.LogInfo($"[CONFIG] Restored {restored}/{config.loadedMaps.Count} items from {Path.GetFileName(filePath)}");

            // v0.28.0.0: 元のマップの編集。設定に無ければ、今いじっている分をやめる（設定の中身で置き換える）
            MapEditorBridge.Import(config.mapEditVersion, config.mapEdit);

            foreach (string f in failed)
            {
                Logger.LogWarning($"[CONFIG]   FAILED to restore: {f}");
            }

            // ④ ここまで来て初めて構成が揃っている。CDへはこの時点で知らせる。
            PublishConfigName(Path.GetFileNameWithoutExtension(filePath), config.hasScreenEffect, config.hasCharaLight);
        }

        /// <summary>
        /// 全アイテムをアンロードする。シーンのアンロード完了を待ってからバンドルを解放する。
        /// 待たずにバンドルを再ロードすると Unity が「同じファイルのAssetBundleが既にロード済み」
        /// と判定し、LoadFromMemory が null を返す。
        /// </summary>
        private IEnumerator UnloadAllItemsRoutine()
        {
            DestroyGroupContainer();

            // Config復元の先頭でも呼ばれるが、そこでは落とさない。
            // 落とすと CD が「一瞬バニラへ戻ってから対応セットを読む」ことになり、
            // 不要なセット適用が1回挟まる。復元は「対応の張り替え」1回として見せる。
            if (!isConfigLoading) ClearConfigName("全アイテムをアンロード");
            Logger.LogInfo($"[UNLOAD] Unloading all {loadedItems.Count} items");

            foreach (StudioMapItem item in loadedItems)
            {
                AsyncOperation sceneUnload = null;

                try
                {
                    if (item.loadedScene.IsValid() && item.loadedScene.isLoaded)
                    {
                        sceneUnload = SceneManager.UnloadSceneAsync(item.loadedScene);
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[UNLOAD] Scene unload failed ({item.zipmodFileName}): {ex.Message}");
                }

                // yield は try/catch の外に置く必要がある（C#の制約）
                while (sceneUnload != null && !sceneUnload.isDone)
                {
                    yield return null;
                }

                try
                {
                    if (item.loadedBundle != null)
                    {
                        item.loadedBundle.Unload(true);
                    }

                    // シーン取り込み分は Unity Scene に属さないため、コンテナを明示的に破棄する
                    if (!item.loadedScene.IsValid() && item.containerObject != null)
                    {
                        UnityEngine.Object.Destroy(item.containerObject);
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[UNLOAD] Bundle unload failed ({item.zipmodFileName}): {ex.Message}");
                }
            }

            loadedItems.Clear();
            undoStack.Clear();
            redoStack.Clear();

            // 同じバンドルを再ロードする前に、確実に解放させる
            AsyncOperation cleanup = Resources.UnloadUnusedAssets();
            while (cleanup != null && !cleanup.isDone)
            {
                yield return null;
            }

            Logger.LogInfo("[UNLOAD] All items unloaded");
        }

        // ==================== 外部連携 (v0.12.0.0) ====================
        // Composition Director との対応付けのために「いま効いている設定名」を公開する。
        //
        // 依存は CD → Importer の片方向。CD はアセンブリ参照を張らず、
        // リフレクションでこの2つを読む。Importer が無い環境では CD は従来どおり動く。
        //
        //   CurrentConfigName  例 "和室夕方"。最後に保存または読み込んだ設定の名前。
        //                      無いとき・プレイ空間がバニラに戻ったとき（ClearConfigName の呼び出し元）は null。
        //                      一部のアイテムを足した・消しただけでは変わらない
        //   ConfigLoadSerial   名前を立てた・解除したときに +1（同じ名前で上書き保存しても増える）。
        //                      CD はこれで変化を検知し、読み直すかどうかは名前の比較で決める
        //
        // イベント購読はリフレクション経由だと面倒なので、通し番号を見る形にしている。
        // int の比較1回なので毎フレーム見ても負荷にならない。

        public static string CurrentConfigName { get; private set; }
        public static int ConfigLoadSerial { get; private set; }

        // ==================== DHH 連携 (v0.13.1.0) ====================
        // `DHH_AI4.DHH_Main.LoadGraphicSetting(string)` は public で、引数は .dhs のフルパス。
        // **空文字を渡すと DHH 自身の既定 (DHH_Data/GraphicSetting.dhs) を読む。**
        //
        // 適用はこちらから呼ばない。**DHH の LateUpdate が毎フレーム ApplyGraphicSetting() を
        // 呼んでいる**ので、値を読ませれば次のフレームで反映される。
        //
        // ここだけは依存の向きが Importer → DHH になる（CD連携は逆）。
        // DHH は他人のプラグインなので、**見つからなければ黙って何もしない**こと。
        // 更新で名前が変わっても壊れず、連携が効かなくなるだけで済む。

        // 最後に DHH へ流したキー。これと同じ間は呼び直さない。
        // Hシーン開始時に null へ戻す ― DHH は開始時に自分で初期化するため、
        // 「適用済み」のつもりでいると初期状態のまま取り残される
        private static string lastDhhKey;

        private static Type dhhMainType;
        private static MethodInfo dhhLoadGraphicSetting;
        private static FieldInfo dhhPathField;
        private static bool dhhResolved;

        private static void ResolveDHH()
        {
            if (dhhResolved) return;
            dhhResolved = true;

            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    dhhMainType = a.GetType("DHH_AI4.DHH_Main", false);
                    if (dhhMainType != null) break;
                }
                if (dhhMainType == null)
                {
                    Logger.LogInfo("[DHH] DHH_Main が見つからない。連携は無効");
                    return;
                }

                const BindingFlags IB = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                dhhLoadGraphicSetting = dhhMainType.GetMethod("LoadGraphicSetting", IB, null, new[] { typeof(string) }, null);
                dhhPathField = dhhMainType.GetField("path", IB);

                Logger.LogInfo($"[DHH] 連携可能: LoadGraphicSetting={(dhhLoadGraphicSetting != null)} path={(dhhPathField != null)}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[DHH] 解決に失敗: {ex.Message}");
            }
        }

        /// <summary>
        /// DHH のデータフォルダ。private フィールドから読む。
        /// 取れなければゲーム直下の DHH_Data を当てにする。
        /// </summary>
        private static string DhhDataPath(object inst)
        {
            try
            {
                if (dhhPathField != null && inst != null)
                {
                    string p = dhhPathField.GetValue(inst) as string;
                    if (!string.IsNullOrEmpty(p)) return p;
                }
            }
            catch { }

            return Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "DHH_Data");
        }

        /// <summary>
        /// name と同名の .dhs があれば DHH へ適用する。
        /// name が null/空なら DHH の既定へ戻す。
        /// **対になるファイルが無ければ何もしない**（CD連携と同じ考え方）。
        /// </summary>
        private static void ApplyDhhPreset(string name)
        {
            if (LinkDHH == null || !LinkDHH.Value) return;

            ResolveDHH();
            if (dhhLoadGraphicSetting == null) return;

            try
            {
                UnityEngine.Object inst = UnityEngine.Object.FindObjectOfType(dhhMainType);
                if (inst == null) return;

                string arg = "";
                string label = "既定 (GraphicSetting.dhs)";

                if (!string.IsNullOrEmpty(name))
                {
                    string file = Path.Combine(DhhDataPath(inst), name + ".dhs");

                    if (File.Exists(file))
                    {
                        arg = file;
                        label = name + ".dhs";
                    }
                    else
                    {
                        // **v0.20.0.0 で挙動を変更。** 以前は「無ければ何もしない」だったが、
                        // 常時適用にすると前のキーの設定が居座ってしまう
                        // （ジャズバーを消してロビーへ戻ったのに夜の絵のまま、など）。
                        // キーに対応するものが無いなら既定へ戻すほうが状態が読める。
                        label = $"既定 ({name}.dhs が無いため)";
                    }
                }

                dhhLoadGraphicSetting.Invoke(inst, new object[] { arg });
                Logger.LogInfo($"[DHH] 適用: {label}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[DHH] 適用に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// **実効MapKey** ＝ Importer の設定を読み込んでいればその設定名、
        /// 読み込んでいなければバニラのマップ名。
        ///
        /// 「設定を読み込んだら、その設定名が MapKey になる」という捉え方に統一してある
        /// （2026-10-02 作者）。概念が1つで済み、優先順位を別に考えなくてよい。
        ///
        /// これが変わったときだけ DHH を呼び直す。**Importer を使わずバニラで
        /// 遊んでいる間も、マップが変われば対応する .dhs へ切り替わる。**
        /// </summary>
        /// <summary>
        /// 実効MapKey。設定名が載っていればそれ、無ければバニラのマップ名。
        /// **DHH の .dhs に付けるべき名前**でもあるので、フッターのコピーボタンも
        /// ここを参照する（表示と実際に渡す値がズレないように）。
        /// </summary>
        private static string EffectiveMapKey(string vanillaKey = null)
        {
            return !string.IsNullOrEmpty(CurrentConfigName)
                ? CurrentConfigName
                : (vanillaKey ?? ResolveMapKey());
        }

        // ---- v0.29.2.0: DHH の初期化のあとに適用し直す（2026-12-15 作者 報告） ----
        // DHH はシーンが変わると Init() をコルーチンで走らせ直し、その中の GetGraphicSetting() で
        // 既定の LoadGraphicSetting() を呼ぶ。H シーンの開始直後に MapKey が取れたマップ（MOD マップなど）は、
        // CMD が先に .dhs を適用し、そのあと DHH の初期化に既定で上書きされていた
        // （ログ: 「[DHH] 適用: [Fouetty] Dark Matter.dhs」の後に「DHH needs to Re-Init. Scene:HScene … DHH Inited!」）。
        // 設定名が MapKey になる場合は読み込みが遅いので、たまたま初期化の後になって効いていた。
        // DHH の private の isIniting / postEffectInited を見て、初期化が終わった瞬間に最後のキーを適用し直す
        private static FieldInfo dhhIsInitingField, dhhInitedField;
        private static UnityEngine.Object dhhInst;
        private static float dhhInstProbe = -99f;
        private static bool dhhWasReady = true;
        private static bool dhhWatchOff;

        private static void WatchDhhInit()
        {
            if (LinkDHH == null || !LinkDHH.Value) return;
            ResolveDHH();
            if (dhhMainType == null || dhhWatchOff) return;
            try
            {
                if (dhhIsInitingField == null)
                {
                    const BindingFlags IB = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    dhhIsInitingField = dhhMainType.GetField("isIniting", IB);
                    dhhInitedField = dhhMainType.GetField("postEffectInited", IB);
                    if (dhhIsInitingField == null || dhhInitedField == null) { dhhWatchOff = true; Logger.LogInfo("[DHH] 初期化の状態が読めない。適用し直しは無効"); return; }
                }
                if (dhhInst == null && Time.realtimeSinceStartup - dhhInstProbe > 1f)
                {
                    dhhInstProbe = Time.realtimeSinceStartup;
                    dhhInst = UnityEngine.Object.FindObjectOfType(dhhMainType);
                }
                if (dhhInst == null) return;
                bool ready = !(bool)dhhIsInitingField.GetValue(dhhInst) && (bool)dhhInitedField.GetValue(dhhInst);
                if (ready && !dhhWasReady && !string.IsNullOrEmpty(lastDhhKey))
                {
                    Logger.LogInfo($"[DHH] DHH の初期化が終わったので適用し直す: '{lastDhhKey}'");
                    ApplyDhhPreset(lastDhhKey);
                }
                dhhWasReady = ready;
            }
            catch (Exception ex) { Logger.LogWarning($"[DHH] 初期化の監視に失敗: {ex.Message}"); dhhWatchOff = true; }
        }

        // ---- v0.31.0.0: CMD の保存と一緒に DHH の設定を保存する ----
        // DHH_Main.SaveGraphicSetting(string) は private。引数は .dhs のフルパス（空なら既定の GraphicSetting.dhs）。
        // **DHH の書き込みは File.OpenWrite で、既存のファイルを切り詰めない。** 中身が前より短いと古い尻尾が残るので、
        // 同名のファイルは先に .dhs.bak へどけてから書かせる（DHH 自身の Shift+保存で上書きしても同じことが起きうる）
        private static MethodInfo dhhSaveGraphicSetting;

        private static void SaveDhhPresetFor(string name)
        {
            if (LinkDHH == null || !LinkDHH.Value || SaveDhhWithConfig == null || !SaveDhhWithConfig.Value) return;
            if (string.IsNullOrEmpty(name)) return;
            ResolveDHH();
            if (dhhMainType == null) return;

            try
            {
                if (dhhSaveGraphicSetting == null)
                {
                    const BindingFlags IB = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    dhhSaveGraphicSetting = dhhMainType.GetMethod("SaveGraphicSetting", IB, null, new[] { typeof(string) }, null);
                    if (dhhSaveGraphicSetting == null) { Logger.LogWarning("[DHH] SaveGraphicSetting が見つからない。DHH の設定は保存しない"); return; }
                }
                UnityEngine.Object inst = UnityEngine.Object.FindObjectOfType(dhhMainType);
                if (inst == null) { Logger.LogInfo("[DHH] DHH が動いていないので、DHH の設定は保存しない"); return; }

                string file = Path.Combine(DhhDataPath(inst), name + ".dhs");
                string bak = file + ".bak";
                bool backed = false;
                if (File.Exists(file))
                {
                    if (File.Exists(bak)) File.Delete(bak);
                    File.Move(file, bak);
                    backed = true;
                }
                try { dhhSaveGraphicSetting.Invoke(inst, new object[] { file }); }
                catch
                {
                    // 書けなかったら退避したものを戻す（.dhs が消えたままにしない）
                    if (backed && !File.Exists(file) && File.Exists(bak)) File.Move(bak, file);
                    throw;
                }
                Logger.LogInfo($"[DHH] 今の DHH の設定を保存: {name}.dhs" + (backed ? "（前のものは .dhs.bak に退避）" : "（新規）"));
            }
            catch (Exception ex)
            {
                Exception ie = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Logger.LogWarning($"[DHH] DHH の設定の保存に失敗: {ie.GetType().Name}: {ie.Message}");
            }
        }

        private static void RefreshDhhPreset(string reason, string vanillaKey = null)
        {
            if (LinkDHH == null || !LinkDHH.Value) return;

            string key = EffectiveMapKey(vanillaKey);

            if (string.IsNullOrEmpty(key) || key == "(不明)" || key == "(未取得)") return;
            if (key == lastDhhKey) return;

            Logger.LogInfo($"[DHH] キー: '{lastDhhKey ?? "(なし)"}' → '{key}' ({reason})");
            lastDhhKey = key;
            ApplyDhhPreset(key);
        }

        /// <summary>
        /// 設定の復元が「完了した」時点で呼ぶ。読み込み途中に知らせると、
        /// まだジオメトリが無い状態で CD がカメラと立ち位置を適用してしまう。
        /// </summary>
        private static void PublishConfigName(string name, bool hasScreenEffect, bool hasCharaLight)
        {
            CurrentConfigName = name;
            configHasScreenEffect = hasScreenEffect;
            configHasCharaLight = hasCharaLight;
            ConfigLoadSerial++;
            Logger.LogInfo($"[LINK] 設定名を公開: '{name}' (serial={ConfigLoadSerial})");

            RefreshDhhPreset("設定を読み込んだ");
        }

        /// <summary>
        /// 設定名を落とす。**呼ぶのは「プレイ空間がバニラに戻った」ときだけ。**
        ///
        /// 一部のアイテムを足した・消した程度では落とさない。
        /// その編集で対応関係が切れたかどうかは**ユーザーにしか判断できない**からである。
        /// 椅子を差し替えたなら CD 側も別セットが要るが、飾りを足しただけなら
        /// 元のセットがそのまま使える。Importer が勝手に決めてよい話ではない。
        /// （検討記録 §4「CD に使い方を理解させる案は却下」と同じ理由）
        ///
        /// 対応を切りたいユーザーは、CD 側の追従トグルを使う。
        /// </summary>
        private static void ClearConfigName(string reason)
        {
            if (string.IsNullOrEmpty(CurrentConfigName)) return;

            Logger.LogInfo($"[LINK] 設定名を解除: '{CurrentConfigName}' ({reason})");
            CurrentConfigName = null;
            configHasScreenEffect = false;
            configHasCharaLight = false;
            ConfigLoadSerial++;

            // 空間がバニラに戻ったので、**バニラのマップ名**をキーとして引き直す。
            // DHH の既定へ直行はしない ― ロビーなら ロビー.dhs が当たるべきで、
            // それが無いときに初めて既定へ落ちる（ApplyDhhPreset 側で処理）。
            // ※ Hシーンをロビーから開始した時点で DHH は自分で初期化するため、
            //    Hシーン終了時の後始末は不要（作者 確認済み）。
            RefreshDhhPreset("配置がバニラに戻った");
        }

        // ==================== Map Control ====================
        // v0.10.0.0: バニラマップ表示状態の真の値は Manager.Config.GraphicData.Map。
        // HScene.LateUpdate が毎フレーム次のように監視しており、代入すれば次フレームで反映される。
        //
        //   if (this.mapVisible != Manager.Config.GraphicData.Map) {
        //       Manager.BaseMap.instance.MapVisible(Manager.Config.GraphicData.Map);
        //       this.mapVisible = Manager.Config.GraphicData.Map;
        //   }
        //
        // 旧実装は keybd_event でMキーを偽装し「送った回数」から状態を推定していた。
        // ユーザーが自分でMを押すとズレるうえ、キーストロークがUIの入力欄へ落ちる危険もあった。
        // レンダラー標本による判定も、プラグイン自身のコンテナが混入して当てにならなかった。
        //
        // 注意: このクラスの Config は BaseUnityPlugin.Config（ConfigFile）。必ず完全修飾する。

        private static bool IsVanillaMapVisible()
        {
            try
            {
                return global::Manager.Config.GraphicData.Map;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[MAP] 表示状態の取得に失敗: {ex.Message}");
                return true;
            }
        }

        /// <summary>
        /// 現在のマップ名（MAPKEY）を求める。CompositionDirector が
        /// CompositionDirectorData/&lt;MapKey&gt;.txt の名前に使っているものと同じ値になる。
        /// 同プラグインの GetCurrentMapKey() をILで読んで手順を確認した（2026-09-17）。
        /// 必要な要素はすべて public なのでリフレクションは要らない。
        ///
        /// 本家は4段のフォールバックだが、第4段の "DefaultMap" は
        /// 「取れなかった」ことを隠してしまうので、ここでは正直に (不明) を返す。
        /// </summary>
        private static string ResolveMapKey()
        {
            try
            {
                // ① 本命: BaseMap の情報テーブルを HSceneManager.mapID で引く
                global::Manager.HSceneManager hm = Singleton<global::Manager.HSceneManager>.Instance;
                if (hm != null)
                {
                    var table = global::Manager.BaseMap.infoTable;
                    MapInfo.Param param;
                    if (table != null && table.TryGetValue(hm.mapID, out param)
                        && param != null && param.MapNames != null)
                    {
                        string name = param.MapNames.FirstOrDefault();
                        if (!string.IsNullOrEmpty(name)) return name;
                    }
                }

                // ② アクティブシーン名
                string sceneName = global::Manager.Scene.ActiveScene.name;
                if (!string.IsNullOrEmpty(sceneName)) return sceneName;

                // ③ CommonSpace の子のうち、キャラ(cha*)でない最初のもの
                GameObject common = GameObject.Find("CommonSpace");
                if (common != null)
                {
                    Transform ct = common.transform;
                    for (int i = 0; i < ct.childCount; i++)
                    {
                        Transform child = ct.GetChild(i);
                        if (!child.name.StartsWith("cha")) return child.name;
                    }
                    if (ct.childCount > 0) return ct.GetChild(0).name;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[MAP] MapKeyの取得に失敗: {ex.Message}");
            }

            return "(不明)";
        }

        /// <summary>
        /// バニラマップの環境光。`HScene.LateUpdate` にマップ表示とまったく同じ形の
        /// 第2ブロックがあり、`Manager.Config.GraphicData.AmbientLight` が真の値。
        ///
        ///   if (this.mapLight != Config.GraphicData.AmbientLight) {
        ///       BaseMap.instance.EnvironmentLightObjectsVisible(Config.GraphicData.AmbientLight);
        ///       this.mapLight = Config.GraphicData.AmbientLight;
        ///   }
        ///
        /// `MapVisible` が消すのは `SunLightInfo.RootObjectMaps` だけで、
        /// 環境光の `EnvironmentLightObjects` はこちらでないと消えない。
        /// ゲーム内では **L キー**が同じフィールドをトグルする（M がマップ、Z がカメラ）。
        /// </summary>
        /// <summary>
        /// バニラ照明の実測。`SunLightInfo` の2つのリストを数える。
        ///   RootObjectMaps        … Mキー / Config.GraphicData.Map が消す方（ジオメトリ）
        ///   EnvironmentLightObjects … Lキー / Config.GraphicData.AmbientLight が消す方（環境光）
        /// どちらも public。マップによっては**リストが空**のこともあるので、
        /// 「切ったのに明るい」ときに原因を切り分けられるよう件数ごと出す。
        /// </summary>
        private static string ProbeVanillaLights()
        {
            try
            {
                SunLightInfo sli = global::Manager.BaseMap.sunLightInfo;
                if (sli == null) return "(SunLightInfo なし)";

                int mapOn = 0, mapAll = 0, litOn = 0, litAll = 0;

                if (sli.RootObjectMaps != null)
                    foreach (GameObject g in sli.RootObjectMaps)
                    {
                        if (g == null) continue;
                        mapAll++;
                        if (g.activeSelf) mapOn++;
                    }

                if (sli.EnvironmentLightObjects != null)
                    foreach (GameObject g in sli.EnvironmentLightObjects)
                    {
                        if (g == null) continue;
                        litAll++;
                        if (g.activeSelf) litOn++;
                    }

                return $"map {mapOn}/{mapAll}, light {litOn}/{litAll}";
            }
            catch (Exception ex)
            {
                return $"(取得失敗 {ex.GetType().Name})";
            }
        }

        /// <summary>
        /// スタジオのライト解決表 `Studio.Info.dicLightLoadInfo` の中身を報告する。
        /// アイテムと同じく `LoadExcelDataCoroutine` の中で構築されるので、
        /// 我々が回しているコルーチンで埋まっているはず。埋まっていなければ
        /// ライトの実体化はそもそも成立しない。
        ///
        /// `LightLoadInfo` は `Info.FileInfo` 派生なので bundlePath/fileName/manifest を持つ。
        /// `target` は All / Chara / Map の3値で、生成時の cullingMask を決める。
        /// </summary>
        private static void DumpLightLoadInfo()
        {
            try
            {
                Studio.Info info = Singleton<Studio.Info>.Instance;
                if (info == null || info.dicLightLoadInfo == null)
                {
                    Logger.LogWarning("[LIGHTDEF] dicLightLoadInfo が null");
                    return;
                }

                Logger.LogInfo($"[LIGHTDEF] dicLightLoadInfo: {info.dicLightLoadInfo.Count} 件");

                int n = 0;
                foreach (var kv in info.dicLightLoadInfo)
                {
                    if (n++ >= 12) { Logger.LogInfo("[LIGHTDEF]   …以下省略"); break; }
                    Studio.Info.LightLoadInfo li = kv.Value;
                    if (li == null) { Logger.LogInfo($"[LIGHTDEF]   no={kv.Key} (null)"); continue; }

                    Logger.LogInfo($"[LIGHTDEF]   no={kv.Key} target={li.target} name='{li.name}' " +
                                   $"bundle='{li.bundlePath}' file='{li.fileName}' manifest='{li.manifest}'");
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[LIGHTDEF] 取得に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 「環境光を切ったのに明るい」を切り分けるための棚卸し。
        ///
        /// `EnvironmentLightObjectsVisible` が触るのは**リスト内の GameObject だけ**。
        /// 次のものには一切影響しないので、残光の出どころはここに挙がる。
        ///   - RenderSettings の環境光（Skybox / Gradient / Color）。GameObject ではない
        ///   - リフレクションプローブ
        ///   - Importer が持ち込んだシーンやキャラ側の Light
        ///
        /// 重いので毎フレームは呼ばない。実測値が変化したときだけ1回出す。
        /// </summary>
        private static void DumpLightInventory()
        {
            try
            {
                Logger.LogInfo("[LIGHT] ---- 照明の棚卸し ----");
                // Trilight では sky/equator/ground の3色が効く。
                // ambientIntensity は Trilight では効かない（実測済み）が、
                // モードが Skybox に変わっていたときの手掛かりとして残す。
                Logger.LogInfo($"[LIGHT]   RenderSettings: ambientMode={RenderSettings.ambientMode} " +
                               $"intensity={RenderSettings.ambientIntensity:F2}");
                Logger.LogInfo($"[LIGHT]     sky={RenderSettings.ambientSkyColor} " +
                               $"equator={RenderSettings.ambientEquatorColor} " +
                               $"ground={RenderSettings.ambientGroundColor}");
                Logger.LogInfo($"[LIGHT]   skybox={(RenderSettings.skybox != null ? RenderSettings.skybox.name : "(なし)")} " +
                               $"reflection={RenderSettings.reflectionIntensity:F2} " +
                               $"fog={RenderSettings.fog}");

                Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
                int on = 0;
                foreach (Light l in lights) if (l != null && l.enabled && l.gameObject.activeInHierarchy) on++;

                Logger.LogInfo($"[LIGHT]   Light コンポーネント: {on}/{lights.Length} 有効");

                int shown = 0;
                foreach (Light l in lights)
                {
                    if (l == null || !l.enabled || !l.gameObject.activeInHierarchy) continue;
                    if (shown++ >= 12) { Logger.LogInfo("[LIGHT]     …以下省略"); break; }

                    Transform t = l.transform;
                    string path = t.name;
                    while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }

                    Logger.LogInfo($"[LIGHT]     {l.type} '{path}' intensity={l.intensity:F2} " +
                                   $"color={l.color} range={l.range:F1} mask=0x{l.cullingMask:X} " +
                                   $"({DescribeLayerMask(l.cullingMask)})");
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[LIGHT] 棚卸しに失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// cullingMask のビットをレイヤー名へ。0x400 が本当に Chara かを推測せず確かめるため。
        /// </summary>
        private static string DescribeLayerMask(int mask)
        {
            if (mask == ~0) return "全レイヤー";

            var names = new List<string>();
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                string n = LayerMask.LayerToName(i);
                names.Add(string.IsNullOrEmpty(n) ? i.ToString() : n);
                if (names.Count >= 8) { names.Add("…"); break; }
            }
            return (names.Count == 0) ? "なし" : string.Join(",", names.ToArray());
        }

        private static bool IsVanillaAmbientLightOn()
        {
            try
            {
                return global::Manager.Config.GraphicData.AmbientLight;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[MAP] 環境光の取得に失敗: {ex.Message}");
                return true;
            }
        }

        private static void SetVanillaAmbientLight(bool on)
        {
            try
            {
                if (global::Manager.Config.GraphicData.AmbientLight == on) return;
                global::Manager.Config.GraphicData.AmbientLight = on;
                Logger.LogInfo($"[MAP] バニラ環境光: {(on ? "ON" : "OFF")}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[MAP] 環境光の変更に失敗: {ex.Message}");
            }
        }

        private static void SetVanillaMapVisible(bool visible)
        {
            try
            {
                if (global::Manager.Config.GraphicData.Map == visible) return;
                global::Manager.Config.GraphicData.Map = visible;
                Logger.LogInfo($"[MAP] バニラマップ: {(visible ? "表示" : "非表示")}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[MAP] 表示状態の変更に失敗: {ex.Message}");
            }
        }

        // ==================== Item Management ====================
        private void LoadSelectedZipmod()
        {
            if (selectedZipmodIndex < 0 || selectedZipmodIndex >= zipmodList.Count)
            {
                Logger.LogWarning("[LOAD] No zipmod selected!");
                return;
            }

            string zipmodFileName = zipmodList[selectedZipmodIndex];
            Logger.LogInfo($"[LOAD] Loading zipmod: {zipmodFileName}");

            StartCoroutine(LoadZipmodRoutine(zipmodFileName, null, "LOAD", null));
        }

        /// <summary>
        /// zipmodを1件ロードする共通ルーチン。通常ロードとConfig復元の両方がこれを使う。
        /// savedTransform が null なら既定座標、非nullならその座標を適用する。
        /// v0.6.7.0: 従来は通常ロード用とConfig復元用に処理が二重化しており、Config側だけが
        /// 壊れていた。1本化して再発を防ぐ。
        /// </summary>
        private IEnumerator LoadZipmodRoutine(string zipmodFileName, MapItemData savedTransform, string logTag, Action<bool> onComplete)
        {
            // ---- zipmodの実パスを解決 ----
            string zipmodPath = null;

            try
            {
                string direct = Path.Combine(DefaultZipmodFolder.Value, zipmodFileName);
                if (File.Exists(direct))
                {
                    zipmodPath = direct;
                }
                else if (Directory.Exists(DefaultZipmodFolder.Value))
                {
                    string[] found = Directory.GetFiles(DefaultZipmodFolder.Value, zipmodFileName, SearchOption.AllDirectories);
                    if (found.Length > 0) zipmodPath = found[0];
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{logTag}] Path resolution failed ({zipmodFileName}): {ex.Message}");
            }

            if (zipmodPath == null)
            {
                Logger.LogError($"[{logTag}] Zipmod file not found: {zipmodFileName}");
                if (onComplete != null) onComplete(false);
                yield break;
            }

            Logger.LogInfo($"[{logTag}] Zipmod path: {zipmodPath}");

            // ---- manifest.xml ----
            string guid = null;
            string modName = null;
            string author = null;

            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipmodPath))
                {
                    ZipArchiveEntry manifestEntry = archive.GetEntry("manifest.xml");
                    if (manifestEntry != null)
                    {
                        using (Stream stream = manifestEntry.Open())
                        using (StreamReader reader = new StreamReader(stream))
                        {
                            XDocument doc = XDocument.Parse(reader.ReadToEnd());
                            guid = doc.Root.Element("guid")?.Value;
                            modName = doc.Root.Element("name")?.Value;
                            author = doc.Root.Element("author")?.Value;

                            Logger.LogInfo($"[{logTag}] GUID: {guid} / Name: {modName} / Author: {author}");
                        }
                    }
                    else
                    {
                        Logger.LogWarning($"[{logTag}] manifest.xml not found in zipmod");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{logTag}] Failed to read manifest: {ex.Message}");
            }

            // 保存時のGUIDと一致しなければ警告。ファイル名は同じでも中身が差し替わった場合を検知する
            if (savedTransform != null && !string.IsNullOrEmpty(savedTransform.guid)
                && !string.IsNullOrEmpty(guid) && savedTransform.guid != guid)
            {
                Logger.LogWarning($"[{logTag}] GUID mismatch for {zipmodFileName}: saved='{savedTransform.guid}' actual='{guid}'");
            }

            // ---- シーンを含むAssetBundleを探す ----
            AssetBundle loadedBundle = null;
            string bundlePathInZip = null;

            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipmodPath))
                {
                    var unity3dEntries = archive.Entries
                        .Where(e => (e.FullName.StartsWith("abdata/", StringComparison.OrdinalIgnoreCase) ||
                                     e.FullName.StartsWith("abdata\\", StringComparison.OrdinalIgnoreCase))
                                 && e.FullName.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    Logger.LogInfo($"[{logTag}] Found {unity3dEntries.Count} .unity3d files in zipmod");

                    foreach (var entry in unity3dEntries)
                    {
                        try
                        {
                            using (Stream stream = entry.Open())
                            {
                                byte[] bundleData = new byte[entry.Length];
                                int totalRead = 0;
                                int bytesRead;

                                while (totalRead < entry.Length &&
                                       (bytesRead = stream.Read(bundleData, totalRead, (int)entry.Length - totalRead)) > 0)
                                {
                                    totalRead += bytesRead;
                                }

                                AssetBundle tempBundle = AssetBundle.LoadFromMemory(bundleData);

                                if (tempBundle != null)
                                {
                                    if (tempBundle.GetAllScenePaths().Length > 0)
                                    {
                                        Logger.LogInfo($"[{logTag}] Scene bundle: {entry.FullName} ({totalRead} bytes)");
                                        loadedBundle = tempBundle;
                                        bundlePathInZip = entry.FullName;
                                        break;
                                    }

                                    tempBundle.Unload(false);
                                }
                                else
                                {
                                    Logger.LogWarning($"[{logTag}] LoadFromMemory returned null: {entry.FullName}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.LogError($"[{logTag}] Error loading {entry.FullName}: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{logTag}] Error searching zipmod: {ex.Message}");
            }

            if (loadedBundle == null)
            {
                // シーンバンドルが無い ＝ アイテム形式のMOD。
                // `[Map] Jet From AEW` のように名前がマップでも、中身は
                // ItemList_*.csv ＋ data_prefab_*.unity3d の普通のスタジオアイテム、
                // というMODが studiomap 配下だけで11件ある。
                // **スタジオのUI上では見分けがつかない**ので、こちらで判別して経路を切り替える。
                bool itemOk = false;
                yield return StartCoroutine(LoadZipmodAsItemsRoutine(
                    zipmodPath, zipmodFileName, guid, modName, savedTransform, logTag, r => itemOk = r));

                if (onComplete != null) onComplete(itemOk);
                yield break;
            }

            // ---- シーンをAdditiveでロード ----
            string scenePath = loadedBundle.GetAllScenePaths()[0];
            string sceneName = Path.GetFileNameWithoutExtension(scenePath);
            Logger.LogInfo($"[{logTag}] Loading scene: {sceneName}");

            // ロード前のシーンハンドルを控え、増えた分を新シーンとして特定する。
            // GetSceneByName では同名シーンを取り違えるため。
            HashSet<int> beforeHandles = new HashSet<int>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                beforeHandles.Add(SceneManager.GetSceneAt(i).handle);
            }

            AsyncOperation asyncLoad = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);

            while (asyncLoad != null && !asyncLoad.isDone)
            {
                yield return null;
            }

            Scene loadedScene = default(Scene);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!beforeHandles.Contains(s.handle))
                {
                    loadedScene = s;
                    break;
                }
            }

            if (!loadedScene.IsValid() || !loadedScene.isLoaded)
            {
                Logger.LogError($"[{logTag}] Scene not found after loading: {sceneName}");
                loadedBundle.Unload(true);
                if (onComplete != null) onComplete(false);
                yield break;
            }

            Logger.LogInfo($"[{logTag}] Scene loaded: {loadedScene.name}");

            // ---- アイテム登録 ----
            StudioMapItem item = new StudioMapItem
            {
                zipmodFileName = zipmodFileName,
                guid = guid,
                modName = modName,
                assetBundlePath = bundlePathInZip,
                loadedBundle = loadedBundle,
                loadedScene = loadedScene,
                position = (savedTransform != null)
                    ? new Vector3(savedTransform.posX, savedTransform.posY, savedTransform.posZ)
                    : Vector3.zero,
                rotationY = (savedTransform != null) ? savedTransform.rotationY : 0f,
                // scale=0 の設定ファイルを読むと不可視になるため下限で保護する
                scale = (savedTransform != null && savedTransform.scale > 0.001f) ? savedTransform.scale : 1.0f
            };

            GameObject[] rootObjs = loadedScene.GetRootGameObjects();
            item.rootObjects.AddRange(rootObjs);

            loadedItems.Add(item);
            if (!isConfigLoading) SelectOnly(item);
            Logger.LogInfo($"[{logTag}] Loaded {zipmodFileName} ({rootObjs.Length} root objects)");

            // v0.6.6.0: 親コンテナへ再親子付けしてから Transform を適用する
            SetupContainer(item, loadedScene, rootObjs, logTag);
            ApplyItemTransform(item);

            if (ShowDebugInfo.Value)
            {
                LogMaterialDiagnostics(item);
            }

            // Config復元中はバニラマップの制御を呼び出し側（LoadConfigRoutine）に任せる
            if (!isConfigLoading && loadedItems.Count == 1)
            {
                Logger.LogInfo($"[{logTag}] First item loaded - auto-hiding vanilla map");
                SetVanillaMapVisible(false);
                SetVanillaAmbientLight(false);
            }

            if (onComplete != null) onComplete(true);
        }

        /// <summary>
        /// シーンを含まないzipmodを、同梱の ItemList_*.csv を読んで実体化する。
        ///
        /// **バンドルのファイル名は判別に使えない**（`japanee.unity3d` `alchouse.unity3d`
        /// `schoolbus.unity3d` など命名がバラバラ）。確実なのは
        /// **同梱CSVが `Map_*.csv` か `ItemList_*.csv` か**だけ。
        ///
        /// CSVの列は `ID,BigCategory,MidCategory,Name,Manifest,Bundle,Object,...`。
        /// ここで使うのは Manifest(4) / Bundle(5) / Object(6) と、表示名の Name(3)。
        /// **ID は使わない** ― Sideloader が実行時に振り直すため zip 内の値とは一致しないが、
        /// Bundle/Object/Manifest は書き換わらないのでそのまま使える。
        /// </summary>
        private IEnumerator LoadZipmodAsItemsRoutine(string zipmodPath, string zipmodFileName,
                                                     string guid, string modName,
                                                     MapItemData savedTransform, string logTag,
                                                     Action<bool> onComplete)
        {
            // {manifest, bundle, object, name}
            List<string[]> rows = new List<string[]>();

            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipmodPath))
                {
                    foreach (ZipArchiveEntry e in archive.Entries)
                    {
                        string fn = Path.GetFileName(e.FullName);
                        if (!fn.StartsWith("ItemList_", StringComparison.OrdinalIgnoreCase)
                            || !fn.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) continue;

                        using (StreamReader sr = new StreamReader(e.Open()))
                        {
                            string line;
                            while ((line = sr.ReadLine()) != null)
                            {
                                string[] c = line.Split(',');
                                if (c.Length < 7) continue;

                                // ヘッダ行は先頭が整数でないので弾ける。
                                // 本体は Skip(2) だがCSVによって行数が違うため、この判定のほうが安全
                                int dummy;
                                if (!int.TryParse(c[0].Trim(), out dummy)) continue;

                                string bundle = c[5].Trim();
                                string obj = c[6].Trim();
                                if (bundle.Length == 0 || obj.Length == 0) continue;

                                rows.Add(new[] { c[4].Trim(), bundle, obj, c[3].Trim() });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{logTag}] ItemList の読み取りに失敗: {ex.GetType().Name}: {ex.Message}");
            }

            if (rows.Count == 0)
            {
                Logger.LogError($"[{logTag}] シーンもアイテム定義も見つからない: {zipmodFileName}");
                if (onComplete != null) onComplete(false);
                yield break;
            }

            Logger.LogInfo($"[{logTag}] シーン無し。アイテム形式として {rows.Count} 件を生成する");

            GameObject container = new GameObject(
                $"HS2Importer_Items_{Path.GetFileNameWithoutExtension(zipmodFileName)}");
            container.transform.position = Vector3.zero;
            container.transform.rotation = Quaternion.identity;
            container.transform.localScale = Vector3.one;

            int spawned = 0, failed = 0;

            foreach (string[] r in rows)
            {
                try
                {
                    LoadModDependencies(r[1], r[0], "ITEMS");   // v0.23.3.0
                    GameObject prefab = CommonLib.LoadAsset<GameObject>(r[1], r[2], false, r[0]);
                    if (prefab == null)
                    {
                        failed++;
                        Logger.LogWarning($"[{logTag}] アセット取得失敗 " +
                                          $"bundle='{r[1]}' file='{r[2]}' manifest='{r[0]}'");
                    }
                    else
                    {
                        GameObject go = UnityEngine.Object.Instantiate(prefab);
                        go.name = string.IsNullOrEmpty(r[3]) ? r[2] : r[3];
                        go.transform.SetParent(container.transform, false);
                        spawned++;
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    Logger.LogWarning($"[{logTag}] 生成失敗 '{r[2]}' {ex.GetType().Name}: {ex.Message}");
                }

                yield return null;   // 1件ごとに譲る。多数入ったMODで固まらないように
            }

            if (spawned == 0)
            {
                Logger.LogError($"[{logTag}] アイテムを1件も生成できなかった: {zipmodFileName}");
                UnityEngine.Object.Destroy(container);
                if (onComplete != null) onComplete(false);
                yield break;
            }

            // zipmod として登録する（isScenePng=false）。設定の保存／復元は従来どおり
            // ファイル名で LoadZipmodRoutine を呼び直す形になり、こちらへも自然に戻ってくる。
            StudioMapItem item = new StudioMapItem
            {
                zipmodFileName = zipmodFileName,
                guid = guid,
                modName = modName,
                isScenePng = false,
                loadedBundle = null,
                position = (savedTransform != null)
                    ? new Vector3(savedTransform.posX, savedTransform.posY, savedTransform.posZ)
                    : Vector3.zero,
                rotationY = (savedTransform != null) ? savedTransform.rotationY : 0f,
                scale = (savedTransform != null && savedTransform.scale > 0.001f) ? savedTransform.scale : 1f,
                containerObject = container
            };
            item.rootObjects.Add(container);
            loadedItems.Add(item);
            if (!isConfigLoading) SelectOnly(item);

            ApplyItemTransform(item);
            RebindStaticBatchRoot(item, logTag);

            Logger.LogInfo($"[{logTag}] アイテム形式で読み込み完了: 生成={spawned}, 失敗={failed}");

            if (!isConfigLoading && loadedItems.Count == 1)
            {
                Logger.LogInfo($"[{logTag}] First item loaded - auto-hiding vanilla map");
                SetVanillaMapVisible(false);
                SetVanillaAmbientLight(false);
            }

            if (onComplete != null) onComplete(true);
        }

        private void UnloadAllItems()
        {
            DestroyGroupContainer();
            ClearConfigName("全アイテムをアンロード");
            Logger.LogInfo($"[UNLOAD] Unloading all {loadedItems.Count} items");

            foreach (var item in loadedItems)
            {
                try
                {
                    if (item.loadedScene.isLoaded)
                    {
                        SceneManager.UnloadSceneAsync(item.loadedScene);
                    }

                    if (item.loadedBundle != null)
                    {
                        item.loadedBundle.Unload(true);
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[UNLOAD] Error: {ex.Message}");
                }
            }

            loadedItems.Clear();
            undoStack.Clear();
            redoStack.Clear();

            Logger.LogInfo("[UNLOAD] All items unloaded");
        }

        // ==================== 一時グループコンテナ (v0.10.0.0) ====================
        // 複数選択時に「各アイテムへ同じ移動量を足す」方式は採らない。移動は成立するが、
        // 各アイテムが自分の原点で回るため回転とスケールが破綻する。
        // 選択範囲の中心に一時的な親を作り、worldPositionStays:true で子にしてから
        // 一時親にのみTransformを適用する（＝グループ中心がピボット）。
        //
        // スライダー操作のたびに子のワールドTransformを各アイテムへ焼き戻す。
        // こうしておけばグループ状態のまま設定を保存しても値がズレない。

        private void SyncGroupContainer()
        {
            List<StudioMapItem> sel = loadedItems.FindAll(x => x.selected);

            // 顔ぶれが変わっていなければ何もしない
            bool same = (groupContainer != null) && (sel.Count == groupMembers.Count);
            if (same)
            {
                for (int i = 0; i < sel.Count; i++)
                {
                    if (sel[i] != groupMembers[i]) { same = false; break; }
                }
            }
            if (same) return;

            DestroyGroupContainer();
            if (sel.Count < 2) return;

            Vector3 center = Vector3.zero;
            foreach (StudioMapItem it in sel) center += it.position;
            center /= sel.Count;

            groupContainer = new GameObject("HS2Importer_GroupPivot");
            groupContainer.transform.position = center;
            groupContainer.transform.rotation = Quaternion.identity;
            groupContainer.transform.localScale = Vector3.one;

            foreach (StudioMapItem it in sel)
            {
                if (it.containerObject != null)
                    it.containerObject.transform.SetParent(groupContainer.transform, true);
            }

            groupMembers.Clear();
            groupMembers.AddRange(sel);

            groupPosition = center;
            groupRotationY = 0f;
            groupScale = 1f;

            Logger.LogInfo($"[GROUP] 一時グループを生成: {sel.Count}件 center={center}");
        }

        private void DestroyGroupContainer()
        {
            if (groupContainer == null) { groupMembers.Clear(); return; }

            for (int i = groupContainer.transform.childCount - 1; i >= 0; i--)
            {
                groupContainer.transform.GetChild(i).SetParent(null, true);
            }

            BakeGroupTransforms();

            // 親子付けでコンテナが一時親のシーンへ移っている。元のシーンへ戻さないと
            // シーンアンロード時に破棄されず残る。
            foreach (StudioMapItem it in groupMembers)
            {
                if (it.containerObject == null) continue;
                if (it.loadedScene.IsValid() && it.loadedScene.isLoaded)
                    SceneManager.MoveGameObjectToScene(it.containerObject, it.loadedScene);
            }

            UnityEngine.Object.Destroy(groupContainer);
            groupContainer = null;
            groupMembers.Clear();

            Logger.LogInfo("[GROUP] 一時グループを解除");
        }

        private void ApplyGroupTransform()
        {
            if (groupContainer == null) return;

            groupContainer.transform.position = groupPosition;
            groupContainer.transform.rotation = Quaternion.Euler(0f, groupRotationY, 0f);
            groupContainer.transform.localScale = Vector3.one * groupScale;

            BakeGroupTransforms();
        }

        /// <summary>
        /// グループの子のワールドTransformを各アイテムの保存値へ焼き戻す。
        /// グループ回転はY軸のみ・スケールは均一なので、子に任意軸の回転や
        /// 非均一スケールが乗ることはなく、現在のデータモデルで表現できる。
        /// </summary>
        private void BakeGroupTransforms()
        {
            foreach (StudioMapItem it in groupMembers)
            {
                if (it.containerObject == null) continue;
                Transform t = it.containerObject.transform;
                it.position = t.position;
                it.rotationY = t.eulerAngles.y;
                it.scale = t.lossyScale.x;
            }
        }

        // ==================== UNDO (座標操作のみ) ====================
        // GUIUtility.hotControl の 0→非0 / 非0→0 で 1ドラッグ＝1ステップ に区切る
        // （カメラ抑止で既に使っている仕組みの流用）。
        // 1ステップは読み込み済み全アイテムのまとめてスナップショット。単体操作と
        // グループ操作を区別せず扱えるうえ、Vector3数個×数十件なので20段でも誤差。
        // 追加・削除のUNDOは実装しない（復元にシーン再解析とアセット再生成で数秒かかる）。

        private void BeginTransformEdit()
        {
            if (GUIUtility.hotControl != 0)
            {
                if (undoPending) return;   // 同じドラッグの続き
                undoPending = true;
                PushUndoSnapshot();
            }
            else
            {
                // テキスト入力など。連打を1ステップにまとめる
                if (Time.realtimeSinceStartup - lastUndoPushTime < 0.6f) return;
                PushUndoSnapshot();
            }
        }

        // v0.30.2.0: やり直し（Redo）を足した（2026-12-16 作者）。
        // 取り消すときに今の状態を redoStack へ積み、やり直すときは逆に undoStack へ積む。
        // 新しく動かしたら（PushUndoSnapshot）やり直しの履歴は捨てる。スタジオの UndoRedoManager と同じ決まり
        private TransformSnapshot TakeTransformSnapshot()
        {
            TransformSnapshot snap = new TransformSnapshot();
            foreach (StudioMapItem it in loadedItems)
            {
                snap.items.Add(it);
                snap.positions.Add(it.position);
                snap.rotations.Add(it.rotationY);
                snap.scales.Add(it.scale);
            }
            return snap;
        }

        private static void PushLimited(List<TransformSnapshot> stack, TransformSnapshot snap)
        {
            stack.Add(snap);
            while (stack.Count > UndoMax) stack.RemoveAt(0);
        }

        private void PushUndoSnapshot()
        {
            PushLimited(undoStack, TakeTransformSnapshot());
            redoStack.Clear();
            lastUndoPushTime = Time.realtimeSinceStartup;
        }

        private void PerformUndo()
        {
            if (undoStack.Count == 0) return;
            TransformSnapshot snap = undoStack[undoStack.Count - 1];
            undoStack.RemoveAt(undoStack.Count - 1);
            PushLimited(redoStack, TakeTransformSnapshot());
            int restored = RestoreTransformSnapshot(snap);
            Logger.LogInfo($"[UNDO] {restored}件を戻した（残り{undoStack.Count}段、やり直し{redoStack.Count}段）");
        }

        private void PerformRedo()
        {
            if (redoStack.Count == 0) return;
            TransformSnapshot snap = redoStack[redoStack.Count - 1];
            redoStack.RemoveAt(redoStack.Count - 1);
            PushLimited(undoStack, TakeTransformSnapshot());
            int restored = RestoreTransformSnapshot(snap);
            Logger.LogInfo($"[REDO] {restored}件をやり直した（取り消し{undoStack.Count}段、残り{redoStack.Count}段）");
        }

        private int RestoreTransformSnapshot(TransformSnapshot snap)
        {
            // グループを組んだまま戻すと一時親の行列が二重に掛かる。一度畳む。
            // （今の状態の控えは畳む前に取ってある。グループの値は操作のたびに各アイテムへ焼き戻しているので、それで足りる）
            DestroyGroupContainer();

            int restored = 0;
            for (int i = 0; i < snap.items.Count; i++)
            {
                StudioMapItem it = snap.items[i];
                if (!loadedItems.Contains(it)) continue;   // 既に削除済み

                it.position = snap.positions[i];
                it.rotationY = snap.rotations[i];
                it.scale = snap.scales[i];
                ApplyItemTransform(it);
                restored++;
            }

            // 選択が生きていればグループを組み直す
            SyncGroupContainer();
            return restored;
        }

        // ==================== 削除 ====================

        /// <summary>
        /// 読み込み状態を初期化する。アンロードの完了を待つ必要があるので
        /// UnloadAllItemsRoutine を使う（待たずにバンドルを解放すると再ロードに失敗する）。
        /// </summary>
        private IEnumerator ClearAllItemsRoutine(bool alsoMapEdit)
        {
            int before = loadedItems.Count;
            Logger.LogInfo($"[CLEAR] 読み込み状態を初期化: {before} 件");

            clearRunning = true;
            yield return StartCoroutine(UnloadAllItemsRoutine());
            clearRunning = false;

            SetVanillaMapVisible(true);
            SetVanillaAmbientLight(true);
            RestoreVanillaColorGrading("配置状況を初期化");
            RestoreVanillaAmbient("配置状況を初期化");
            RestoreVanillaCharaLight("配置状況を初期化");
            // v0.28.0.1: エディタでいじった元のマップの編集もやめる（編集なしの設定を読み込んだときと同じ）
            int mapEdits = alsoMapEdit ? MapEditorBridge.Count() : 0;
            if (mapEdits > 0) MapEditorBridge.Import(MapEditFormat.Version, null);
            Logger.LogInfo($"[CLEAR] 初期化完了（{before} 件を解放" + (mapEdits > 0 ? $"、マップの編集 {mapEdits} をやめた" : "") + "）");
        }

        private void DeleteSelectedItems()
        {
            List<StudioMapItem> targets = loadedItems.FindAll(x => x.selected);
            if (targets.Count == 0)
            {
                Logger.LogWarning("[DELETE] 選択されていない");
                return;
            }

            // 一時親にぶら下げたまま消すと親子関係が壊れる
            DestroyGroupContainer();

            foreach (StudioMapItem item in targets) DeleteItem(item);

            foreach (StudioMapItem it in loadedItems) it.selected = false;

            Logger.LogInfo($"[DELETE] {targets.Count}件を削除。残り {loadedItems.Count} 件");

            if (loadedItems.Count == 0)
            {
                Logger.LogInfo("[DELETE] No items left - auto-showing vanilla map");
                SetVanillaMapVisible(true);
                SetVanillaAmbientLight(true);
                RestoreVanillaColorGrading("全アイテムを削除した");
                RestoreVanillaAmbient("全アイテムを削除した");
                RestoreVanillaCharaLight("全アイテムを削除した");

                // 全部消えた ＝ プレイ空間がバニラに戻った。ここでだけ対応を切る
                ClearConfigName("全アイテムを削除した");
            }
        }

        private void DeleteItem(StudioMapItem item)
        {
            Logger.LogInfo($"[DELETE] Unloading item: {item.zipmodFileName}");

            try
            {
                if (item.loadedScene.isLoaded)
                {
                    SceneManager.UnloadSceneAsync(item.loadedScene);
                    Logger.LogInfo($"[DELETE] Scene unloaded: {item.loadedScene.name}");
                }

                if (item.loadedBundle != null)
                {
                    item.loadedBundle.Unload(true);
                    Logger.LogInfo("[DELETE] Bundle unloaded");
                }

                // シーン取り込み分は Unity Scene に属さない。またグループ化で元のシーンから
                // 移動している場合もあるため、コンテナは常に明示的に破棄する。
                if (item.containerObject != null)
                {
                    UnityEngine.Object.Destroy(item.containerObject);
                    item.containerObject = null;
                }

                loadedItems.Remove(item);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[ERROR] Failed to delete item: {ex.Message}");
            }
        }

        private void SelectOnly(StudioMapItem item)
        {
            foreach (StudioMapItem it in loadedItems) it.selected = (it == item);
        }

        /// <summary>
        /// v0.6.6.0: 親コンテナを生成し、シーンの全rootObjectsをその子に移す。
        /// これによりrootObjects間の相対位置が保持され、Transformはコンテナ1点に集約される。
        /// </summary>
        private void SetupContainer(StudioMapItem item, Scene loadedScene, GameObject[] rootObjs, string logTag)
        {
            // コンテナは原点・無回転・等倍で生成する。
            // ここが単位変換になっているため SetParent(worldPositionStays:true) が
            // 各rootObjectのローカル座標＝元のワールド座標をそのまま引き継ぐ。
            GameObject container = new GameObject($"HS2Importer_Container_{loadedScene.name}");
            container.transform.position = Vector3.zero;
            container.transform.rotation = Quaternion.identity;
            container.transform.localScale = Vector3.one;

            // ロード先シーンへ移動しておくと、シーンアンロード時に一緒に破棄される。
            // MoveGameObjectToSceneはルート要素であることが前提のため、子を付ける前に実行する。
            SceneManager.MoveGameObjectToScene(container, loadedScene);

            int reparented = 0;
            foreach (GameObject rootObj in rootObjs)
            {
                if (rootObj == null || rootObj == container) continue;

                rootObj.transform.SetParent(container.transform, true);
                reparented++;
            }

            item.containerObject = container;
            Logger.LogInfo($"[{logTag}] Container created: {container.name} ({reparented} root objects reparented)");

            // v0.6.8.0: 静的バッチ済みメッシュをコンテナに追従させる
            RebindStaticBatchRoot(item, logTag);
        }

        // ==================== 静的バッチ対応 (v0.6.8.0) ====================
        // 静的バッチ済みメッシュは頂点が「バッチルートの座標空間」で焼き込まれている。
        // ルート未設定だと頂点がワールド絶対座標として扱われるため、親をどれだけ動かしても
        // 描画が追従しない（実機のPROBEで確認済み）。
        // バッチルートを親コンテナに差し替えることで、コンテナの行列が乗るようにする。
        // staticBatchRootTransform は internal のためリフレクション経由で触る。

        private static PropertyInfo staticBatchRootProp;
        private static bool staticBatchRootPropResolved = false;

        private static PropertyInfo GetStaticBatchRootProperty()
        {
            if (staticBatchRootPropResolved) return staticBatchRootProp;
            staticBatchRootPropResolved = true;

            try
            {
                staticBatchRootProp = typeof(Renderer).GetProperty(
                    "staticBatchRootTransform",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[BATCH] Failed to resolve staticBatchRootTransform: {ex.Message}");
            }

            return staticBatchRootProp;
        }

        private void RebindStaticBatchRoot(StudioMapItem item, string logTag)
        {
            if (item.containerObject == null) return;

            PropertyInfo prop = GetStaticBatchRootProperty();
            MethodInfo getter = (prop != null) ? prop.GetGetMethod(true) : null;
            MethodInfo setter = (prop != null) ? prop.GetSetMethod(true) : null;

            if (getter == null || setter == null)
            {
                Logger.LogWarning($"[{logTag}] [BATCH] staticBatchRootTransform を取得できません。" +
                                  "静的バッチ済みMODは移動できません");
                return;
            }

            Transform containerTf = item.containerObject.transform;
            int batched = 0, rebound = 0, alreadyRooted = 0, failed = 0;
            string firstError = null;

            foreach (Renderer r in item.containerObject.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.isPartOfStaticBatch) continue;
                batched++;

                try
                {
                    Transform current = getter.Invoke(r, null) as Transform;

                    if (current != null)
                    {
                        // 既にルートが設定されているものを差し替えると座標が飛ぶ。触らない。
                        alreadyRooted++;
                        continue;
                    }

                    setter.Invoke(r, new object[] { containerTf });
                    rebound++;
                }
                catch (Exception ex)
                {
                    failed++;
                    if (firstError == null) firstError = $"'{r.name}': {ex.Message}";
                }
            }

            Logger.LogInfo($"[{logTag}] [BATCH] staticBatch renderers={batched}, rebound={rebound}, " +
                           $"alreadyRooted={alreadyRooted}, failed={failed}");

            if (firstError != null)
                Logger.LogError($"[{logTag}] [BATCH] Rebind failed on {firstError}");

            if (batched > 0 && rebound == 0)
                Logger.LogWarning($"[{logTag}] [BATCH] 1件も差し替えられませんでした。" +
                                  "このMODは移動できない可能性があります");
        }

        /// <summary>
        /// ロード直後のマテリアル状態を出力する。テクスチャ未反映問題(課題2)の切り分け用。
        /// r.materials はマテリアルの複製を生成してリークするため、必ず sharedMaterials を使う。
        /// </summary>
        private void LogMaterialDiagnostics(StudioMapItem item)
        {
            const int LOG_LIMIT = 30;

            int rendererCount = 0;
            int materialCount = 0;
            int nullMaterial = 0;
            int errorShader = 0;
            int noMainTexProperty = 0;
            int nullMainTexture = 0;
            int logged = 0;

            try
            {
                Logger.LogInfo($"[DIAG] ===== Material diagnostics: {item.zipmodFileName} =====");

                foreach (GameObject rootObj in item.rootObjects)
                {
                    if (rootObj == null) continue;

                    foreach (Renderer renderer in rootObj.GetComponentsInChildren<Renderer>(true))
                    {
                        rendererCount++;

                        foreach (Material mat in renderer.sharedMaterials)
                        {
                            if (mat == null)
                            {
                                nullMaterial++;
                                continue;
                            }

                            materialCount++;

                            string shaderName = (mat.shader != null) ? mat.shader.name : "(null shader)";
                            bool isErrorShader = shaderName.Contains("InternalErrorShader");
                            if (isErrorShader) errorShader++;

                            // _MainTex を持たないシェーダーで mat.mainTexture に触れると例外になる
                            bool hasMainTex = mat.HasProperty("_MainTex");
                            Texture mainTex = hasMainTex ? mat.mainTexture : null;

                            if (!hasMainTex) noMainTexProperty++;
                            else if (mainTex == null) nullMainTexture++;

                            if (logged < LOG_LIMIT)
                            {
                                string texLabel = !hasMainTex
                                    ? "(no _MainTex property)"
                                    : (mainTex != null ? mainTex.name : "NULL");

                                Logger.LogInfo($"[DIAG]   {renderer.name} / Mat={mat.name} / Shader={shaderName} / MainTex={texLabel}");
                                logged++;
                            }
                        }
                    }
                }

                if (materialCount + nullMaterial > logged)
                {
                    Logger.LogInfo($"[DIAG]   ... (残りは省略。上限{LOG_LIMIT}件)");
                }

                Logger.LogInfo($"[DIAG] Renderers={rendererCount}, Materials={materialCount}, NullMaterial={nullMaterial}");
                Logger.LogInfo($"[DIAG] ErrorShader={errorShader}, NoMainTexProperty={noMainTexProperty}, NullMainTexture={nullMainTexture}");

                // 判定指針（引継書13 Step1 の対応表）
                if (errorShader > 0)
                    Logger.LogWarning($"[DIAG] => シェーダー欠落の疑い ({errorShader}件がInternalErrorShader)");
                else if (nullMainTexture > 0)
                    Logger.LogWarning($"[DIAG] => テクスチャ未同梱／依存バンドル未解決の疑い ({nullMainTexture}件がNULL)");
                else if (materialCount > 0)
                    Logger.LogInfo("[DIAG] => マテリアル・シェーダー・テクスチャは正常。描画されない場合はレンダリング側を疑うこと");
                else
                    Logger.LogWarning("[DIAG] => Rendererまたはマテリアルが存在しない");

                Logger.LogInfo("[DIAG] ==========================================");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[DIAG] Diagnostics failed: {ex.Message}");
            }
        }

        /// <summary>
        /// v0.6.7.1(診断): Transform代入が実際の描画へ伝わっているかを切り分けるためのプローブ。
        /// Renderer.bounds はワールド空間なので、container.position を変えた後にこれが動かなければ
        /// 静的バッチング等でTransformに追従していないことが確定する。挙動は一切変更しない。
        /// </summary>
        private void LogTransformProbe(StudioMapItem item, string phase)
        {
            try
            {
                Logger.LogInfo($"[PROBE] --- {phase} --- items={loadedItems.Count} selected={CountSelected()} target='{item.zipmodFileName}'");

                if (item.containerObject == null)
                {
                    Logger.LogWarning("[PROBE]   container = NULL");
                    return;
                }

                Transform c = item.containerObject.transform;
                Logger.LogInfo($"[PROBE]   container pos={c.position} rot={c.eulerAngles} scale={c.localScale} childCount={c.childCount}");

                int n = 0;
                foreach (Transform t in c)
                {
                    Logger.LogInfo($"[PROBE]   child[{n}] '{t.name}' worldPos={t.position} localPos={t.localPosition} " +
                                   $"lossyScale={t.lossyScale} isStatic={t.gameObject.isStatic} active={t.gameObject.activeInHierarchy}");
                    if (++n >= 3) break;
                }

                n = 0;
                PropertyInfo sbProp = GetStaticBatchRootProperty();
                MethodInfo sbGetter = (sbProp != null) ? sbProp.GetGetMethod(true) : null;

                foreach (Renderer r in item.containerObject.GetComponentsInChildren<Renderer>(true))
                {
                    string batchRoot = "?";
                    if (sbGetter != null)
                    {
                        try
                        {
                            Transform t = sbGetter.Invoke(r, null) as Transform;
                            batchRoot = (t != null) ? t.name : "NULL";
                        }
                        catch { batchRoot = "(error)"; }
                    }

                    Logger.LogInfo($"[PROBE]   rend[{n}] '{r.name}' boundsCenter={r.bounds.center} " +
                                   $"isPartOfStaticBatch={r.isPartOfStaticBatch} batchRoot={batchRoot} " +
                                   $"isStatic={r.gameObject.isStatic} enabled={r.enabled}");
                    if (++n >= 5) break;
                }

                // 他に読み込み済みのアイテムがあれば、目視対象と選択対象のズレを検出するために併記する
                if (loadedItems.Count > 1)
                {
                    for (int i = 0; i < loadedItems.Count; i++)
                    {
                        StudioMapItem o = loadedItems[i];
                        string opos = (o.containerObject != null) ? o.containerObject.transform.position.ToString() : "(no container)";
                        Logger.LogInfo($"[PROBE]   item[{i}]{(o.selected ? " *SELECTED*" : "")} '{o.zipmodFileName}' containerPos={opos}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[PROBE] failed: {ex.Message}");
            }
        }

        private void ApplyItemTransform(StudioMapItem item)
        {
            try
            {
                if (item.containerObject == null)
                {
                    Logger.LogError($"[TRANSFORM] Container is missing for {item.zipmodFileName} - transform skipped");
                    return;
                }

                // v0.6.6.0: コンテナ1点にのみ適用する。
                // 旧実装は全rootObjectsに同一座標を代入しており、相対位置が失われていた。
                item.containerObject.transform.position = item.position;
                item.containerObject.transform.rotation = Quaternion.Euler(0, item.rotationY, 0);
                item.containerObject.transform.localScale = Vector3.one * item.scale;

                if (ShowDebugInfo.Value)
                {
                    Logger.LogInfo($"[TRANSFORM] Applied: Pos={item.position}, Rot={item.rotationY}, Scale={item.scale}");
                }

                // 診断: スライダ操作中にログが溢れないよう1秒に1回だけプローブする
                if (ShowDebugInfo.Value && Time.realtimeSinceStartup - lastProbeTime > 1.0f)
                {
                    lastProbeTime = Time.realtimeSinceStartup;
                    LogTransformProbe(item, "after apply");
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[ERROR] Failed to apply transform: {ex.Message}");
            }
        }

        // ==================== Zipmod List ====================
        private void RefreshZipmodList()
        {
            zipmodList.Clear();
            selectedZipmodIndex = -1;

            string folderPath = DefaultZipmodFolder.Value;
            if (!Directory.Exists(folderPath))
            {
                Logger.LogWarning($"[ZIPMOD] Folder not found: {folderPath}");
                return;
            }

            try
            {
                string[] files = Directory.GetFiles(folderPath, "*.zipmod", SearchOption.AllDirectories);
                zipmodList.AddRange(files.Select(f => Path.GetFileName(f)));

                Logger.LogInfo($"[ZIPMOD] Found {zipmodList.Count} zipmod files");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[ZIPMOD] Error scanning folder: {ex.Message}");
            }
        }
    }

    // ConfigurationManager へ渡す属性（v0.25.2.0）は、v0.40.0.0 で SME と共用の Shared/UiText.cs へ移した
    // （画面の名前と説明の訳、言語のラジオボタンも渡すため）
}
