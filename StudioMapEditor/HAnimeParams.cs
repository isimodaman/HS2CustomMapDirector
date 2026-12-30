using System.Collections.Generic;
using System.Linq;
using KKAPI.Studio;
using Studio;
using UnityEngine;

namespace HS2StudioMapEditor
{
    /// <summary>
    /// v0.15.0.0: スタジオで選んだキャラの、H モーションの補助1・補助2（アニメのオプションパラメータ）を
    /// 本編と同じ値にそろえる（2026-11-16 作者）。
    ///
    /// H モーションのアニメーターには、体の大きさで姿勢を切り替えるパラメータがある。
    ///   補助1 … 身長（`height`。女2人の体位では相手の身長 `height1`）
    ///   補助2 … 胸のサイズ（`breast`）
    /// 本編は H の各クラス（Sonyu・Les・MultiPlay_F2M1 など）が女キャラのキャラメイクの値を入れる。
    /// スタジオは OCIChar.LoadAnime で一度キャラの値を入れたあと、補助1・補助2（初期値 0）で上書きする。
    /// 触らなければ身長 0・胸 0 の姿勢になり、スタジオで家具に合わせた手や腰の高さが本編でずれる
    /// （2026-11-16「シーンで読んだマップとキャラの高さが合わない」件。両方の Assembly-CSharp で確認し、スタジオで手が下がるのを確認）。
    ///
    /// 本編で入る値（逆コンパイルで確認）:
    ///   女1人の体位（Sonyu・Houshi・Aibu など）… 女も男も、女キャラの身長・胸
    ///   女2人の体位（Les・MultiPlay_F2M1）… height は本人の身長、height1 は相手の身長。男は height に 1人目・height1 に 2人目。
    ///                                        胸は全員 1人目の女キャラの値
    /// スタジオは補助1 を `height1` があればそちらへ、無ければ `height` へ入れる（CheckAnimeParam("height1", "height")）。
    /// 女2人の体位の本人の身長（`height`）はスタジオでは誰も入れないので、ここでもそろえられない。
    ///
    /// 誰と組んでいるかはスタジオでは分からないので、選んだ順で決める:
    ///   最初に選んだ女キャラが「1人目」。男キャラの値と、女2人の体位の胸はその人から取る。
    ///   女1人の体位の女キャラは、選んだ順に関係なく本人の値。
    /// 値は書き換える前に一覧に出すので、押す前に確かめられる。
    /// 書き換えはスタジオの取り消しの履歴に積む（Ctrl+Z で戻る）。補助1・補助2 はスタジオ本体がシーンに保存する
    /// </summary>
    internal static class HAnimeParams
    {
        private const float Same = 0.0005f;

        internal class Row
        {
            public OCIChar oci;
            public string name;
            public bool female;
            public bool hAnime;
            public bool partnerHeight;   // 補助1 が相手の身長（height1）
            public bool has1, has2;      // そのアニメーターに補助1・補助2 の行き先があるか
            public float cur1, cur2;
            public float? want1, want2;  // 本編の値。決められなければ null

            public bool Differs1 { get { return want1.HasValue && Mathf.Abs(want1.Value - cur1) > Same; } }
            public bool Differs2 { get { return want2.HasValue && Mathf.Abs(want2.Value - cur2) > Same; } }
        }

        /// <summary>スタジオで選んでいるキャラ（選んだ順）</summary>
        public static List<OCIChar> Selected()
        {
            if (!Plugin.InStudio) return new List<OCIChar>();
            IEnumerable<ObjectCtrlInfo> sel = StudioAPI.GetSelectedObjects();
            return sel == null ? new List<OCIChar>()
                               : sel.OfType<OCIChar>().Where(c => c != null && c.charInfo != null && c.oiCharInfo != null).ToList();
        }

        private static bool IsFemale(OCIChar c) { return c.oiCharInfo.sex == 1; }
        private static float Height(OCIChar c) { return c.charInfo.GetShapeBodyValue(0); }
        private static float Bust(OCIChar c) { return c.charInfo.GetShapeBodyValue(1); }

        private static string NameOf(OCIChar c)
        {
            if (c.treeNodeObject != null && !string.IsNullOrEmpty(c.treeNodeObject.textName)) return c.treeNodeObject.textName;
            return c.charInfo.fileParam != null ? c.charInfo.fileParam.fullname : "?";
        }

        private static string ParamName(OCIChar c, int kind)
        {
            return c.animeParam != null && c.animeParam.Length > kind ? c.animeParam[kind] : null;
        }

        public static List<Row> Rows(List<OCIChar> chars)
        {
            List<OCIChar> females = chars.Where(IsFemale).ToList();
            OCIChar first = females.FirstOrDefault();
            OCIChar second = females.FirstOrDefault(f => f != first);
            var rows = new List<Row>();
            foreach (OCIChar c in chars)
            {
                var r = new Row
                {
                    oci = c,
                    name = NameOf(c),
                    female = IsFemale(c),
                    hAnime = c.isHAnime,
                    cur1 = c.animeOptionParam1,
                    cur2 = c.animeOptionParam2,
                };
                rows.Add(r);
                if (!r.hAnime) continue;
                string p1 = ParamName(c, 0), p2 = ParamName(c, 1);
                r.has1 = !string.IsNullOrEmpty(p1);
                r.has2 = !string.IsNullOrEmpty(p2);
                r.partnerHeight = p1 == "height1";
                if (r.has1)
                {
                    OCIChar src = r.female ? (r.partnerHeight ? females.FirstOrDefault(f => f != c) : c)
                                           : (r.partnerHeight ? second : first);
                    if (src != null) r.want1 = Height(src);
                }
                if (r.has2)
                {
                    // 女1人の体位の女キャラは本人の胸。それ以外（男・女2人の体位）は 1人目の女キャラの胸
                    OCIChar src = r.female && !r.partnerHeight ? c : first;
                    if (src != null) r.want2 = Bust(src);
                }
            }
            return rows;
        }

        /// <summary>本編の値と違うものを書き換える。書き換えた人数を返す</summary>
        public static int Apply(List<Row> rows)
        {
            List<Row> targets = rows.Where(r => r.Differs1 || r.Differs2).ToList();
            if (targets.Count == 0) return 0;
            var keys = new int[targets.Count];
            var before = new float[targets.Count, 2];
            var after = new float[targets.Count, 2];
            for (int i = 0; i < targets.Count; i++)
            {
                Row r = targets[i];
                keys[i] = r.oci.objectInfo.dicKey;
                before[i, 0] = r.cur1;
                before[i, 1] = r.cur2;
                after[i, 0] = r.Differs1 ? r.want1.Value : r.cur1;
                after[i, 1] = r.Differs2 ? r.want2.Value : r.cur2;
            }
            var cmd = new ParamCommand(keys, before, after);
            try { Singleton<UndoRedoManager>.Instance.Do(cmd); }   // Do が書き換えて、履歴に積む
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"[SME-HANIME] 取り消しの履歴に積めない（書き換えだけ行う）: {ex.Message}");
                cmd.Do();
            }
            foreach (Row r in targets)
                Plugin.Logger.LogInfo($"[SME-HANIME] {r.name}: 補助1 {r.cur1:0.00}->{(r.Differs1 ? r.want1.Value : r.cur1):0.00} 補助2 {r.cur2:0.00}->{(r.Differs2 ? r.want2.Value : r.cur2):0.00}");
            return targets.Count;
        }

        /// <summary>バニラのアニメコントローラーの数値を出し直す（開いていれば）</summary>
        private static void RefreshVanillaPanel()
        {
            foreach (AnimeControl ac in UnityEngine.Object.FindObjectsOfType<AnimeControl>())
            {
                if (ac == null || ac.objectCtrlInfo == null) continue;
                try { ac.UpdateInfo(); }
                catch (System.Exception ex) { Plugin.Logger.LogWarning($"[SME-HANIME] アニメコントローラーの表示を更新できない: {ex.Message}"); }
            }
        }

        /// <summary>スタジオの取り消しの履歴に積む1件。キャラは dicKey で引く（バニラの AnimeCommand と同じ）</summary>
        private class ParamCommand : ICommand
        {
            private readonly int[] keys;
            private readonly float[,] before, after;
            public ParamCommand(int[] keys, float[,] before, float[,] after) { this.keys = keys; this.before = before; this.after = after; }
            public void Do() { Set(after); }
            public void Redo() { Set(after); }
            public void Undo() { Set(before); }

            private void Set(float[,] v)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    OCIChar c = Studio.Studio.GetCtrlInfo(keys[i]) as OCIChar;
                    if (c == null) continue;
                    c.animeOptionParam1 = v[i, 0];
                    c.animeOptionParam2 = v[i, 1];
                }
                RefreshVanillaPanel();
            }
        }
    }
}
