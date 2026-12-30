# -*- coding: utf-8 -*-
"""
Unity で焼いた [CMD] Blank Stage のバンドルを .zipmod に固める（4.0.0、2026-10-28。4.1.0: H ポイントを高さ 0.5 に、2026-11-15）。

    python pack_blankstage.py <BuildOutput/isimodaman_cmd_blankstage> <出力先.zipmod>

バンドルは UnityAssets/Editor/BlankStageBuilder.cs が作る（Unity 2018.4.11f1、BuildAll）。
**中身は全部自作。** 3.x までの repack_base_map.py（Fouetty Motel の再梱包）は使わない。

zipmod の並びは 3.1.0 と同じ。Sideloader・CMD・保存済みの設定から見て何も変わらない:
  manifest.xml
  abdata/isimodaman_cmd_blankstage.unity3d            AssetBundleManifest（Unity が出力フォルダ名で作るもの）
  abdata/<各バンドル>                                  シーン・サムネ・MapInfo・eventcg
  abdata/studio/info/isimodaman/Map_blankstage.csv    スタジオのマップ一覧
"""
import os, sys, zipfile, UnityPy

GUID     = 'isimodaman.hs2.cmd.blankstage'
MODNAME  = '[CMD] Blank Stage'
VERSION  = '4.1.0'
AUTHOR   = 'isimodaman'
MANIFEST = 'isimodaman_cmd_blankstage'
MAPNAME  = '[CMD] Blank Stage'
SCENE_ASSET = 'blank_stage'

BUNDLE_DIR = '%s_bundles/%s/' % (MANIFEST, MANIFEST)
BUNDLES = [
    BUNDLE_DIR + 'data_scene_000.unity3d',
    BUNDLE_DIR + 'data_thumbnail_000.unity3d',
    'map/list/mapinfo/[0cmd]_blankstage_mapdata_000.unity3d',
    'adv/eventcg/930001.unity3d',
]

src, out = sys.argv[1], sys.argv[2]


def check(path):
    """読み直して壊れていないか確かめる。**潰れたバンドルは例外を投げず、黙って0オブジェクトになる**"""
    env = UnityPy.load(path)
    n = len(list(env.objects))
    assert n > 0, '%s: オブジェクトが無い' % path
    return n


manifest_xml = (
    '<?xml version="1.0" encoding="utf-8"?>\n'
    '<manifest schema-ver="1">\n'
    '    <guid>%s</guid>\n'
    '    <name>%s</name>\n'
    '    <version>%s</version>\n'
    '    <author>%s</author>\n'
    '    <description>Empty base map for HS2 Custom Map Director. '
    'Load Studio scenes and maps onto it with CMD.</description>\n'
    '    <website></website>\n'
    '    <hs2-scene-dependency manifest="%s">\n'
    '        <dependency bundle="%s" asset="%s" />\n'
    '    </hs2-scene-dependency>\n'
    '</manifest>\n'
) % (GUID, MODNAME, VERSION, AUTHOR, MANIFEST, BUNDLES[0], SCENE_ASSET)

# スタジオのマップ一覧（Map_*.csv）。列は 番号,名前,バンドル,シーン名,マニフェスト
map_csv = ('MAPMOD,,,\r\nMAPMOD,,,\r\n0,%s,%s,%s,%s\r\n' % (MAPNAME, BUNDLES[0], SCENE_ASSET, MANIFEST))

with zipfile.ZipFile(out, 'w', zipfile.ZIP_STORED) as z:   # 既存の MOD に合わせて全エントリ無圧縮（バンドルは中で LZ4 済み）
    z.writestr('manifest.xml', manifest_xml)
    p = os.path.join(src, MANIFEST)
    print('%-80s %6d objects' % (MANIFEST, check(p)))
    z.write(p, 'abdata/%s.unity3d' % MANIFEST)
    for b in BUNDLES:
        p = os.path.join(src, b)
        print('%-80s %6d objects' % (b, check(p)))
        z.write(p, 'abdata/' + b)
    z.writestr('abdata/studio/info/%s/Map_blankstage.csv' % AUTHOR, map_csv)

print('出力: %s  (%.1f KB)' % (out, os.path.getsize(out) / 1024.0))
