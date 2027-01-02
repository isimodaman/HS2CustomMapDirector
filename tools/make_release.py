# -*- coding: utf-8 -*-
"""
配布物（zip）を作る（2026-10-29）。

    python tools/make_release.py [ゲームのフォルダ]

zip の中は、解凍した中身をゲームのフォルダへそのままコピーすれば正しい場所に入る並び:
  BepInEx/plugins/HS2CustomMapDirector/  CMD と、CMD が使う DLL
  BepInEx/plugins/HS2StudioMapEditor/    HS2 Studio Map Editor
  BepInEx/plugins/HS2_BetterHScenesAdvFix/  HS2-BetterHScenes ADV Fix（v0.40.0.3 から同梱。CMD とは別のプラグイン）
  mods/[CMD] Blank Stage.zipmod
  README_CustomMapDirector.md / README_StudioMapEditor.md / README_BetterHScenesAdvFix.md / LICENSE   （これだけはコピー不要）

DLL はビルドの出力（bin/Release）から取る。Blank Stage はゲームの mods にあるものを取る
（作り方は HS2-BlankStage/pack_blankstage.py。ここでは作らない）。
出力は release/（Git には入れない）。
"""
import os, re, sys, zipfile, hashlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME = sys.argv[1] if len(sys.argv) > 1 else r'E:\illusion\HoneySelect 2'


def version(path, pattern):
    m = re.search(pattern, open(path, encoding='utf-8-sig').read())
    assert m, '%s に版数が無い' % path
    return m.group(1)


cmd_ver = version(os.path.join(ROOT, 'hs2importer_main.cs'), r'public const string Version = "([\d.]+)"')
sme_ver = version(os.path.join(ROOT, 'StudioMapEditor', 'Plugin.cs'), r'public const string Version = "([\d.]+)"')
bs_ver = version(os.path.join(ROOT, 'HS2-BlankStage', 'pack_blankstage.py'), r"VERSION\s*=\s*'([\d.]+)'")
ADVFIX = os.path.join(ROOT, 'HS2-BetterHScenes_AdvFix')
adv_ver = version(os.path.join(ADVFIX, 'BetterHScenesAdvFix.cs'), r'public const string PluginVersion = "([\d.]+)"')

# README の版数は手で書くので、ソースの定数と合っているか確かめる（汎用ツール開発規則 §2）
for readme, ver in ((os.path.join(ROOT, 'README.md'), cmd_ver), (os.path.join(ROOT, 'StudioMapEditor', 'README.md'), sme_ver),
                    (os.path.join(ADVFIX, 'README.md'), adv_ver)):
    text = open(readme, encoding='utf-8').read()
    assert ('**Version %s (beta)**' % ver) in text and ('**v%s（β版）**' % ver) in text, '%s の版数が %s ではない' % (readme, ver)

lib = os.path.join(ROOT, 'lib')
blank_stage = os.path.join(GAME, 'mods', '[CMD] Blank Stage.zipmod')
files = [  # (zip の中のパス, 元のファイル)
    ('BepInEx/plugins/HS2CustomMapDirector/HS2CustomMapDirector.dll', os.path.join(ROOT, 'bin', 'Release', 'HS2CustomMapDirector.dll')),
    ('BepInEx/plugins/HS2CustomMapDirector/AssetsTools.NET.dll', os.path.join(lib, 'AssetsTools.NET.dll')),
    ('BepInEx/plugins/HS2CustomMapDirector/netstandard.dll', os.path.join(lib, 'netstandard.dll')),
    # ゲームの Managed に無い。CMD が zipmod を読むのに使う。
    # **配るのは Mono 版（MIT）**: Unity 2018.4.11f1 の MonoBleedingEdge/lib/mono/4.5 から取ったもの。
    # lib/ 直下のものは .NET Framework 4.8（Microsoft）の物で、ビルドの参照用。単体で配ってはいけない（2026-10-29 に気付いた）
    ('BepInEx/plugins/HS2CustomMapDirector/System.IO.Compression.dll', os.path.join(lib, 'redist', 'System.IO.Compression.dll')),
    ('BepInEx/plugins/HS2CustomMapDirector/System.IO.Compression.FileSystem.dll', os.path.join(lib, 'redist', 'System.IO.Compression.FileSystem.dll')),
    ('BepInEx/plugins/HS2StudioMapEditor/HS2StudioMapEditor.dll', os.path.join(ROOT, 'StudioMapEditor', 'bin', 'Release', 'HS2StudioMapEditor.dll')),
    ('BepInEx/plugins/HS2StudioMapEditor/AssetsTools.NET.dll', os.path.join(lib, 'AssetsTools.NET.dll')),
    ('BepInEx/plugins/HS2StudioMapEditor/netstandard.dll', os.path.join(lib, 'netstandard.dll')),
    ('BepInEx/plugins/HS2_BetterHScenesAdvFix/HS2_BetterHScenesAdvFix.dll', os.path.join(ADVFIX, 'bin', 'Release', 'HS2_BetterHScenesAdvFix.dll')),
    ('mods/[CMD] Blank Stage.zipmod', blank_stage),
    ('LICENSE', os.path.join(ROOT, 'LICENSE')),
]

# README は名前を分け、互いへのリンクを zip の中の名前に直す
readmes = {
    'README_CustomMapDirector.md': os.path.join(ROOT, 'README.md'),
    'README_StudioMapEditor.md': os.path.join(ROOT, 'StudioMapEditor', 'README.md'),
    'README_BetterHScenesAdvFix.md': os.path.join(ADVFIX, 'README.md'),
}
links = [('StudioMapEditor/README.md', 'README_StudioMapEditor.md'), ("CMD's README", "CMD's README (README_CustomMapDirector.md)"),
         ('HS2-BetterHScenes_AdvFix/README.md', 'README_BetterHScenesAdvFix.md')]

# Blank Stage の版数を zipmod の manifest.xml で確かめる（mods にあるのが古い版のまま、を防ぐ）
with zipfile.ZipFile(blank_stage) as z:
    m = re.search(r'<version>([\d.]+)</version>', z.read('manifest.xml').decode('utf-8'))
    assert m and m.group(1) == bs_ver, 'mods の Blank Stage が %s（%s のはず）' % (m and m.group(1), bs_ver)

out_dir = os.path.join(ROOT, 'release')
os.makedirs(out_dir, exist_ok=True)
out = os.path.join(out_dir, 'HS2_CustomMapDirector_v%s.zip' % cmd_ver)

with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for arc, src in files:
        assert os.path.isfile(src), '無い: %s' % src
        z.write(src, arc)
        print('%-64s %10d  %s' % (arc, os.path.getsize(src), hashlib.md5(open(src, 'rb').read()).hexdigest()[:8]))
    for arc, src in readmes.items():
        text = open(src, encoding='utf-8').read()
        for a, b in links:
            text = text.replace(a, b)
        z.writestr(arc, text.encode('utf-8'))
        print('%-64s %10d' % (arc, len(text.encode('utf-8'))))

print()
print('CMD v%s / HS2 Studio Map Editor v%s / HS2-BetterHScenes ADV Fix v%s / Blank Stage %s' % (cmd_ver, sme_ver, adv_ver, bs_ver))
print('出力: %s  (%.1f KB)' % (out, os.path.getsize(out) / 1024.0))
