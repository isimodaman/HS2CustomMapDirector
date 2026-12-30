using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using BepInEx.Configuration;
using UnityEngine;

namespace HS2MapEdit
{
    /// <summary>
    /// 表示の言語（CMD v0.40.0.0 / SME v0.21.0.0、2026-12-30 作者）。cfg には値の名前で書かれるので、名前は変えない。
    /// 足すときは、ここに1つと、Lang.xml に同じ名前の localize を1つ
    /// </summary>
    internal enum UiLanguage
    {
        Japanese,   // 原文。表は引かない
        English,
    }

    /// <summary>
    /// ConfigurationManager に渡す表示の指定。CM は Config の Tags から「型名が ConfigurationManagerAttributes のもの」を探し、
    /// 同じ名前の public フィールドを写し取る（v0.25.2.0 から。CM v19 を逆コンパイルして確認）。向こうの DLL は参照しない
    /// </summary>
#pragma warning disable CS0649   // CM が名前で読むだけのフィールドがある（SME は Browsable を使わない）
    internal sealed class ConfigurationManagerAttributes
    {
        public int? Order;            // 大きいほど上
        public bool? Browsable;       // false なら CM に出さない（パネルで切り替える項目）
        public string DispName;
        public string Description;
        public Action<ConfigEntryBase> CustomDrawer;
    }
#pragma warning restore CS0649

    /// <summary>
    /// 画面の文字の訳（CMD・SME で共用。BachiBittan v0.12.0.0 と同じ作り）。**日本語の原文がそのまま見出しになる。**
    /// 訳は DLL に埋め込んだ Lang.xml から引き、無ければ原文を出す ―― 訳が欠けても壊れない。
    /// 別ファイルにしないのは、配るときに入れ忘れると黙って日本語になるため。
    ///
    /// **通すのは画面と Config の名前・説明だけ。** ログは日本語のまま。
    /// 訳の不具合そのものを知らせる警告だけは、訳せないので英語で直に書く
    /// </summary>
    internal static class UiText
    {
        private const string ResourceName = "HS2MapEdit.Lang.xml";

        private static readonly Dictionary<UiLanguage, Dictionary<string, string>> tables = new Dictionary<UiLanguage, Dictionary<string, string>>();

        /// <summary>いまの言語の訳。日本語のときと、表が読めないときは null（原文を出す）</summary>
        private static Dictionary<string, string> table;

        /// <summary>訳が無いと知らせた見出し。毎フレーム引くので、1つにつき1回だけ書く</summary>
        private static readonly HashSet<string> missing = new HashSet<string>();
        private static Action<string> warn;

        /// <summary>言語を変えるたびに増える。文字の幅を測って控えている側は、これが変わったら測り直す</summary>
        internal static int Revision { get; private set; }

        internal static UiLanguage Current { get; private set; }

        internal static ConfigEntry<UiLanguage> Language { get; private set; }

        /// <summary>原文に対する訳。訳が無ければ原文をそのまま返す（ログに1回だけ知らせる）。**文字の定数だけを渡す**</summary>
        internal static string L(string ja)
        {
            if (table == null || ja == null) return ja;
            string t;
            if (table.TryGetValue(ja, out t)) return t;
            if (missing.Add(ja) && warn != null) warn("[LANG] No translation, showing the Japanese text: " + ja);
            return ja;
        }

        /// <summary>書式つき。見出しは {0} などを含んだ原文の書式</summary>
        internal static string F(string jaFormat, params object[] args)
        {
            string fmt = L(jaFormat);
            try { return string.Format(fmt, args); }
            catch (FormatException) { return string.Format(jaFormat, args); }   // 訳の {n} が壊れていても原文で出す
        }

        /// <summary>中身が決まっていない文字（ほかの所が作った知らせなど）。表にあれば訳し、無ければ黙ってそのまま</summary>
        internal static string LOpt(string s)
        {
            if (table == null || s == null) return s;
            string t;
            return table.TryGetValue(s, out t) ? t : s;
        }

        /// <summary>
        /// 表を読み、言語の項目を作る。**Awake で、ほかの Config.Bind より前に呼ぶ**（Config の名前・説明も訳を通すため）。
        /// 表が読めなくても原文で動くので、例外は外へ出さない
        /// </summary>
        internal static ConfigEntry<UiLanguage> Init(ConfigFile config, string section, Action<string> warnLog)
        {
            warn = warnLog;
            Load();
            // 名前と説明は日英を並べて固定する（読めない言語にしてしまっても、戻す場所が分かるように）
            Language = config.Bind(section, "Language", UiLanguage.Japanese, new ConfigDescription(
                "Language of the panel and of these settings / パネルとこの設定画面の表示の言語",
                null, new ConfigurationManagerAttributes { Order = 1000, DispName = "Language / 言語", CustomDrawer = DrawLanguage }));
            Apply(Language.Value);
            Language.SettingChanged += (s, e) => { Apply(Language.Value); RefreshConfig(); };
            return Language;
        }

        /// <summary>CM の言語の欄。選択肢の型は CM ではプルダウンになるので、ラジオボタンを自分で描く</summary>
        private static void DrawLanguage(ConfigEntryBase entry)
        {
            ConfigEntry<UiLanguage> e = entry as ConfigEntry<UiLanguage>;
            if (e == null) return;
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(e.Value == UiLanguage.Japanese, "日本語", GUILayout.ExpandWidth(false)) && e.Value != UiLanguage.Japanese)
                e.Value = UiLanguage.Japanese;
            GUILayout.Space(16f);
            if (GUILayout.Toggle(e.Value == UiLanguage.English, "English", GUILayout.ExpandWidth(false)) && e.Value != UiLanguage.English)
                e.Value = UiLanguage.English;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static void Load()
        {
            tables.Clear();
            try
            {
                using (Stream s = typeof(UiText).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (s == null) { if (warn != null) warn("[LANG] The translation table is missing from the DLL; the UI stays in Japanese"); return; }
                    XmlDocument xml = new XmlDocument();
                    xml.Load(s);
                    foreach (XmlNode localize in xml.SelectNodes("/HS2MapEdit/localize"))
                    {
                        string name = Attribute(localize, "language");
                        if (name == null || !Enum.IsDefined(typeof(UiLanguage), name))
                        {
                            if (warn != null) warn("[LANG] Unknown language in the translation table: " + (name ?? "(no language attribute)"));
                            continue;
                        }
                        Dictionary<string, string> t = new Dictionary<string, string>();
                        foreach (XmlNode replace in localize.SelectNodes("replace"))
                        {
                            string target = Attribute(replace, "target");
                            string value = Attribute(replace, "value");
                            if (target != null && value != null) t[target] = value;
                        }
                        tables[(UiLanguage)Enum.Parse(typeof(UiLanguage), name)] = t;
                    }
                }
            }
            catch (Exception ex)
            {
                if (warn != null) warn("[LANG] Could not read the translation table; the UI stays in Japanese: " + ex.Message);
            }
        }

        private static void Apply(UiLanguage language)
        {
            Current = language;
            table = null;
            // 日本語は原文そのもの。表が無いのが正しいので、知らせない
            if (language != UiLanguage.Japanese && !tables.TryGetValue(language, out table) && warn != null)
                warn("[LANG] No translation table for " + language + "; the UI stays in Japanese");
            missing.Clear();
            Revision++;
        }

        private static string Attribute(XmlNode node, string name)
        {
            XmlAttribute a = node.Attributes != null ? node.Attributes[name] : null;
            return a != null ? a.Value : null;
        }

        // ==================== Config の名前と説明 ====================
        // **cfg の見出しと項目名は変えない。** cfg の中ではそれが設定を見分ける名前そのもので、言語に合わせて変えると
        // 切り替えるたびに別の項目になり、値が既定へ戻る。画面に出す名前（DispName）と説明だけを訳す。
        // CM は設定画面を開くたびに名前を読み直すので、言語を変えたら属性の中身を差し替えておけば、次に開いたとき変わる

        private sealed class ConfigLabel
        {
            internal ConfigurationManagerAttributes attrs;
            internal string name, description;   // どちらも日本語の原文
        }

        private static readonly List<ConfigLabel> labels = new List<ConfigLabel>();

        /// <summary>
        /// Config.Bind に渡す説明。名前と説明は日本語の原文で渡す。cfg に書かれる説明は、起動したときの言語になる
        /// </summary>
        internal static ConfigDescription Describe(string jaName, string jaDescription, AcceptableValueBase range = null,
                                                   ConfigurationManagerAttributes attrs = null)
        {
            if (attrs == null) attrs = new ConfigurationManagerAttributes();
            // 並びは作った順に固定する。任せると名前順なので、言語を変えるたびに並びも変わる
            if (attrs.Order == null) attrs.Order = -labels.Count;
            ConfigLabel l = new ConfigLabel { attrs = attrs, name = jaName, description = jaDescription };
            labels.Add(l);
            Translate(l);
            return new ConfigDescription(attrs.Description, range, attrs);
        }

        private static void RefreshConfig()
        {
            foreach (ConfigLabel l in labels) Translate(l);
        }

        private static void Translate(ConfigLabel l)
        {
            l.attrs.DispName = L(l.name);
            l.attrs.Description = L(l.description);
        }
    }
}
