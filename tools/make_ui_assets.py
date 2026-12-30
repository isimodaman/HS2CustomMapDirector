# -*- coding: utf-8 -*-
"""
座標操作 UI の素材（documents/UI素材/座標操作UI_素材.png）から、Map Controller が使うテクスチャを切り出す。

    python make_ui_assets.py

素材は白地に黒い形（作者 作。アルファ付きで渡されたが、受け渡しの途中で平らになった）。
**黒さをアルファにして、白い形として書き出す。** 色はスタジオの中で GUI.color を掛けて付ける。

書き出すもの（StudioMapEditor/Assets/、DLL に埋め込む）:
  icon_move / icon_scale / icon_rotate     … 左のモードのボタン
  pad_<mode>_<part>.png                    … パッドの層。mode = move / rotate / scale
       part = up / right / left（矢印・輪） と face_left / face_right / face_bottom（面）
       同じパッドの層はすべて同じ大きさ・同じ原点（重ねて描けばパッドになる）
  wedge.png                                … くさび形のドラッグ起点エリア。素材からの切り出しは段が付いたので、
                                             素材の比率（左端 1/6 → 右端いっぱい）で描く
  pads.txt                                 … パッドの中心（層の画像の中の座標）

パッドの部品は、つながった塊（連結成分）を中心から見た向きで振り分ける（60° ずつ6つ）:
  上 90° = up、右下 -30° = right、左下 210° = left、右上 30° = face_right、左上 150° = face_left、下 270° = face_bottom
"""
import math
import os
import sys
from collections import deque

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SRC = os.path.join(ROOT, 'documents', 'UI素材', '座標操作UI_素材.png')
# 拡縮モードのパッドは色付きの別素材（2026-10-26 作者。XZY・XY/YZ/XZ の表記入り、本物のアルファ付き）。
# 色はそのまま使い、層ごとに切り出す。強調表示用に白い形（_mask）も書き出す
SCALE_SRC = os.path.join(ROOT, 'documents', 'UI素材', 'MapControler_UI_scale.png')
# モードのアイコンも別素材（2026-10-26 作者。白・本物のアルファ付き、縦に 移動・回転・拡縮）。**等倍で使う**
ICON_SRC = os.path.join(ROOT, 'documents', 'UI素材', 'MapControler_UI_3mode_icon.png')
OUT = os.path.join(ROOT, 'StudioMapEditor', 'Assets')

# 白い枠（パネル）の範囲。make_ui_assets を作ったとき（2026-10-25）の素材で実測
PANELS = {'move': (6, 7, 563, 312), 'rotate': (8, 343, 565, 648), 'scale': (8, 671, 565, 976)}
PAD_X = (105, 345)              # パネルの中のパッドの横の範囲
ICON_X = (18, 98)               # 左のアイコンの列（移動パネルにだけある）
ICONS = [('icon_move', 35, 112), ('icon_scale', 115, 192), ('icon_rotate', 195, 272)]   # y の範囲（パネル座標）

SECTORS = {'up': 90, 'face_right': 30, 'right': -30, 'face_bottom': -90, 'left': -150, 'face_left': 150}
# 回転の絵は輪が3つだけ。輪の下半分は真下（-90°）寄りに来るので、6分割だと面に入ってしまう → 3分割
SECTORS_ROTATE = {'up': 90, 'right': -30, 'left': -150}


def mask_of(img):
    """黒いほど不透明な白い画像（RGBA）"""
    g = img.convert('L')
    a = g.point(lambda v: 255 - v)
    out = Image.new('RGBA', g.size, (255, 255, 255, 0))
    out.putalpha(a)
    return out


def components(alpha, thr=96):
    w, h = alpha.size
    px = alpha.load()
    seen = [[False] * w for _ in range(h)]
    comps = []
    for y in range(h):
        for x in range(w):
            if seen[y][x] or px[x, y] < thr:
                continue
            q = deque([(x, y)])
            seen[y][x] = True
            pts = []
            while q:
                cx, cy = q.popleft()
                pts.append((cx, cy))
                for nx, ny in ((cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1)):
                    if 0 <= nx < w and 0 <= ny < h and not seen[ny][nx] and px[nx, ny] >= thr:
                        seen[ny][nx] = True
                        q.append((nx, ny))
            if len(pts) >= 12:
                comps.append(pts)
    return comps


def sector_of(cx, cy, ox, oy, sectors):
    ang = math.degrees(math.atan2(oy - cy, cx - ox))   # 画像の y は下向きなので反転
    best, bd = None, 999
    for name, a in sectors.items():
        d = abs((ang - a + 180) % 360 - 180)
        if d < bd:
            best, bd = name, d
    return best


def crop_trim(img, pad=2):
    bbox = img.getchannel('A').point(lambda v: 255 if v >= 16 else 0).getbbox()
    x0, y0, x1, y1 = bbox
    return img.crop((max(0, x0 - pad), max(0, y0 - pad), min(img.width, x1 + pad), min(img.height, y1 + pad)))


def save_wedge(path, w=160, h=24, k=4):
    from PIL import ImageDraw
    big = Image.new('L', (w * k, h * k), 0)
    ImageDraw.Draw(big).polygon([(0, h * k), (w * k, h * k), (w * k, 0), (0, h * k * 5 // 6)], fill=255)
    a = big.resize((w, h), Image.LANCZOS)
    img = Image.new('RGBA', (w, h), (255, 255, 255, 0))
    img.putalpha(a)
    img.save(path)


def split_colored(path, mode):
    """色付きの素材を、つながった塊ごとに中心から見た向きで層に分ける。色はそのまま"""
    src = Image.open(path).convert('RGBA')
    alpha = src.getchannel('A')
    ab = alpha.point(lambda v: 255 if v >= 40 else 0).getbbox()
    src = src.crop((ab[0] - 4, ab[1] - 4, ab[2] + 4, ab[3] + 4))
    alpha = src.getchannel('A')
    ox, oy = src.width / 2.0, src.height / 2.0
    comps = components(alpha, thr=40)
    layers = {k: Image.new('L', src.size, 0) for k in SECTORS}
    ap = alpha.load()
    for pts in comps:
        cx = sum(p[0] for p in pts) / len(pts)
        cy = sum(p[1] for p in pts) / len(pts)
        lp = layers[sector_of(cx, cy, ox, oy, SECTORS)].load()
        for (x, y) in pts:
            for dx in (-2, -1, 0, 1, 2):
                for dy in (-2, -1, 0, 1, 2):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < src.width and 0 <= ny < src.height and ap[nx, ny] > lp[nx, ny]:
                        lp[nx, ny] = ap[nx, ny]
    for name, l in layers.items():
        if l.getbbox() is None:
            continue
        col = src.copy()
        col.putalpha(l)
        col.save(os.path.join(OUT, 'pad_%s_%s.png' % (mode, name)))
        m = Image.new('RGBA', src.size, (255, 255, 255, 0))
        m.putalpha(l)
        m.save(os.path.join(OUT, 'pad_%s_%s_mask.png' % (mode, name)))
    print('%s(色付き): %dx%d center=(%.1f, %.1f) parts=%s' % (mode, src.width, src.height, ox, oy,
          sorted(k for k, l in layers.items() if l.getbbox() is not None)))
    return '%s %d %d %.1f %.1f' % (mode, src.width, src.height, ox, oy)


def save_icons(path):
    """縦に並んだ3つのアイコンを、中身のある行の帯ごとに切り出す（上から 移動・回転・拡縮）。等倍のまま"""
    im = Image.open(path).convert('RGBA')
    a = im.getchannel('A')
    rows = [any(a.getpixel((x, y)) > 40 for x in range(im.width)) for y in range(im.height)]
    bands, start = [], None
    for y, v in enumerate(rows + [False]):
        if v and start is None:
            start = y
        if not v and start is not None:
            bands.append((start, y))
            start = None
    assert len(bands) == 3, 'アイコンの帯が %d 本' % len(bands)
    for name, (y0, y1) in zip(('icon_move', 'icon_rotate', 'icon_scale'), bands):
        im.crop((0, y0, im.width, y1)).save(os.path.join(OUT, name + '.png'))
        print('%s: %dx%d' % (name, im.width, y1 - y0))


def main():
    os.makedirs(OUT, exist_ok=True)
    src = Image.open(SRC).convert('RGBA')
    centers = []
    for mode, (x0, y0, x1, y1) in PANELS.items():
        panel = src.crop((x0, y0, x1, y1))
        if mode == 'move':
            for name, ya, yb in ICONS:
                crop_trim(mask_of(panel.crop((ICON_X[0], ya, ICON_X[1], yb)))).save(os.path.join(OUT, name + '.png'))
            save_wedge(os.path.join(OUT, 'wedge.png'))

        pad = mask_of(panel.crop((PAD_X[0], 0, PAD_X[1], panel.height)))
        bbox = pad.getchannel('A').point(lambda v: 255 if v >= 96 else 0).getbbox()
        pad = pad.crop((bbox[0] - 4, bbox[1] - 4, bbox[2] + 4, bbox[3] + 4))
        alpha = pad.getchannel('A')
        comps = components(alpha)

        # 中心: 全体の外接矩形の中心（パッドの絵は中心に対して上下左右がほぼ対称）
        ab = alpha.point(lambda v: 255 if v >= 96 else 0).getbbox()
        ox, oy = (ab[0] + ab[2]) / 2.0, (ab[1] + ab[3]) / 2.0

        layers = {k: Image.new('L', pad.size, 0) for k in SECTORS}
        for pts in comps:
            cx = sum(p[0] for p in pts) / len(pts)
            cy = sum(p[1] for p in pts) / len(pts)
            name = sector_of(cx, cy, ox, oy, SECTORS_ROTATE if mode == 'rotate' else SECTORS)
            lp = layers[name].load()
            ap = alpha.load()
            # 縁のなめらかさを残すため、塊の画素だけでなく周囲 1px の半透明も写す
            for (x, y) in pts:
                for dx in (-1, 0, 1):
                    for dy in (-1, 0, 1):
                        nx, ny = x + dx, y + dy
                        if 0 <= nx < pad.width and 0 <= ny < pad.height and ap[nx, ny] > lp[nx, ny]:
                            lp[nx, ny] = ap[nx, ny]
        for name, l in layers.items():
            if l.getbbox() is None:
                continue
            img = Image.new('RGBA', pad.size, (255, 255, 255, 0))
            img.putalpha(l)
            img.save(os.path.join(OUT, 'pad_%s_%s.png' % (mode, name)))
        if mode == 'scale' and os.path.exists(SCALE_SRC):
            continue   # 色付きの別素材で作る（下）
        centers.append('%s %d %d %.1f %.1f' % (mode, pad.width, pad.height, ox, oy))
        print('%s: %dx%d center=(%.1f, %.1f) parts=%s' % (mode, pad.width, pad.height, ox, oy,
              sorted(k for k, l in layers.items() if l.getbbox() is not None)))
    if os.path.exists(SCALE_SRC):
        centers.append(split_colored(SCALE_SRC, 'scale'))
    if os.path.exists(ICON_SRC):
        save_icons(ICON_SRC)
    with open(os.path.join(OUT, 'pads.txt'), 'w', encoding='utf-8') as f:
        f.write('# mode width height centerX centerY（画像の左上原点）\n' + '\n'.join(centers) + '\n')


if __name__ == '__main__':
    main()
