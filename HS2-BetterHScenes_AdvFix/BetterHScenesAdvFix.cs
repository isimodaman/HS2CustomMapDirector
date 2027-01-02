using System;
using System.Collections.Generic;
using System.Linq;
using AIChara;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using CharaUtils;
using HarmonyLib;
using UnityEngine;

namespace HS2_BetterHScenesAdvFix
{
    // === VERSION DEFINITION ===
    // バージョン定義はここ1箇所のみ。ログ文字列等にハードコードしないこと。
    // Properties/AssemblyInfo.cs の AssemblyVersion / AssemblyFileVersion とは
    // 手動で同期させる必要がある。
    public static class VersionInfo
    {
        // 注意: 設定ファイルを作るようになったら、その名前は GUID から決まる。配布後は変えない。
        public const string GUID = "com.isimodaman.betterhscenesadvfix";
        public const string PluginName = "HS2-BetterHScenes ADV Fix";
        public const string PluginVersion = "0.1.0.0";

        // 後始末の対象の Better H Scenes（HS2_BetterHScenes.dll）
        public const string BetterHScenesGUID = "HS2_BetterHScenes";
    }

    /// <summary>
    /// Better H Scenes（以下 BHS）で H の体位を補正していると、H の直後の ADV でも
    /// 女キャラの姿勢にその補正が残る問題を直す。
    ///
    /// 原因（2027-01-03 解析。BHS 2.8.0 とゲーム本体を逆コンパイルして確認）:
    ///   BHS は H の間、キャラの骨に補正を書き込む。
    ///     - 全身の位置・向き: cf_N_height の localPosition / localEulerAngles
    ///       （SliderUI.MoveCharacter。体位ごとの組み込みの補正 codeBaseOffsetVectors も同じ骨）
    ///     - お尻: cf_J_Siri_L/R・cf_J_SiriDam_L/R の位置・向き・大きさ（ApplySpecificBodyOffsets）
    ///     - 関節補正: キャラに Expression を足し、部位ごとにオンオフする
    ///       （本編のバニラは Expression を付けない。付けるのはスタジオだけ）
    ///   H が終わると（HScene.EndProc の Postfix）BHS は参照を捨てて処理を止めるだけで、
    ///   骨を元に戻さない。ゲームは EndProc の中で EndProcADV を呼んで事後の ADV へ進み、
    ///   ADV でも H と同じ ChaControl を使う。ADV のモーションは cf_N_height を動かさないので、
    ///   BHS が最後に書いた全身の傾き・ずれが ADV の間ずっと残る。
    ///   （実例: 全身を前へ 17.5° 傾け、前後に 4・上下に -1.4 ずらした体位の補正が、ADV でもそのまま残った）
    ///
    /// 対処:
    ///   H の始まり（HScene.SetStartAnimationInfo の Prefix。BHS が補正を掛け始める前）に、
    ///   H にいる全員の上の骨の値と Expression の状態を控える。
    ///   H の終わり（HScene.EndProc の Postfix、BHS の後始末の後）に控えの値へ戻す。
    ///   Expression は、H の始まりに無かったもの（BHS が足したもの）を外す。
    ///   次の H では BHS がまた足すので、BHS の関節補正はそのまま働く。
    ///
    /// BHS の型には触らない（骨の値だけを扱う）。BHS のリセットの処理
    /// （SliderUI.ResetPositions）は組み込みの体位ごとの補正を消さないので使えない。
    /// H の間の BHS の動きには一切手を出さない。
    /// </summary>
    [BepInPlugin(VersionInfo.GUID, VersionInfo.PluginName, VersionInfo.PluginVersion)]
    [BepInDependency(VersionInfo.BetterHScenesGUID, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInProcess("HoneySelect2.exe")]
    public class BetterHScenesAdvFixPlugin : BaseUnityPlugin
    {
        internal const string Tag = "[BHSFIX] ";

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;

            Harmony.CreateAndPatchAll(typeof(Hooks), VersionInfo.GUID);

            PluginInfo bhs;
            string found = Chainloader.PluginInfos.TryGetValue(VersionInfo.BetterHScenesGUID, out bhs) && bhs != null
                ? "Better H Scenes " + bhs.Metadata.Version + " が入っている"
                : "Better H Scenes は見つからない（骨が動いていなければ何もしない）";
            Log.LogInfo(Tag + VersionInfo.PluginName + " v" + VersionInfo.PluginVersion + " を読み込んだ。" + found);
        }
    }

    /// <summary>
    /// 1本の骨の位置・向き（と大きさ）の控え。
    /// 大きさは BHS が書く骨（お尻）だけ扱う。全身の cf_N_height の大きさは身長（ShapeBody・ABMX が書く）で、
    /// BHS は触らないので戻さない。
    /// </summary>
    internal sealed class BonePose
    {
        private const float PosEpsilonSqr = 1e-10f;
        private const float AngleEpsilon = 0.001f;

        public readonly Transform Bone;
        private readonly bool withScale;
        private readonly Vector3 position;
        private readonly Quaternion rotation;
        private readonly Vector3 scale;

        private BonePose(Transform bone, bool withScale)
        {
            Bone = bone;
            this.withScale = withScale;
            position = bone.localPosition;
            rotation = bone.localRotation;
            scale = bone.localScale;
        }

        public static BonePose Take(Transform bone, bool withScale)
        {
            return bone == null ? null : new BonePose(bone, withScale);
        }

        public bool IsAlive { get { return Bone != null; } }

        public bool Differs()
        {
            return (Bone.localPosition - position).sqrMagnitude > PosEpsilonSqr
                || Quaternion.Angle(Bone.localRotation, rotation) > AngleEpsilon
                || (withScale && (Bone.localScale - scale).sqrMagnitude > PosEpsilonSqr);
        }

        /// <summary>戻す。戻す前と後の値をログ用の文字列で返す。</summary>
        public string Restore()
        {
            string before = Describe(Bone.localPosition, Bone.localRotation, withScale ? Bone.localScale : Vector3.one);
            Bone.localPosition = position;
            Bone.localRotation = rotation;
            if (withScale)
            {
                Bone.localScale = scale;
            }
            return before + " → " + Describe(position, rotation, withScale ? scale : Vector3.one);
        }

        public bool IsRest()
        {
            return position.sqrMagnitude <= PosEpsilonSqr && Quaternion.Angle(rotation, Quaternion.identity) <= AngleEpsilon;
        }

        public string DescribeTaken()
        {
            return Describe(position, rotation, withScale ? scale : Vector3.one);
        }

        private static string Describe(Vector3 p, Quaternion r, Vector3 s)
        {
            Vector3 e = r.eulerAngles;
            string text = string.Format("位置 ({0:0.###}, {1:0.###}, {2:0.###})、向き ({3:0.#}, {4:0.#}, {5:0.#})",
                p.x, p.y, p.z, Signed(e.x), Signed(e.y), Signed(e.z));
            if ((s - Vector3.one).sqrMagnitude > PosEpsilonSqr)
            {
                text += string.Format("、大きさ ({0:0.###}, {1:0.###}, {2:0.###})", s.x, s.y, s.z);
            }
            return text;
        }

        private static float Signed(float degrees)
        {
            float d = Mathf.Repeat(degrees + 180f, 360f) - 180f;
            return Mathf.Abs(d) < 0.05f ? 0f : d;
        }
    }

    /// <summary>H の始まりに取る、1人分の控え。</summary>
    internal sealed class CharaSnapshot
    {
        // BHS が全身の補正を書く骨。BHS は名前に "cf_N_height" を含む最初の（有効な）Transform を使うので、
        // 同じ探し方をして同じ骨を掴む（CharacterOffsetLocations.LoadCharacterTransforms）。
        private const string BodyBoneName = "cf_N_height";

        // BHS がお尻の補正を書く骨（CharacterOffsetLocations の siri*BoneName。名前の完全一致で探している）
        private static readonly string[] ButtBoneNames = { "cf_J_Siri_L", "cf_J_Siri_R", "cf_J_SiriDam_L", "cf_J_SiriDam_R" };

        public readonly ChaControl Chara;
        public readonly string Name;
        private readonly BonePose body;
        private readonly BonePose[] butt;
        private readonly bool hadExpression;
        private readonly bool expressionEnable;
        private readonly bool[] expressionInfoEnable;

        public CharaSnapshot(ChaControl chara)
        {
            Chara = chara;
            Name = NameOf(chara);

            body = BonePose.Take(chara.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name.Contains(BodyBoneName)), false);

            Transform[] all = chara.GetComponentsInChildren<Transform>(true);
            butt = ButtBoneNames
                .Select(n => BonePose.Take(all.FirstOrDefault(t => t.name == n), true))
                .Where(p => p != null)
                .ToArray();

            Expression expression = chara.GetComponent<Expression>();
            hadExpression = expression != null;
            if (hadExpression)
            {
                expressionEnable = expression.enable;
                expressionInfoEnable = expression.info == null ? null : expression.info.Select(i => i != null && i.enable).ToArray();
            }
        }

        public bool HasBody { get { return body != null; } }

        /// <summary>H の始まりの時点で全身の骨がもう動いていたら、その値（ログ用）。動いていなければ null。</summary>
        public string BodyMovedAtStart()
        {
            return body != null && !body.IsRest() ? body.DescribeTaken() : null;
        }

        /// <summary>控えの値へ戻す。戻したものをログに出し、何か戻したら true。</summary>
        public bool Restore(ManualLogSource log)
        {
            bool restored = false;

            if (body != null && body.IsAlive && body.Differs())
            {
                log.LogInfo(BetterHScenesAdvFixPlugin.Tag + Name + " の全身（" + body.Bone.name + "）を戻した: " + body.Restore());
                restored = true;
            }

            List<string> buttRestored = new List<string>();
            foreach (BonePose pose in butt)
            {
                if (pose.IsAlive && pose.Differs())
                {
                    buttRestored.Add(pose.Bone.name + " " + pose.Restore());
                }
            }
            if (buttRestored.Count > 0)
            {
                log.LogInfo(BetterHScenesAdvFixPlugin.Tag + Name + " のお尻の骨を戻した: " + string.Join(" / ", buttRestored.ToArray()));
                restored = true;
            }

            Expression expression = Chara.GetComponent<Expression>();
            if (expression != null)
            {
                if (!hadExpression)
                {
                    // 本編のバニラは Expression を付けない（付けるのはスタジオの AddObjectFemale / AddObjectMale だけ）。
                    // H の始まりに無かったものは BHS が足したもの。外しておけば、次の H で BHS が新しく足し直す
                    // （BHS は GetComponent が null のときだけ AddComponent して LoadSetting・Initialize する）。
                    UnityEngine.Object.Destroy(expression);
                    log.LogInfo(BetterHScenesAdvFixPlugin.Tag + Name + " の関節補正を外した（H の間に Better H Scenes が足したもの）");
                    restored = true;
                }
                else if (RestoreExpression(expression))
                {
                    log.LogInfo(BetterHScenesAdvFixPlugin.Tag + Name + " の関節補正のオンオフを H の前に戻した");
                    restored = true;
                }
            }

            return restored;
        }

        private bool RestoreExpression(Expression expression)
        {
            bool changed = false;
            if (expression.enable != expressionEnable)
            {
                expression.enable = expressionEnable;
                changed = true;
            }
            if (expression.info != null && expressionInfoEnable != null)
            {
                for (int i = 0; i < expression.info.Length && i < expressionInfoEnable.Length; i++)
                {
                    if (expression.info[i] != null && expression.info[i].enable != expressionInfoEnable[i])
                    {
                        expression.info[i].enable = expressionInfoEnable[i];
                        changed = true;
                    }
                }
            }
            return changed;
        }

        internal static string NameOf(ChaControl chara)
        {
            string name = chara.fileParam != null ? chara.fileParam.fullname : null;
            return string.IsNullOrEmpty(name) ? chara.name : name;
        }
    }

    internal static class Hooks
    {
        private static readonly List<CharaSnapshot> snapshots = new List<CharaSnapshot>();

        /// <summary>
        /// H の始まり。HScene の初期化のコルーチンから1回だけ呼ばれる（HScene.cs の Start 系）。
        /// BHS はこの Postfix で H のキャラを掴み、補正はその後の Update から掛け始めるので、
        /// Prefix の時点の骨は H の前の値。
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(HScene), nameof(HScene.SetStartAnimationInfo))]
        private static void SetStartAnimationInfo_Prefix(HScene __instance)
        {
            try
            {
                snapshots.Clear();
                IEnumerable<ChaControl> charas = (__instance.GetFemales() ?? new ChaControl[0])
                    .Concat(__instance.GetMales() ?? new ChaControl[0])
                    .Where(c => c != null)
                    .Distinct();
                foreach (ChaControl chara in charas)
                {
                    CharaSnapshot snapshot = new CharaSnapshot(chara);
                    snapshots.Add(snapshot);
                    if (!snapshot.HasBody)
                    {
                        BetterHScenesAdvFixPlugin.Log.LogWarning(BetterHScenesAdvFixPlugin.Tag + snapshot.Name + " の全身の骨（cf_N_height）が見つからない。全身は戻せない");
                    }
                    string moved = snapshot.BodyMovedAtStart();
                    if (moved != null)
                    {
                        // 前の H の補正が残ったままのキャラだと、ここが 0 にならない。H の終わりにはこの値へ戻す
                        BetterHScenesAdvFixPlugin.Log.LogInfo(BetterHScenesAdvFixPlugin.Tag + snapshot.Name + " の全身は H の始まりの時点で既に動いていた: " + moved);
                    }
                }
                BetterHScenesAdvFixPlugin.Log.LogInfo(BetterHScenesAdvFixPlugin.Tag + "H の始まりに " + snapshots.Count + " 人の骨を控えた");
            }
            catch (Exception ex)
            {
                snapshots.Clear();
                BetterHScenesAdvFixPlugin.Log.LogError(BetterHScenesAdvFixPlugin.Tag + "骨を控えられなかった。この H の後は戻さない: " + ex);
            }
        }

        /// <summary>
        /// H の終わり。EndProc は中で EndProcADV を呼び、事後の ADV（あればその他のシーン）の読み込みを予約する。
        /// BHS の後始末（同じ EndProc の Postfix）の後に戻す。BHS は以後、次の H まで骨に書かない
        /// （LateUpdate 系のパッチはどれも hScene が null なら何もしない）。
        /// </summary>
        [HarmonyPostfix]
        [HarmonyAfter(VersionInfo.BetterHScenesGUID)]
        [HarmonyPatch(typeof(HScene), "EndProc")]
        private static void EndProc_Postfix()
        {
            if (snapshots.Count == 0)
            {
                return;
            }
            try
            {
                int restored = 0;
                foreach (CharaSnapshot snapshot in snapshots)
                {
                    if (snapshot.Chara == null)
                    {
                        continue;
                    }
                    try
                    {
                        if (snapshot.Restore(BetterHScenesAdvFixPlugin.Log))
                        {
                            restored++;
                        }
                    }
                    catch (Exception ex)
                    {
                        BetterHScenesAdvFixPlugin.Log.LogError(BetterHScenesAdvFixPlugin.Tag + snapshot.Name + " を戻せなかった: " + ex);
                    }
                }
                BetterHScenesAdvFixPlugin.Log.LogInfo(BetterHScenesAdvFixPlugin.Tag + (restored == 0
                    ? "H の終わり: 戻すものは無かった"
                    : "H の終わり: " + restored + " 人を H の前の状態に戻した"));
            }
            finally
            {
                snapshots.Clear();
            }
        }
    }
}
