using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

/// <summary>
/// [CMD] Blank Stage を一から組み立ててアセットバンドルに焼くエディタ拡張（4.0.0、2026-10-28。4.1.0 で H ポイントを高さ 0.5 に、2026-11-15）。
///
/// **構造は、本編で全部動いていた 3.1.0（Fouetty Motel の再梱包）の実測に合わせてある。**
/// 3.1.0 の目録は scratchpad の bs_inventory.py で取った（README「4.0.0 の作り」）。
/// 他人の作は何も入れない: 階層・画面効果の値・H ポイントの置き方・eventcg・サムネのバンドルは全部ここで作る。
///
/// コマンドラインから:
///   Unity.exe -quit -batchmode -projectPath "&lt;プロジェクト&gt;" -executeMethod BlankStageBuilder.BuildAll -logFile "&lt;ログ&gt;"
/// 出力は BuildOutput/isimodaman_cmd_blankstage/。zipmod への梱包は ../pack_blankstage.py。
///
/// 焼くバンドル（パスは 3.1.0 と同じ。Sideloader・CMD・保存済みの設定から見て何も変わらない）:
///   isimodaman_cmd_blankstage_bundles/isimodaman_cmd_blankstage/data_scene_000.unity3d      シーン
///   isimodaman_cmd_blankstage_bundles/isimodaman_cmd_blankstage/data_thumbnail_000.unity3d  サムネ
///   map/list/mapinfo/[0cmd]_blankstage_mapdata_000.unity3d                                 MapInfo（一覧はこれで決まる）
///   adv/eventcg/930001.unity3d                                                             イベントのカメラ位置
/// と、Unity が出力フォルダの名前で作る AssetBundleManifest（isimodaman_cmd_blankstage）。
/// </summary>
public static class BlankStageBuilder
{
    // ---- 一式で揃えるべき値。pack_blankstage.py とも一致させること ----

    public const string DisplayName = "[CMD] Blank Stage";   // ＝ MapKey。CMD の自動表示と設定名がこれに紐づく。変えない

    /// <summary>
    /// マップID。**必ず 10000 より大きくすること。**
    /// HS2_ChicksDigMapModdersPlugin の ModdedMapIds() は `No > 10000` だけを拾い、
    /// MOD マップに娘を割り当てるのも待ち合わせ候補に足すのも同プラグイン。10000 以下だと押せない（2026-10-04 に踏んだ）。
    /// 作者ごとの6桁ブロックの慣例に従い 9300xx。
    /// </summary>
    public const int MapId = 930001;

    const string Manifest  = "isimodaman_cmd_blankstage";                 // manifest.xml の hs2-scene-dependency と同じ
    const string BundleDir = Manifest + "_bundles/" + Manifest + "/";
    const string SceneBundle = BundleDir + "data_scene_000.unity3d";
    const string ThumbBundle = BundleDir + "data_thumbnail_000.unity3d";
    const string InfoBundle  = "map/list/mapinfo/[0cmd]_blankstage_mapdata_000.unity3d";   // 一覧の先頭に来るよう [0cmd]_（並びはバンドル名のソート順）
    const string EventBundle = "adv/eventcg/930001.unity3d";

    const string Dir       = "Assets/BlankStage";
    const string SceneName = "blank_stage";                       // ＝ MapInfo.AssetName
    const string ScenePath = Dir + "/" + SceneName + ".unity";
    const string InfoPath  = Dir + "/mapdata.asset";
    const string EventDir  = Dir + "/Events";

    const string ProfileMainPath  = Dir + "/blank_stage_pp.asset";
    const string ProfileColorPath = Dir + "/blank_stage_pp_color.asset";

    const string ThumbNameL = "blank_stage_thumb_l";
    const string ThumbNameS = "blank_stage_thumb_s";
    const string ThumbL     = Dir + "/" + ThumbNameL + ".png";
    const string ThumbS     = Dir + "/" + ThumbNameS + ".png";
    /// <summary>サムネの絵（作者 作）。リポジトリの UnityAssets/Thumbnails/ をここへコピーして使う</summary>
    const string ThumbSourceDir = "Assets/BlankStageThumbs";

    const string OutDir = "BuildOutput/" + Manifest;

    /// <summary>メッシュを置くなら layer 11 (Map)。でないとゲーム内の光を受けない。Blank Stage で 11 なのはプローブだけ（実測どおり）</summary>
    const int MapLayer = 11;

    /// <summary>
    /// ポストプロセスのボリュームのレイヤー。PPv2 はカメラの PostProcessLayer.volumeLayer に含まれるレイヤーしか見ない。
    /// HScene のカメラが見ているのは 8 (PostProcessing)。11 にすると Bloom・AO・Vignette・SSR・色調整が丸ごと効かない
    /// </summary>
    const int VolumeLayer = 8;

    /// <summary>
    /// H ポイントの場所の種類（HPointList.PlaceInfo.Place）。並びの番号がそのまま Place。
    /// 3.1.0（Fouetty Motel 由来）の 23 種と同じ名前・同じ番号にしてある。どれも原点の真上の1点
    /// （空の舞台なので、置いたものに合わせて CD で位置を決める運用）。
    /// </summary>
    const int HPointIdBase = 9000;

    /// <summary>
    /// H ポイント（hpoint_start）の高さ。4.1.0 で 0 → 0.5（2026-11-15 作者）。
    /// スタジオで組んだマップは床が 0.5 前後にあることが多く、CMD で読むと床がキャラより 0.5 高く見えていた。
    /// 効くのは CD がまだ位置を保存していないときの初期位置だけ（CD は保存した位置をワールド座標のまま書く）
    /// </summary>
    const float HPointHeight = 0.5f;

    static readonly string[] HPointGroups =
    {
        "yuka", "tachi", "kabe", "isu", "tsukue", "tesuri_isu", "naga_isu", "sofa_bed", "sofa_table",
        "counter", "kaidan", "ofuro", "shower", "yoshiki_toire", "washiki_toire", "glory_hole",
        "sopu_matto", "mokuba", "bundendai", "kosokudai", "guillotine", "dildo", "kosokuisu",
    };

    /// <summary>
    /// eventcg を作るイベント番号。動作実績のあるマップと同じ 15 個。
    /// MapInfo.Events（DefaultADVEventCategories）でこのマップに来うるイベント
    /// </summary>
    static readonly int[] EventNumbers = { 1, 2, 10, 11, 16, 18, 19, 20, 21, 23, 24, 25, 26, 27, 33 };

    // ================================================================
    [MenuItem("Blank Stage/1. シーンとアセットを生成")]
    public static void CreateAll()
    {
        // 前回の生成物は全部消して作り直す（古いサブアセットや名前の変わったファイルを残さない）
        if (Directory.Exists(Dir)) AssetDatabase.DeleteAsset(Dir);
        Directory.CreateDirectory(Dir);
        Directory.CreateDirectory(EventDir);
        AssetDatabase.Refresh();

        CreateThumbnails();
        CreateMapInfo();
        CreateProfiles();
        AssetDatabase.SaveAssets();
        CreateEvents();
        CreateScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[BlankStage] 生成完了");
    }

    // ---------------------------------------------------------------- サムネ
    static void CreateThumbnails()
    {
        // 寸法の決まり（2026-10-08 実測、README「サムネイルの仕様」）: L は横長 2048x512、S は 256x512 でアルファ必須。
        // **L を縦長にしてはいけない**（前回の自作版はここが縦横逆で、選択画面に出なかった疑いが濃い）
        foreach (var pair in new[] { new[] { ThumbNameL, ThumbL }, new[] { ThumbNameS, ThumbS } })
        {
            string src = ThumbSourceDir + "/" + pair[0] + ".png";
            if (!File.Exists(src)) throw new IOException("サムネの絵が無い: " + src + "（UnityAssets/Thumbnails/ からコピーすること）");
            File.Copy(src, pair[1], true);
            AssetDatabase.ImportAsset(pair[1], ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(pair[1]);
            ti.textureType         = TextureImporterType.Default;   // ゲームは Texture2D として読む（Sprite ではない）
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled       = true;     // 斜めの細い帯に縮めて出すので、mip が無いとちらつく
            ti.maxTextureSize      = 2048;
            ti.npotScale           = TextureImporterNPOTScale.None;
            ti.assetBundleName     = ThumbBundle;
            ti.SaveAndReimport();
        }
        var l = AssetDatabase.LoadAssetAtPath<Texture2D>(ThumbL);
        if (l == null || l.width <= l.height) throw new IOException("L のサムネは横長であること（今 " + (l == null ? "読めない" : l.width + "x" + l.height) + "）");
    }

    // ---------------------------------------------------------------- MapInfo
    static void CreateMapInfo()
    {
        var info = ScriptableObject.CreateInstance<MapInfo>();
        info.param = new List<MapInfo.Param>
        {
            new MapInfo.Param
            {
                MapNames        = new List<string> { DisplayName, DisplayName },
                No              = MapId,
                AssetBundleName = SceneBundle,
                AssetName       = SceneName,
                State           = 0,       // 3.1.0 と同じ
                isOutdoors      = false,
                Draw            = 2,       // MOD の実測 87/87
                Events          = MapInfo.Param.DefaultADVEventCategories,

                // サムネはこのMODの名前空間（manifest.xml の hs2-scene-dependency）で読む
                ThumbnailManifest_L = Manifest,
                ThumbnailBundle_L   = ThumbBundle,
                ThumbnailAsset_L    = ThumbNameL,
                ThumbnailManifest_S = Manifest,
                ThumbnailBundle_S   = ThumbBundle,
                ThumbnailAsset_S    = ThumbNameS,

                isADV = false
            }
        };
        AssetDatabase.CreateAsset(info, InfoPath);
        var imp = AssetImporter.GetAtPath(InfoPath);
        imp.assetBundleName = InfoBundle;
        imp.SaveAndReimport();
    }

    // ---------------------------------------------------------------- 画面効果
    // ScreenEffect.Init() は Manager.BaseMap.postProcessVolume_user が null だと全部やめる。
    // ボリュームは BaseMap.Reserve が mapRoot 配下から**名前で**拾う（Manager.BaseMap の .cctor の文字列、2026-10-28 確認）。
    //   (user)    weight=1 priority=1  ← ScreenEffect が編集する実体
    //   (default) weight=1 priority=0  ← パネルのリセット基準
    //   (color)   weight=0 priority=2  ← LUT 用。色調整だけが参加する別プロファイル
    //
    // **active は「効果を参加させるか」。** Hシーンで active を書くのは ScreenEffect.SetEffectSetting() と
    // ConfigEffectorVolume だけで、パネルのチェックは書かない。false で焼くとパネルから点け直せない
    // （2026-10-06 に全部 false で焼いて「パネルが全部無反応」になった）。並びと active の内訳は 3.1.0 と同じ。
    // 値は PPv2 の既定に近い控えめなもの。Blank Stage では CMD がシーンや保存済みの設定の値で上書きする。
    static void CreateProfiles()
    {
        CreateProfile(ProfileMainPath, false);
        CreateProfile(ProfileColorPath, true);
    }

    static void CreateProfile(string path, bool colorOnly)
    {
        var prof = ScriptableObject.CreateInstance<PostProcessProfile>();
        AssetDatabase.CreateAsset(prof, path);

        var bloom = Add<Bloom>(prof, !colorOnly);
        bloom.intensity.value = 1f;
        bloom.threshold.value = 1f;
        bloom.softKnee.value  = 0.5f;
        bloom.diffusion.value = 7f;

        var ao = Add<AmbientOcclusion>(prof, !colorOnly);
        ao.mode.value      = AmbientOcclusionMode.MultiScaleVolumetricObscurance;
        ao.intensity.value = 0.25f;

        Add<DepthOfField>(prof, false);   // バニラのパネルが触るのはレガシーの DOF で、これではない。実績どおり active=0

        var cg = Add<ColorGrading>(prof, true);   // 色調整だけは (color) でも参加する
        cg.gradingMode.value        = GradingMode.LowDefinitionRange;
        cg.tonemapper.value         = Tonemapper.Neutral;
        cg.ldrLut.value             = null;   // バニラのマップ用 LUT は持たない（CMD が外す前提の物を最初から入れない）
        cg.ldrLutContribution.value = 1f;

        var vig = Add<Vignette>(prof, !colorOnly);
        vig.intensity.value  = 0.2f;
        vig.smoothness.value = 0.4f;

        var ssr = Add<ScreenSpaceReflections>(prof, !colorOnly);
        ssr.preset.value = ScreenSpaceReflectionPreset.Medium;

        // パネルに項目が無い（ScreenEffect に対応する値が無い）。触る手段が無いので弱く
        var ca = Add<ChromaticAberration>(prof, !colorOnly);
        ca.intensity.value = 0.05f;

        EditorUtility.SetDirty(prof);
    }

    /// <summary>
    /// 設定を1つ足す。SetAllOverridesTo(true) は必須（override が立っていないとボリュームが値を当てない）。
    /// AddObjectToAsset でサブアセットにしないと、プロファイルを保存しても中身が消える
    /// </summary>
    static T Add<T>(PostProcessProfile prof, bool active) where T : PostProcessEffectSettings
    {
        var s = prof.AddSettings<T>();
        s.name      = typeof(T).Name;
        s.hideFlags = HideFlags.HideInHierarchy;
        s.SetAllOverridesTo(true);
        s.enabled.value = true;
        s.active        = active;
        AssetDatabase.AddObjectToAsset(s, prof);
        return s;
    }

    // ---------------------------------------------------------------- eventcg
    // 「<マップ名>_EventNN」のプレハブ。中に chaPos（キャラ）と camPos（CameraData）。
    // 空の舞台なので、原点に立つキャラを正面少し上から見る位置にしてある（3.1.0 の (0, 7, 19) と同じくらいの距離）
    static void CreateEvents()
    {
        foreach (int no in EventNumbers)
        {
            string name = DisplayName + "_Event" + no.ToString("00");
            var root = new GameObject(name);
            var data = root.AddComponent<ADV.EventCG.Data>();
            data.mapName = DisplayName;

            var cha = new GameObject("chaPos");
            cha.transform.SetParent(root.transform, false);

            var cam = new GameObject("camPos");
            cam.transform.SetParent(root.transform, false);
            cam.transform.localPosition = new Vector3(0f, 12f, 25f);
            cam.transform.localRotation = Quaternion.Euler(10f, 180f, 0f);
            cam.AddComponent<ADV.EventCG.CameraData>();

            string path = EventDir + "/" + name + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            var imp = AssetImporter.GetAtPath(path);
            imp.assetBundleName = EventBundle;
            imp.SaveAndReimport();
        }
    }

    // ---------------------------------------------------------------- シーン
    static void CreateScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 環境光は Unity 既定のスカイボックス（Skybox/Procedural）。3.1.0 と同じく ambientMode=Skybox。
        // 映り込み（既定の反射）も同じスカイボックスから作られる。Blank Stage では CMD が環境光を上書きする
        RenderSettings.skybox      = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
        RenderSettings.fog         = false;
        Lightmapping.realtimeGI    = false;
        Lightmapping.bakedGI       = false;

        // ---- ルート ----
        // 名前は "Map" 固定（BaseMap.Reserve が名前で引く。違うとロード画面が明けない）。
        // レイヤーは 3.1.0 の実測どおり 0。メッシュを置く子だけ 11 にする
        var root = new GameObject("Map");

        // SunLightInfo は Manager.BaseMap.sunLightInfo が GetComponentCache(mapRoot) で引くので**ルートに**付ける
        var sun = root.AddComponent<SunLightInfo>();
        root.AddComponent<Map.MapVisibleList>();
        root.AddComponent<LightmapPrefab>();

        Child(root, "Light Probes", 0);

        // ---- 映り込み ----
        // BaseMap.Reserve が "Reflection Probe" という名前で探して GetComponent<ReflectionProbe>() する。
        // **Custom モード**にする（ScreenEffect が「種類」に応じて customBakedTexture を差し替える。
        // Realtime だと起動時に1回撮るだけで「種類」が効かない。2026-10-16 に 3.0.0 で直したのと同じ）
        var rpGroup = Child(root, "Reflection Probes", 0);
        var rpGo = Child(rpGroup, "Reflection Probe", MapLayer);
        rpGo.transform.localPosition = new Vector3(0f, 10f, 0f);
        var rp = rpGo.AddComponent<ReflectionProbe>();
        rp.mode       = UnityEngine.Rendering.ReflectionProbeMode.Custom;
        rp.size       = new Vector3(150f, 100f, 200f);
        rp.resolution = 256;
        rp.intensity  = 1f;

        // ---- 画面効果 ----
        var post = Child(root, "PostVolume_map", 0);
        var profMain  = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(ProfileMainPath);
        var profColor = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(ProfileColorPath);
        Volume(post, "PostProcessVolume (default)", profMain, 1f, 0f, rp);
        Volume(post, "PostProcessVolume (user)",    profMain, 1f, 1f, rp);
        Volume(post, "PostProcessVolume (color)",   profColor, 0f, 2f, null);

        // ---- H ポイント ----
        // HPointList.Init は lst.Add(Place, ...) なので Place の重複だけが致命的。
        // HPoint.id はモーション除外表（HSceneTables.loadHPointDatas、マップに関係なく共通）を引く鍵。
        // 表に無い 9000 番台にして、除外がかからないようにする（HPoint.Init の IL で確認、2026-10-28）
        var hroot = Child(root, "hpoint_map", 0);
        var list = hroot.AddComponent<HPointList>();
        var groups = new HPointList.PlaceInfo[HPointGroups.Length];
        for (int i = 0; i < HPointGroups.Length; i++)
        {
            var g = Child(hroot, "hpoint_" + HPointGroups[i] + "_gp", 0);
            var start = Child(g, "hpoint_start", 0);
            start.transform.localPosition = new Vector3(0f, HPointHeight, 0f);
            start.AddComponent<HPoint>().id = HPointIdBase + i;
            groups[i] = new HPointList.PlaceInfo { HPoints = g, Place = i, Start = start };
        }
        list.EditorSetHpointGroup(groups);

        // ---- 当たり判定の入れ物（体液・カメラ）。今は空 ----
        Child(root, "fluidCollsionGroup_map", 0);
        Child(root, "colGroup_map", 0);

        // ---- M キー（マップ表示）で切り替わる側 ----
        // BaseMap.MapVisible は SunLightInfo.rootObjectMaps の全要素を SetActive する。空の入れ物を1つだけ載せる
        // （3.1.0 と同じ。CMD が置くものはここに入れない）
        var env = Child(root, "env_00", 0);
        env.AddComponent<Map.MapEnvSetting>();
        sun.RootObjectMaps = new List<GameObject> { env };
        sun.info.reflectProbeintensity = 1f;   // 「映り込み」の初期の強さ。0 だとパネルで種類を選んでも何も映らない

        EditorSceneManager.SaveScene(scene, ScenePath);

        // 環境光と既定の反射（スカイボックスから作る 128x128 のキューブマップ）を焼く。
        // GI は両方切ってあるので、焼くのはこれだけで一瞬で終わる
        Lightmapping.Bake();
        EditorSceneManager.SaveScene(scene, ScenePath);

        var imp = AssetImporter.GetAtPath(ScenePath);
        imp.assetBundleName = SceneBundle;
        imp.SaveAndReimport();
    }

    static GameObject Child(GameObject parent, string name, int layer)
    {
        var go = new GameObject(name);
        go.layer = layer;
        go.transform.SetParent(parent.transform, false);
        return go;
    }

    /// <summary>
    /// ボリューム1つ。(default) と (user) には ConfigEffectorVolume を付け、自分のボリュームと映り込みのプローブを渡す
    /// （本物は毎フレーム、画質設定とパネルの値で各効果の active とプローブの enabled を書き直す）
    /// </summary>
    static void Volume(GameObject parent, string name, PostProcessProfile prof, float weight, float priority, ReflectionProbe rp)
    {
        var go = Child(parent, name, VolumeLayer);
        var v = go.AddComponent<PostProcessVolume>();
        v.isGlobal      = true;
        v.weight        = weight;
        v.priority      = priority;
        v.sharedProfile = prof;
        if (rp == null) return;
        var c = go.AddComponent<CameraEffector.ConfigEffectorVolume>();
        c.postProcessVolume = v;
        c.rp = rp;
    }

    // ================================================================
    [MenuItem("Blank Stage/2. アセットバンドルをビルド")]
    public static void BuildBundles()
    {
        if (Directory.Exists(OutDir)) Directory.Delete(OutDir, true);
        Directory.CreateDirectory(OutDir);

        // ChunkBasedCompression = LZ4（バニラ・MOD とも LZ4 系）
        BuildPipeline.BuildAssetBundles(OutDir, BuildAssetBundleOptions.ChunkBasedCompression,
                                        BuildTarget.StandaloneWindows64);

        var sb = new System.Text.StringBuilder("[BlankStage] ビルド完了\n");
        foreach (var b in new[] { SceneBundle, ThumbBundle, InfoBundle, EventBundle, Manifest })
        {
            var f = Path.Combine(OutDir, b);
            sb.Append("  ").Append(File.Exists(f) ? "OK   " : "欠落 ").Append(b);
            if (File.Exists(f)) sb.Append("  ").Append(new FileInfo(f).Length).Append(" bytes");
            sb.Append('\n');
        }
        Debug.Log(sb.ToString());
    }

    // ================================================================
    [MenuItem("Blank Stage/すべて実行 (1 → 検証 → 2)")]
    public static void BuildAll()
    {
        CreateAll();
        if (!Verify()) throw new System.Exception("[BlankStage] 検証で NG。ビルドしない");
        BuildBundles();
    }

    // ================================================================
    [MenuItem("Blank Stage/検証: 生成物を確認")]
    public static bool Verify()
    {
        var errors = new List<string>();
        var root = GameObject.Find("Map");
        if (root == null) { Debug.LogError("[BlankStage] Map が無い"); return false; }

        foreach (var n in new[] { "PostProcessVolume (default)", "PostProcessVolume (user)", "PostProcessVolume (color)" })
        {
            var t = Find(root.transform, n);
            if (t == null) { errors.Add(n + " が無い"); continue; }
            if (t.gameObject.layer != VolumeLayer) errors.Add(n + " のレイヤーが " + t.gameObject.layer);
            if (t.GetComponent<PostProcessVolume>()?.sharedProfile == null) errors.Add(n + " にプロファイルが無い");
        }
        var rpT = Find(root.transform, "Reflection Probe");
        if (rpT == null || rpT.GetComponent<ReflectionProbe>() == null) errors.Add("Reflection Probe が無い");
        if (root.GetComponent<SunLightInfo>() == null) errors.Add("SunLightInfo が Map に無い");

        var list = root.GetComponentInChildren<HPointList>();
        var seen = new HashSet<int>();
        foreach (var g in list.EditorGetHpointGroup())
        {
            if (!seen.Add(g.Place) || g.HPoints == null || g.Start == null) errors.Add("H ポイントのグループが不正: Place " + g.Place);
            else if (Mathf.Abs(g.Start.transform.position.y - HPointHeight) > 0.0001f || g.Start.transform.position.x != 0f || g.Start.transform.position.z != 0f)
                errors.Add("H ポイントの位置が (0, " + HPointHeight + ", 0) でない: Place " + g.Place + " " + g.Start.transform.position);
        }

        var prof = AssetDatabase.LoadAssetAtPath<PostProcessProfile>(ProfileMainPath);
        var act = new System.Text.StringBuilder();
        foreach (var s in prof.settings) act.Append(s.GetType().Name).Append('=').Append(s.active ? 1 : 0).Append(' ');

        foreach (var e in errors) Debug.LogError("[BlankStage] 検証 NG: " + e);
        Debug.Log("[BlankStage] 検証 " + (errors.Count == 0 ? "OK" : "NG " + errors.Count + " 件")
                  + "\n  H ポイント " + seen.Count + " 種（高さ " + HPointHeight + "） / プロファイルの active: " + act);
        return errors.Count == 0;
    }

    static Transform Find(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t)
        {
            var r = Find(c, name);
            if (r != null) return r;
        }
        return null;
    }
}
