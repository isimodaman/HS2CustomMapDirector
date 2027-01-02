using System.Reflection;
using System.Runtime.InteropServices;

// DLLをエクスプローラーで開いたときの「詳細」タブに出る情報。
// 記名は isimodaman で統一する（BepInEXplugin開発ガイドライン「公開用ファイルの記名」）。
[assembly: AssemblyTitle("HS2 Custom Map Director")]
[assembly: AssemblyProduct("HS2 Custom Map Director")]
[assembly: AssemblyDescription("Studioで作ったシーンからHシーンのカスタムマップを構築し、構成を保存・再現する")]
[assembly: AssemblyCompany("isimodaman")]
[assembly: AssemblyCopyright("Copyright © 2026 isimodaman")]

[assembly: ComVisible(false)]

// **バージョンの正本は HS2_ImporterCore.Version。** こちらは表示用の写し。
// 更新するときは必ず両方を合わせること。
[assembly: AssemblyVersion("0.40.0.2")]
[assembly: AssemblyFileVersion("0.40.0.2")]
