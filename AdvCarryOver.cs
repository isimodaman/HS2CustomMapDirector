using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using PP = UnityEngine.Rendering.PostProcessing;

namespace HS2_ImporterCore
{
    /// <summary>
    /// v0.33.0.0（試作）: Blank Stage で H を終えたとき、CMD の配置を事後の ADV の背景に持ち越す（2026-12-20 作者）。
    /// 今までは事後の ADV が空の舞台で流れていた。
    ///
    /// なぜ消えていたか（逆コンパイルで確認）:
    ///   HScene.EndProcADV は黒へフェードしたあと `Scene.LoadReserve("ADV")` を呼ぶ。ADV のレベルは単独（Single）で読まれるので、
    ///   Unity が前のシーンの物を全部消す。CMD の物も、H のマップ（Blank Stage）ごとここで消えていた。
    ///   そのあと ADVMainScene.Start が `BaseMap.ChangeAsync(同じマップ番号)` で Blank Stage を読み直す。
    ///
    /// やること:
    ///   ① 持ち越す … LoadReserve("ADV") の直前（H がまだ生きていて、画面は黒）に、配置のコンテナを DontDestroyOnLoad へ移す。
    ///      同時に、シーンと一緒に消える物の控えを取る:
    ///        ・焼き込み照明 … 配置の Renderer が指している LightmapSettings の要素（テクスチャ）と、その番号・UV のずれ
    ///        ・RenderSettings … 環境光・フォグ・反射・スカイボックス（アクティブなシーン ＝ H の Blank Stage の値）
    ///        ・マップのポストプロセス … BaseMap の (default)/(user)/(color) のプロファイルの複製と weight（ScreenEffect が書いた色調整など）
    ///        ・映り込みのプローブ … BaseMap.reflectionProbe の enabled / 強さ / キューブマップ
    ///      OnHSceneEnd は持ち越し中なら配置を片付けない（設定名も DHH のキーもそのまま残る）。
    ///   ② 当て直す … ADV が Blank Stage を読み終えたら（BaseMap.mapRoot が立って isMapLoading が落ちた2フレーム後）、
    ///      控えを新しいマップへ当てる。焼き込み照明は今の LightmapSettings の後ろに足して、Renderer の番号を付け替える。
    ///      DHH は ADV でもカメラが替わって初期化し直すので、既存の WatchDhhInit が設定名の .dhs を当て直す。念のためここでも当てる。
    ///      焼き込み照明は Unity にシーンの読み書きで並べ直されることがあるので、ADV の間は 0.5 秒ごとに見張って戻す。
    ///   ③ 片付ける … ADV から別のシーンへ移る LoadReserve（ロビー・ホームなど。重ねて開くだけの isAdd は除く）の直前に、
    ///      コンテナを壊してから今までどおり UnloadAllItems する。画面に残ったまま次のシーンへ持ち込まない。
    ///
    /// 対象は Blank Stage だけ。バニラのマップの上に物を足していた場合は ADV でバニラのマップも読み直されるので、今までどおり片付ける。
    /// ADV のキャラは Blank Stage の決まった位置（原点。eventcg の chaPos）に立つ。配置によっては家具にめり込む。
    /// </summary>
    public partial class HS2_ImporterCore
    {
        private static HS2_ImporterCore self;
        private static ConfigEntry<bool> CarryToAfterAdv;

        private enum CarryState { None, Carried, Applied }
        private CarryState carryState = CarryState.None;
        private float carryStartTime;
        private bool carrySawAdv;
        private int carryReadyFrame = -1;

        // ---- 焼き込み照明 ----
        private class LmRef { public Renderer renderer; public int local; public Vector4 scaleOffset; }   // Terrain は TerrainModule の参照が要るので試作では見ない
        private readonly List<LmRef> carryLmRefs = new List<LmRef>();
        private readonly List<LightmapData> carryLmData = new List<LightmapData>();
        private readonly HashSet<Texture2D> carryLmTextures = new HashSet<Texture2D>();   // 参照を握っておく（UnloadUnusedAssets で消させない）
        private LightmapsMode carryLmMode;
        private int carryLmBase = -1;
        private int carryLmReapplied;
        private float carryLmProbe;
        private const int CarryLmReapplyMax = 20;

        // ---- RenderSettings ----
        private class RenderSnap
        {
            public AmbientMode ambientMode;
            public Color sky, equator, ground;
            public float ambientIntensity;
            public bool fog;
            public Color fogColor;
            public float fogDensity, fogStart, fogEnd;
            public FogMode fogMode;
            public DefaultReflectionMode reflMode;
            public Cubemap customReflection;
            public float reflIntensity;
            public int reflBounces;
            public Material skybox;
        }
        private RenderSnap carryRender;
        // v0.36.0.0: 控えた環境光に掛かっていた CMD の倍率（ADV で「ADV中は補正オフ」なら割り戻す）
        private float carryAmbientK = 1f;
        private bool carryAmbientScaled;

        // ---- マップのポストプロセス（BaseMap の3つ） ----
        private class VolumeSnap { public PP.PostProcessProfile profile; public float weight; public bool enabled; }
        private readonly VolumeSnap[] carryVolumes = new VolumeSnap[3];
        private static readonly string[] CarryVolumeNames = { "default", "user", "color" };

        // ---- 映り込みのプローブ ----
        private bool carryRpValid, carryRpEnabled;
        private float carryRpIntensity;
        private ReflectionProbeMode carryRpMode;
        private Texture carryRpTexture;

        private void BindAdvCarryConfig()
        {
            self = this;
            CarryToAfterAdv = Config.Bind("Scene", "Blank Stage では事後の ADV に配置を持ち越す", true,
                HS2MapEdit.UiText.Describe("Blank Stage では事後の ADV に配置を持ち越す",   // v0.40.0.0: 画面の名前と説明を訳す
                "Blank Stage で H を終えたとき、CMD で置いたものを事後の ADV の背景にそのまま残す（試作）。"
                + "ADV のキャラは Blank Stage の決まった位置（原点）に立つので、配置によっては家具にめり込む。"
                + "切ると今までどおり H の終わりで片付ける"));
        }

        private static PP.PostProcessVolume CarryVolumeAt(int i)
        {
            switch (i)
            {
                case 0: return global::Manager.BaseMap.postProcessVolume_default;
                case 1: return global::Manager.BaseMap.postProcessVolume_user;
                default: return global::Manager.BaseMap.postProcessVolume_color;
            }
        }

        // ==================== シーン切り替えの割り込み ====================

        [HarmonyPatch(typeof(global::Manager.Scene), "LoadReserve", new[] { typeof(global::Manager.Scene.Data), typeof(bool) })]
        [HarmonyPrefix]
        private static void Prefix_SceneLoadReserve(global::Manager.Scene.Data data) { OnSceneLoadReserve(data); }

        [HarmonyPatch(typeof(global::Manager.Scene), "LoadReserveAsync", new[] { typeof(global::Manager.Scene.Data), typeof(bool) })]
        [HarmonyPrefix]
        private static void Prefix_SceneLoadReserveAsync(global::Manager.Scene.Data data) { OnSceneLoadReserve(data); }

        private static void OnSceneLoadReserve(global::Manager.Scene.Data data)
        {
            try
            {
                if (self == null || data == null || EnablePlugin == null || !EnablePlugin.Value) return;
                string level = data.levelName ?? "";

                if (level == "ADV")
                {
                    // H の終わり（HScene.EndProcADV）からだけ持ち越す。ADV から ADV へ続くときは今の持ち越しをそのまま使う
                    if (self.carryState == CarryState.None && FindObjectOfType<HScene>() != null) self.CarryToAdv();
                    return;
                }

                if (data.isAdd) return;   // 設定画面などを重ねて開くだけ。シーンは替わらない
                if (self.carryState != CarryState.None) self.EndCarry($"'{level}' へ移る");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CARRY] シーン切り替えの処理に失敗: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ==================== ① 持ち越す ====================

        private void CarryToAdv()
        {
            if (CarryToAfterAdv == null || !CarryToAfterAdv.Value) return;
            if (loadedItems.Count == 0) return;

            int mapID = -1;
            try { mapID = Singleton<global::Manager.HSceneManager>.Instance.mapID; } catch { }
            if (!IsBlankStageMap(mapID))
            {
                Logger.LogInfo("[CARRY] Blank Stage ではないので、配置は事後の ADV へ持ち越さない（今までどおり片付ける）");
                return;
            }
            if (importRunning || isConfigLoading || clearRunning)
            {
                Logger.LogWarning("[CARRY] 読み込みか片付けの途中なので、配置は持ち越さない");
                return;
            }

            DestroyGroupContainer();   // 一時グループの親にぶら下がったままだと DontDestroyOnLoad できない

            // 控えはシーンが消える前に取る（焼き込み照明のテクスチャも、マップのプロファイルも、この H のシーンが持っている）
            CaptureCarryRender();
            CaptureCarryVolumes();
            CaptureCarryLightmaps();

            int moved = 0, renderers = 0;
            foreach (StudioMapItem it in loadedItems)
            {
                GameObject c = it.containerObject;
                if (c == null) continue;
                if (c.transform.parent != null) c.transform.SetParent(null, true);
                DontDestroyOnLoad(c);
                moved++;
                renderers += c.GetComponentsInChildren<Renderer>(true).Length;
            }

            carryState = CarryState.Carried;
            carryStartTime = Time.realtimeSinceStartup;
            carrySawAdv = false;
            carryReadyFrame = -1;
            carryLmReapplied = 0;
            showUI = false;

            Logger.LogInfo($"[CARRY] 配置を事後の ADV へ持ち越す: コンテナ {moved} 個（Renderer {renderers}）、"
                         + $"焼き込み照明 {carryLmData.Count} 枚（{carryLmRefs.Count} 個が参照）、"
                         + $"ポストプロセス {carryVolumes.Count(v => v != null)} 個、映り込み {(carryRpValid ? "あり" : "なし")}"
                         + $"、設定名 '{CurrentConfigName ?? "(なし)"}'");
        }

        private void CaptureCarryRender()
        {
            carryAmbientScaled = AmbientScaledByCmd();
            carryAmbientK = EffectiveAmbientScale();   // ここはまだ H（LoadReserve("ADV") の直前）
            try
            {
                carryRender = new RenderSnap
                {
                    ambientMode = RenderSettings.ambientMode,
                    sky = RenderSettings.ambientSkyColor,
                    equator = RenderSettings.ambientEquatorColor,
                    ground = RenderSettings.ambientGroundColor,
                    ambientIntensity = RenderSettings.ambientIntensity,
                    fog = RenderSettings.fog,
                    fogColor = RenderSettings.fogColor,
                    fogDensity = RenderSettings.fogDensity,
                    fogStart = RenderSettings.fogStartDistance,
                    fogEnd = RenderSettings.fogEndDistance,
                    fogMode = RenderSettings.fogMode,
                    reflMode = RenderSettings.defaultReflectionMode,
                    customReflection = RenderSettings.customReflection,
                    reflIntensity = RenderSettings.reflectionIntensity,
                    reflBounces = RenderSettings.reflectionBounces,
                    skybox = RenderSettings.skybox
                };
            }
            catch (Exception ex)
            {
                carryRender = null;
                Logger.LogWarning($"[CARRY] RenderSettings の控えに失敗: {ex.Message}");
            }

            try
            {
                ReflectionProbe rp = global::Manager.BaseMap.reflectionProbe;
                carryRpValid = rp != null;
                if (carryRpValid)
                {
                    carryRpEnabled = rp.enabled && rp.gameObject.activeInHierarchy;
                    carryRpIntensity = rp.intensity;
                    carryRpMode = rp.mode;
                    carryRpTexture = rp.customBakedTexture;
                }
            }
            catch (Exception ex)
            {
                carryRpValid = false;
                Logger.LogWarning($"[CARRY] 映り込みの控えに失敗: {ex.Message}");
            }
        }

        /// <summary>
        /// マップのプロファイルを丸ごと複製して控える。元はマップのバンドル付属で、ADV で Blank Stage を読み直すときに捨てられる。
        /// ScreenEffect は `volume.profile`（ボリュームごとの複製）へ書いているので、複製済みならそちらを取る
        /// </summary>
        private void CaptureCarryVolumes()
        {
            for (int i = 0; i < carryVolumes.Length; i++)
            {
                carryVolumes[i] = null;
                try
                {
                    PP.PostProcessVolume v = CarryVolumeAt(i);
                    if (v == null) continue;
                    PP.PostProcessProfile src = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;
                    if (src == null) continue;

                    PP.PostProcessProfile copy = ScriptableObject.CreateInstance<PP.PostProcessProfile>();
                    copy.name = src.name + " (CMD)";
                    copy.hideFlags = HideFlags.DontUnloadUnusedAsset;   // 持ち越し中に UnloadUnusedAssets で消させない。片付けで自分で壊す
                    foreach (PP.PostProcessEffectSettings s in src.settings)
                    {
                        if (s == null) continue;
                        PP.PostProcessEffectSettings c = UnityEngine.Object.Instantiate(s);
                        c.name = s.name;
                        c.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        copy.settings.Add(c);
                    }
                    copy.isDirty = true;
                    carryVolumes[i] = new VolumeSnap { profile = copy, weight = v.weight, enabled = v.enabled };
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[CARRY] ポストプロセス ({CarryVolumeNames[i]}) の控えに失敗: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 配置の Renderer が使っている焼き込み照明を控える。
        /// 元のシーンが消えると LightmapSettings からも外れるので、テクスチャと「何枚目の、どこを使うか」を持っておく
        /// </summary>
        private void CaptureCarryLightmaps()
        {
            carryLmRefs.Clear();
            carryLmData.Clear();
            carryLmTextures.Clear();
            carryLmBase = -1;

            try
            {
                LightmapData[] lm = LightmapSettings.lightmaps ?? new LightmapData[0];
                carryLmMode = LightmapSettings.lightmapsMode;
                var local = new Dictionary<int, int>();

                foreach (StudioMapItem it in loadedItems)
                {
                    if (it.containerObject == null) continue;
                    foreach (Renderer r in it.containerObject.GetComponentsInChildren<Renderer>(true))
                    {
                        int l = CarryLightmapSlot(lm, r.lightmapIndex, local);
                        if (l >= 0) carryLmRefs.Add(new LmRef { renderer = r, local = l, scaleOffset = r.lightmapScaleOffset });
                    }
                }
            }
            catch (Exception ex)
            {
                carryLmRefs.Clear();
                carryLmData.Clear();
                carryLmTextures.Clear();
                Logger.LogWarning($"[CARRY] 焼き込み照明の控えに失敗（ADV では焼き込み照明なしになる）: {ex.Message}");
            }
        }

        private int CarryLightmapSlot(LightmapData[] lm, int index, Dictionary<int, int> local)
        {
            // -1（65535）は焼き込みなし、65534 は「焼き込み対象だが影だけ」。どちらもテクスチャを引かない
            if (index < 0 || index >= 0xFFFE || index >= lm.Length) return -1;
            LightmapData d = lm[index];
            if (d == null || d.lightmapColor == null) return -1;

            int l;
            if (local.TryGetValue(index, out l)) return l;
            l = carryLmData.Count;
            local[index] = l;
            carryLmData.Add(new LightmapData { lightmapColor = d.lightmapColor, lightmapDir = d.lightmapDir, shadowMask = d.shadowMask });
            carryLmTextures.Add(d.lightmapColor);
            if (d.lightmapDir != null) carryLmTextures.Add(d.lightmapDir);
            if (d.shadowMask != null) carryLmTextures.Add(d.shadowMask);
            return l;
        }

        // ==================== ② 当て直す（Update から） ====================

        private void UpdateAdvCarry()
        {
            if (carryState == CarryState.None || isInHScene) return;   // H のシーンがまだ残っている間は待つ

            bool inAdv = false;
            try { inAdv = global::Manager.Scene.NowSceneNames.Contains("ADV"); } catch { }
            if (inAdv) carrySawAdv = true;
            else
            {
                // ADV を抜けたのに LoadReserve を通らなかった（別の道で切り替わった）。取り残さない
                if (carrySawAdv || Time.realtimeSinceStartup - carryStartTime > 60f) EndCarry(carrySawAdv ? "ADV を抜けた" : "ADV が始まらなかった");
                return;
            }

            if (carryState == CarryState.Carried)
            {
                if (global::Manager.BaseMap.isMapLoading || global::Manager.BaseMap.mapRoot == null) { carryReadyFrame = -1; return; }
                if (!IsBlankStageMap(global::Manager.BaseMap.no)) { EndCarry("ADV のマップが Blank Stage ではなかった"); return; }
                // マップの読み込み直後は LightmapPrefab.Start や BaseMap.Reserve の後始末が走るので、2フレーム置いてから当てる
                if (carryReadyFrame < 0) { carryReadyFrame = Time.frameCount; return; }
                if (Time.frameCount - carryReadyFrame < 2) return;

                ApplyCarryInAdv();
                carryState = CarryState.Applied;
                return;
            }

            // Applied: ADV の途中でマップが替わったら（GoToHome の前など）、そこで終わりにする
            if (!global::Manager.BaseMap.isMapLoading && global::Manager.BaseMap.mapRoot != null && !IsBlankStageMap(global::Manager.BaseMap.no))
            {
                EndCarry("ADV の途中でマップが替わった");
                return;
            }
            WatchCarryLightmaps();
        }

        private void ApplyCarryInAdv()
        {
            ApplyCarryRender();
            ApplySceneLightScale();   // v0.36.0.0: 持ち越したシーン内のライトも、ADV の倍率（ADV中は補正オフなら ×1）にする
            ApplyCarryVolumes();
            ApplyCarryLightmaps("ADV のマップを読み終えた");
            LogCarryCulling();

            // DHH は ADV でも初期化し直す（カメラが替わるため）。初期化の終わりは WatchDhhInit が拾って当て直すが、
            // 先に終わっていた場合に備えてここでも当てる。上で書いた環境光などより DHH を上にするため、順番はこの後
            if (!string.IsNullOrEmpty(lastDhhKey))
            {
                Logger.LogInfo($"[CARRY] DHH の設定を当て直す: '{lastDhhKey}'");
                ApplyDhhPreset(lastDhhKey);
            }

            Logger.LogInfo($"[CARRY] 事後の ADV に配置を当て直した（H の終わりから {Time.realtimeSinceStartup - carryStartTime:F1} 秒）");
        }

        private void ApplyCarryRender()
        {
            RenderSnap s = carryRender;
            if (s == null) return;
            try
            {
                // v0.36.0.0: 「ADV中は補正オフ」なら、H で掛けていた CMD の倍率を外した色にする（ADV では EffectiveAmbientScale が 1）
                float ratio = 1f;
                if (carryAmbientScaled && carryAmbientK > 0.01f) ratio = EffectiveAmbientScale() / carryAmbientK;
                RenderSettings.ambientMode = s.ambientMode;
                RenderSettings.ambientSkyColor = ScaleColor(s.sky, ratio);
                RenderSettings.ambientEquatorColor = ScaleColor(s.equator, ratio);
                RenderSettings.ambientGroundColor = ScaleColor(s.ground, ratio);
                if (Mathf.Abs(ratio - 1f) > 0.0001f)
                    Logger.LogInfo($"[CARRY] 明るさ補正を外す（ADV中は補正オフ）: 環境光 ×{carryAmbientK:F2} → ×{EffectiveAmbientScale():F2}");
                RenderSettings.ambientIntensity = s.ambientIntensity;
                RenderSettings.fog = s.fog;
                RenderSettings.fogColor = s.fogColor;
                RenderSettings.fogDensity = s.fogDensity;
                RenderSettings.fogStartDistance = s.fogStart;
                RenderSettings.fogEndDistance = s.fogEnd;
                RenderSettings.fogMode = s.fogMode;
                RenderSettings.reflectionIntensity = s.reflIntensity;
                RenderSettings.reflectionBounces = s.reflBounces;
                // キューブマップとスカイボックスは H のマップのバンドル付属なら消えている。残っているときだけ戻す
                if (s.reflMode == DefaultReflectionMode.Custom)
                {
                    if (s.customReflection != null)
                    {
                        RenderSettings.customReflection = s.customReflection;
                        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                    }
                }
                else RenderSettings.defaultReflectionMode = s.reflMode;
                if (s.skybox != null) RenderSettings.skybox = s.skybox;

                Logger.LogInfo($"[CARRY] RenderSettings: 環境光 {s.ambientMode} sky={s.sky} 強さ={s.ambientIntensity:F2}、"
                             + $"フォグ {(s.fog ? $"あり ({s.fogMode} {s.fogDensity:F4})" : "なし")}、"
                             + $"スカイボックス {(s.skybox != null ? s.skybox.name : "(消えていた)")}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CARRY] RenderSettings の当て直しに失敗: {ex.Message}");
            }

            if (!carryRpValid) return;
            try
            {
                ReflectionProbe rp = global::Manager.BaseMap.reflectionProbe;
                if (rp == null) return;
                rp.intensity = carryRpIntensity;
                if (carryRpMode == ReflectionProbeMode.Custom && carryRpTexture != null) rp.customBakedTexture = carryRpTexture;
                rp.gameObject.SetActive(true);
                rp.enabled = carryRpEnabled;   // ADV では ConfigEffectorVolume が画質設定（RP）で毎フレーム書き直すので、最後はそちらが勝つ
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CARRY] 映り込みの当て直しに失敗: {ex.Message}");
            }
        }

        private void ApplyCarryVolumes()
        {
            for (int i = 0; i < carryVolumes.Length; i++)
            {
                VolumeSnap s = carryVolumes[i];
                if (s == null || s.profile == null) continue;
                try
                {
                    PP.PostProcessVolume v = CarryVolumeAt(i);
                    if (v == null) { Logger.LogInfo($"[CARRY] ADV のマップにポストプロセス ({CarryVolumeNames[i]}) が無い"); continue; }
                    v.profile = s.profile;
                    v.weight = s.weight;
                    v.enabled = s.enabled;
                    Logger.LogInfo($"[CARRY] ポストプロセス ({CarryVolumeNames[i]}) を当て直した: weight={s.weight:F2} "
                                 + $"効果 {string.Join(", ", s.profile.settings.Where(x => x != null && x.active).Select(x => x.GetType().Name).ToArray())}");
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[CARRY] ポストプロセス ({CarryVolumeNames[i]}) の当て直しに失敗: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 控えた焼き込み照明を、今の LightmapSettings の後ろへ足して、配置の Renderer の番号を付け替える。
        /// 前に足した自分の分が残っていれば一度取り除いてから足す（見張りで何度呼んでも増えない）
        /// </summary>
        private void ApplyCarryLightmaps(string why)
        {
            if (carryLmData.Count == 0) return;
            try
            {
                LightmapData[] cur = LightmapSettings.lightmaps ?? new LightmapData[0];
                var list = new List<LightmapData>(cur.Length + carryLmData.Count);
                foreach (LightmapData d in cur)
                {
                    if (d != null && d.lightmapColor != null && carryLmTextures.Contains(d.lightmapColor)) continue;
                    list.Add(d);
                }
                if (list.Count == 0) LightmapSettings.lightmapsMode = carryLmMode;   // マップ側に焼き込みが無ければ、こちらの方式に合わせる
                carryLmBase = list.Count;
                list.AddRange(carryLmData);
                LightmapSettings.lightmaps = list.ToArray();

                int n = 0;
                foreach (LmRef x in carryLmRefs)
                {
                    int idx = carryLmBase + x.local;
                    if (x.renderer != null) { x.renderer.lightmapIndex = idx; x.renderer.lightmapScaleOffset = x.scaleOffset; n++; }
                }
                Logger.LogInfo($"[CARRY] 焼き込み照明を当て直した（{why}）: マップ側 {carryLmBase} 枚の後ろに {carryLmData.Count} 枚、{n} 個を付け替え");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CARRY] 焼き込み照明の当て直しに失敗: {ex.Message}");
            }
        }

        private void WatchCarryLightmaps()
        {
            if (carryLmData.Count == 0 || carryLmReapplied >= CarryLmReapplyMax) return;
            if (Time.realtimeSinceStartup - carryLmProbe < 0.5f) return;
            carryLmProbe = Time.realtimeSinceStartup;

            LightmapData[] cur = LightmapSettings.lightmaps;
            bool ok = cur != null && carryLmBase >= 0 && cur.Length >= carryLmBase + carryLmData.Count;
            for (int i = 0; ok && i < carryLmData.Count; i++)
            {
                LightmapData d = cur[carryLmBase + i];
                if (d == null || d.lightmapColor != carryLmData[i].lightmapColor) ok = false;
            }
            if (ok)
            {
                LmRef x = carryLmRefs.FirstOrDefault(r => r.renderer != null);
                if (x != null && x.renderer.lightmapIndex != carryLmBase + x.local) ok = false;
            }
            if (ok) return;

            carryLmReapplied++;
            ApplyCarryLightmaps($"割り当てが戻されていた {carryLmReapplied} 回目" + (carryLmReapplied >= CarryLmReapplyMax ? "。以後は見張らない" : ""));
        }

        /// <summary>ADV のカメラに映らないレイヤーの物があれば数を出す（H のカメラと映す範囲が違うと、そこだけ消えて見える）</summary>
        private void LogCarryCulling()
        {
            try
            {
                Camera cam = Camera.main;
                if (cam == null) { Logger.LogInfo("[CARRY] ADV のカメラがまだ無い。映るレイヤーは確かめない"); return; }
                var hidden = new Dictionary<int, int>();
                int total = 0;
                foreach (StudioMapItem it in loadedItems)
                {
                    if (it.containerObject == null) continue;
                    foreach (Renderer r in it.containerObject.GetComponentsInChildren<Renderer>(true))
                    {
                        total++;
                        int layer = r.gameObject.layer;
                        if ((cam.cullingMask & (1 << layer)) != 0) continue;
                        int c;
                        hidden.TryGetValue(layer, out c);
                        hidden[layer] = c + 1;
                    }
                }
                Logger.LogInfo(hidden.Count == 0
                    ? $"[CARRY] ADV のカメラ '{cam.name}' に全部映るレイヤー（Renderer {total}）"
                    : $"[CARRY] ADV のカメラ '{cam.name}' に映らないレイヤーの物がある: "
                      + string.Join(", ", hidden.Select(kv => $"レイヤー {kv.Key} ({LayerMask.LayerToName(kv.Key)}) {kv.Value} 個").ToArray())
                      + $"（Renderer {total} 中）");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CARRY] レイヤーの確認に失敗: {ex.Message}");
            }
        }

        // ==================== ③ 片付ける ====================

        /// <summary>
        /// 持ち越した配置を片付ける。コンテナを先に壊してからバンドルを外す（逆だと1フレームだけ素材が抜けた姿が映る）。
        /// 残りは OnHSceneEnd で見送った UnloadAllItems（バンドルの解放・設定名の解除）
        /// </summary>
        private void EndCarry(string reason)
        {
            if (carryState == CarryState.None) return;
            int destroyed = 0;
            try
            {
                foreach (StudioMapItem it in loadedItems)
                {
                    if (it.containerObject == null) continue;
                    UnityEngine.Object.DestroyImmediate(it.containerObject);
                    it.containerObject = null;
                    destroyed++;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[CARRY] 配置の破棄に失敗: {ex.Message}");
            }

            carryState = CarryState.None;   // UnloadAllItems の中から戻ってこないよう先に落とす
            UnloadAllItems();
            ReleaseCarryData();
            Logger.LogInfo($"[CARRY] 持ち越した配置を片付けた（{reason}）: コンテナ {destroyed} 個");
        }

        private void ReleaseCarryData()
        {
            carryLmRefs.Clear();
            carryLmData.Clear();
            carryLmTextures.Clear();
            carryLmBase = -1;
            carryLmReapplied = 0;
            carryRender = null;
            carryRpValid = false;
            carryRpTexture = null;
            carryReadyFrame = -1;
            carrySawAdv = false;

            for (int i = 0; i < carryVolumes.Length; i++)
            {
                VolumeSnap s = carryVolumes[i];
                carryVolumes[i] = null;
                if (s == null || s.profile == null) continue;
                try
                {
                    // ADV のボリュームがまだ生きていて自分の複製を使っていれば、元のプロファイルへ戻してから壊す
                    PP.PostProcessVolume v = CarryVolumeAt(i);
                    if (v != null && v.HasInstantiatedProfile() && v.profile == s.profile) v.profile = null;
                    foreach (PP.PostProcessEffectSettings x in s.profile.settings)
                        if (x != null) UnityEngine.Object.Destroy(x);
                    UnityEngine.Object.Destroy(s.profile);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[CARRY] ポストプロセスの複製の破棄に失敗: {ex.Message}");
                }
            }
        }
    }
}
