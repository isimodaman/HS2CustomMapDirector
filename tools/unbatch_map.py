# -*- coding: utf-8 -*-
"""
静的バッチ済みのマップ MOD を「静的バッチ無し」に作り変える。

    python unbatch_map.py <元.zipmod> <出力.zipmod> [シーンバンドルのパス ...]

シーンバンドルのパスを省くと、zipmod 内の静的バッチを含むシーンバンドルを全部変換する。

**出力のファイル名は `<元の名前>_cmd.zipmod` にする**（作者 指定、2026-10-19）。変換版だと一目で分かるように。
Sideloader は中の GUID で区別するので、ファイル名を変えても既存のシーンPNGはそのまま使える。
**元の zipmod は mods の外へ退避すること。** 同じ GUID が2本あると、どちらか片方しか読まれない。

なぜ要るか（2026-10-18）:
  静的バッチは、ビルド時に複数のメッシュを1本の「結合メッシュ」にまとめ、頂点をワールド座標で
  焼き込む。個々の Transform を動かしても描画が付いてこないので、スタジオのエディタでも CMD でも
  マップの中のオブジェクトを1個ずつ動かせない。結合メッシュは m_IsReadable=False で、実行時に
  CPU 側から読めない。**ファイルの中には頂点がそのまま入っている**ので、ここで切り出す。

やること:
  * 静的バッチに入っている MeshRenderer ごとに、結合メッシュから自分の区画
    （m_StaticBatchInfo の firstSubMesh / subMeshCount）を切り出して、新しい Mesh を作る
  * 頂点は焼き込み時のワールド座標なので、そのオブジェクトのワールド行列の逆で元の位置基準へ戻す
    （位置は逆行列、法線は転置、接線は逆行列の線形部分。どちらも正規化し直す）
  * MeshFilter を新しい Mesh へ向け、m_StaticBatchInfo を {0, 0} にする（＝静的バッチから外れる）
  * どこからも参照されなくなった結合メッシュは消す

触らないもの:
  * 頂点の UV・色などは**バイト列のまま**写す（形式を解釈しない）。変えるのは位置・法線・接線だけ
  * 階層（GameObject / Transform）・材質・ライトマップの設定

**同じオブジェクトを2回 read → save しない。** UnityPy の read_typetree は save 後も元のバイト列を
読むので、2回目の save が1回目を消す（Blank Stage で2回踏んだ。メモリ unitypy-bundle-rewrite-traps）。
"""
import copy
import struct
import sys
import zipfile

import numpy as np
import UnityPy
from UnityPy.files import SerializedFile

# 2018 の VertexFormat。ここで扱うのは位置・法線・接線の形式だけ
FMT_FLOAT32 = 0
FMT_FLOAT16 = 1
CH_POS, CH_NORMAL, CH_TANGENT = 0, 1, 2

# バンドルの書き出し形式。HS2-BlankStage/repack_base_map.py と同じ理由で (0x42, 2):
# packer='lz4' はディレクトリ情報を末尾に置き、Sideloader の CAB 衝突の救済（先頭1024バイトしか見ない）が空振りする
PACKER = (0x42, 2)


def say(s):
    print(s, flush=True)


# ---------------------------------------------------------------------------
# 行列
# ---------------------------------------------------------------------------
def trs(t):
    p, q, s = t['m_LocalPosition'], t['m_LocalRotation'], t['m_LocalScale']
    x, y, z, w = q['x'], q['y'], q['z'], q['w']
    r = np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ], dtype=np.float64)
    m = np.eye(4)
    m[:3, :3] = r * np.array([s['x'], s['y'], s['z']])
    m[:3, 3] = [p['x'], p['y'], p['z']]
    return m


def world_matrix(tid, transforms, cache):
    if tid in cache:
        return cache[tid]
    t = transforms[tid]
    m = trs(t)
    f = t['m_Father']
    if f['m_FileID'] == 0 and f['m_PathID'] in transforms:
        m = world_matrix(f['m_PathID'], transforms, cache) @ m
    cache[tid] = m
    return m


# ---------------------------------------------------------------------------
# 頂点データ
# ---------------------------------------------------------------------------
def vertex_layout(vd):
    """単一ストリームの頂点の stride と、位置・法線・接線の (offset, format, dim) を返す"""
    chans = vd['m_Channels']
    used = [c for c in chans if (c['dimension'] & 0xF) > 0]
    assert all(c['stream'] == 0 for c in used), '複数ストリームの頂点は未対応'
    n = vd['m_VertexCount']
    data = vd['m_DataSize']
    stride = len(data) // n
    assert stride * n == len(data), '頂点データの長さが割り切れない'

    def ch(i):
        c = chans[i]
        dim = c['dimension'] & 0xF
        return (c['offset'], c['format'], dim) if dim else None

    pos = ch(CH_POS)
    assert pos and pos[1] == FMT_FLOAT32 and pos[2] == 3, '位置が float32x3 でない: %s' % (pos,)
    nrm, tan = ch(CH_NORMAL), ch(CH_TANGENT)
    for c in (nrm, tan):
        assert c is None or c[1] in (FMT_FLOAT32, FMT_FLOAT16), '法線・接線の形式が未対応: %s' % (c,)
    return stride, pos, nrm, tan


def read_vec(buf, off, fmt, dim):
    """buf は (頂点数, stride) の uint8。指定チャンネルを float64 の (n, dim) で返す"""
    size = 4 if fmt == FMT_FLOAT32 else 2
    dt = np.float32 if fmt == FMT_FLOAT32 else np.float16
    raw = np.ascontiguousarray(buf[:, off:off + size * dim])
    return raw.view(dt).reshape(-1, dim).astype(np.float64)


def write_vec(buf, off, fmt, dim, v):
    size = 4 if fmt == FMT_FLOAT32 else 2
    dt = np.float32 if fmt == FMT_FLOAT32 else np.float16
    buf[:, off:off + size * dim] = np.ascontiguousarray(v, dtype=dt).view(np.uint8).reshape(len(v), size * dim)


def normalize(v):
    l = np.linalg.norm(v, axis=1, keepdims=True)
    l[l == 0] = 1
    return v / l


# ---------------------------------------------------------------------------
# 1本のシーンバンドルを変換
# ---------------------------------------------------------------------------
def convert_bundle(data, label):
    env = UnityPy.load(data)
    # バンドルにはオブジェクト表ではないファイルも入る（Tiny Room の `.pos` / `.rpc.sse` 等）。
    # それらは objects を持たないので、オブジェクト表（SerializedFile）だけを相手にする
    cabs = {k: v for k, v in env.cabs.items() if isinstance(v, SerializedFile)}

    # 型ごとに、どのファイル（cab）の何番か。path_id は cab をまたいで重なりうるので cab と組で持つ
    by_type = {}
    for ck, cab in cabs.items():
        for pid, o in cab.objects.items():
            by_type.setdefault(o.type.name, []).append((ck, pid, o))

    # 参照の FileID → cab。0 は自分、1.. は externals の順
    def resolve(ck, ref):
        if ref['m_FileID'] == 0:
            return ck, ref['m_PathID']
        ext = cabs[ck].externals[ref['m_FileID'] - 1].path.lower()
        for k in cabs:
            if ext.endswith(k.lower()):
                return k, ref['m_PathID']
        return None, ref['m_PathID']

    renderers = []
    for ck, pid, o in by_type.get('MeshRenderer', []):
        d = o.read_typetree()
        sbi = d.get('m_StaticBatchInfo') or {}
        if sbi.get('subMeshCount', 0) > 0:
            renderers.append((ck, pid, o, d))
    if not renderers:
        say('  %s: 静的バッチなし（そのまま）' % label)
        return None
    say('  %s: 静的バッチの MeshRenderer %d 個' % (label, len(renderers)))

    # GameObject → MeshFilter、Transform
    go_comp = {}
    for ck, pid, o in by_type.get('GameObject', []):
        d = o.read_typetree()
        go_comp[(ck, pid)] = (d['m_Name'], [c['component'] for c in d['m_Component']])
    transforms_by_cab = {}
    for ck, pid, o in by_type.get('Transform', []):
        transforms_by_cab.setdefault(ck, {})[pid] = o.read_typetree()
    mf_by_go = {}
    mf_tree = {}
    for ck, pid, o in by_type.get('MeshFilter', []):
        d = o.read_typetree()
        g = resolve(ck, d['m_GameObject'])
        mf_by_go[g] = (ck, pid)
        mf_tree[(ck, pid)] = (o, d)

    # 結合メッシュ（読み取りは1回。頂点は numpy に展開しておく）
    meshes = {}
    for ck, pid, o in by_type.get('Mesh', []):
        meshes[(ck, pid)] = o
    mesh_cache = {}

    def load_mesh(key):
        if key not in mesh_cache:
            o = meshes[key]
            d = o.read_typetree()
            assert d['m_MeshCompression'] == 0, '圧縮メッシュは未対応'
            # m_StreamData はビルドによって項目ごと無い（Tiny Room）。無ければ頂点はインライン
            assert not (d.get('m_StreamData') or {}).get('path'), '頂点が .resS にあるメッシュは未対応'
            vd = d['m_VertexData']
            stride, pos, nrm, tan = vertex_layout(vd)
            vbuf = np.frombuffer(bytes(vd['m_DataSize']), dtype=np.uint8).reshape(-1, stride)
            ib = bytes(d['m_IndexBuffer'])
            idt = np.uint16 if d['m_IndexFormat'] == 0 else np.uint32
            mesh_cache[key] = dict(o=o, d=d, stride=stride, pos=pos, nrm=nrm, tan=tan,
                                   vbuf=vbuf, ib=np.frombuffer(ib, dtype=idt), idt=idt)
        return mesh_cache[key]

    # 新しい Mesh の path_id は、Mesh のある cab の最大値の続き
    next_id = {}

    def new_path_id(ck):
        if ck not in next_id:
            next_id[ck] = max(cabs[ck].objects.keys()) + 1
        v = next_id[ck]
        next_id[ck] += 1
        return v

    mf_new_mesh = {}       # MeshFilter (ck, pid) → (mesh ck, new pid)
    used_combined = {}     # 結合メッシュごとの、変換後も残る参照の数
    new_objects = []       # (ck, ObjectReader)
    converted = skipped = lightmapped = 0
    wcache = {}

    for rck, rpid, ro, rd in renderers:
        g = resolve(rck, rd['m_GameObject'])
        name = go_comp.get(g, ('?', []))[0]
        mfk = mf_by_go.get(g)
        if mfk is None:
            say('    スキップ: %s（MeshFilter が無い）' % name); skipped += 1; continue
        mo, md = mf_tree[mfk]
        mk = resolve(mfk[0], md['m_Mesh'])
        if mk not in meshes:
            say('    スキップ: %s（メッシュがこのバンドルに無い）' % name); skipped += 1; continue
        root = rd.get('m_StaticBatchRoot', {})
        if root.get('m_PathID', 0) != 0:
            say('    スキップ: %s（バッチルートあり。未対応）' % name); skipped += 1; continue

        # このオブジェクトの Transform
        tk = None
        for c in go_comp[g][1]:
            ck2, pid2 = resolve(g[0], c)
            if pid2 in transforms_by_cab.get(ck2, {}):
                tk = (ck2, pid2); break
        assert tk, 'Transform が見つからない: %s' % name
        W = world_matrix(tk[1], transforms_by_cab[tk[0]], wcache)
        Winv = np.linalg.inv(W)
        L = W[:3, :3]
        Linv = Winv[:3, :3]

        m = load_mesh(mk)
        sbi = rd['m_StaticBatchInfo']
        subs = m['d']['m_SubMeshes'][sbi['firstSubMesh']: sbi['firstSubMesh'] + sbi['subMeshCount']]
        isz = np.dtype(m['idt']).itemsize

        # 使う頂点を集めて詰め直す
        tris = []
        for s in subs:
            assert s['topology'] == 0, '三角形以外のトポロジは未対応'
            a = s['firstByte'] // isz
            tris.append(m['ib'][a:a + s['indexCount']].astype(np.int64) + s['baseVertex'])
        used = np.unique(np.concatenate(tris)) if tris else np.zeros(0, np.int64)
        remap = {int(v): i for i, v in enumerate(used)}
        vb = m['vbuf'][used].copy()

        # 位置・法線・接線を元の位置基準へ
        po, pf, pdim = m['pos']
        p = read_vec(vb, po, pf, pdim)
        p = (Winv @ np.c_[p, np.ones(len(p))].T).T[:, :3]
        write_vec(vb, po, pf, pdim, p)
        if m['nrm']:
            no_, nf, ndim = m['nrm']
            n = read_vec(vb, no_, nf, ndim)
            n3 = normalize((L.T @ n[:, :3].T).T)       # 焼き込みは n_w ∝ (L^-1)^T n_l なので n_l ∝ L^T n_w
            n[:, :3] = n3
            write_vec(vb, no_, nf, ndim, n)
        if m['tan']:
            to, tf, tdim = m['tan']
            t = read_vec(vb, to, tf, tdim)
            t[:, :3] = normalize((Linv @ t[:, :3].T).T)
            write_vec(vb, to, tf, tdim, t)

        # 区画と索引
        new_subs, ib_parts, byte = [], [], 0
        for s, tri in zip(subs, tris):
            loc = np.array([remap[int(v)] for v in tri], dtype=m['idt'])
            vs = np.unique(loc)
            sp = p[vs] if len(vs) else np.zeros((1, 3))
            lo, hi = sp.min(axis=0), sp.max(axis=0)
            ns = dict(s)
            ns.update(firstByte=byte, indexCount=len(loc), baseVertex=0,
                      firstVertex=int(vs.min()) if len(vs) else 0,
                      vertexCount=int(vs.max() - vs.min() + 1) if len(vs) else 0,
                      localAABB={'m_Center': dict(zip('xyz', map(float, (lo + hi) / 2))),
                                 'm_Extent': dict(zip('xyz', map(float, (hi - lo) / 2)))})
            new_subs.append(ns)
            ib_parts.append(loc.tobytes())
            byte += len(loc) * isz
            if byte % 4:                     # Unity は区画の先頭を4バイト境界に揃える
                pad = 4 - byte % 4
                ib_parts.append(b'\0' * pad); byte += pad
        lo, hi = (p.min(axis=0), p.max(axis=0)) if len(p) else (np.zeros(3), np.zeros(3))

        nd = copy.deepcopy(m['d'])
        nd['m_Name'] = '%s (unbatched)' % name
        nd['m_SubMeshes'] = new_subs
        nd['m_IndexBuffer'] = list(b''.join(ib_parts))
        nd['m_VertexData']['m_VertexCount'] = len(used)
        nd['m_VertexData']['m_DataSize'] = vb.tobytes()
        nd['m_LocalAABB'] = {'m_Center': dict(zip('xyz', map(float, (lo + hi) / 2))),
                             'm_Extent': dict(zip('xyz', map(float, (hi - lo) / 2)))}

        nck = mk[0]
        npid = new_path_id(nck)
        # copy.copy は ObjectReader の __getattr__（無い属性で None を返す）に引っかかって落ちるので、
        # 属性を手で写す。reader 等は元の Mesh と共有でよい（data を入れると reader は読まれない）
        src = m['o']
        no = object.__new__(type(src))
        no.__dict__.update(src.__dict__)
        no.path_id = npid
        no.data = b''
        no.save_typetree(nd)
        new_objects.append((nck, no))
        mf_new_mesh[mfk] = (nck, npid)

        # 描画側: 静的バッチから外す
        rd['m_StaticBatchInfo'] = {'firstSubMesh': 0, 'subMeshCount': 0}
        # **ライトマップの位置は、結合のときに UV へ焼き込まれている。**
        # 結合メッシュの UV1 は各オブジェクトの「offset〜offset+scale」の範囲に収まっている（Tiny Room で実測）。
        # 描画側の m_LightmapTilingOffset を残すと二重に掛かり、ライトマップの別の場所を読んで
        # 陰影がまだらになる（テーブルがツートンになった）。単位に戻す
        if rd.get('m_LightmapIndex', 0xFFFF) != 0xFFFF:
            rd['m_LightmapTilingOffset'] = {'x': 1.0, 'y': 1.0, 'z': 0.0, 'w': 0.0}
            lightmapped += 1
        ro.save_typetree(rd)
        converted += 1

    # MeshFilter を新しい Mesh へ（MeshFilter ごとに1回だけ save）
    for mfk, (nck, npid) in mf_new_mesh.items():
        mo, md = mf_tree[mfk]
        fid = 0 if nck == mfk[0] else None
        if fid is None:
            # 別の cab にある Mesh を指す。元の参照の FileID をそのまま使う（同じ cab に新 Mesh を置いたので）
            fid = md['m_Mesh']['m_FileID']
        md['m_Mesh'] = {'m_FileID': fid, 'm_PathID': npid}
        mo.save_typetree(md)

    # 新しい Mesh を足し、オブジェクト表を path_id 順に並べ直す
    for nck, no in new_objects:
        cabs[nck].objects[no.path_id] = no
    for ck in {c for c, _ in new_objects}:
        objs = cabs[ck].objects
        cabs[ck].objects = dict(sorted(objs.items()))

    # まだ結合メッシュを指しているもの（変換しなかった MeshFilter、MeshCollider 等）を数え、
    # 誰も指さなくなった結合メッシュを消す
    still = set()
    for ck, pid, o in by_type.get('MeshFilter', []):
        if (ck, pid) in mf_new_mesh:
            continue
        r = resolve(ck, mf_tree[(ck, pid)][1]['m_Mesh'])
        still.add(r)
    for ck, pid, o in by_type.get('MeshCollider', []):
        r = resolve(ck, o.read_typetree()['m_Mesh'])
        still.add(r)
    dropped = 0
    for key in mesh_cache:
        if key not in still:
            del cabs[key[0]].objects[key[1]]
            dropped += 1

    say('  変換 %d / スキップ %d / 新しい Mesh %d / 消した結合メッシュ %d（残した %d）/ ライトマップの位置を単位に戻した %d'
        % (converted, skipped, len(new_objects), dropped, len(mesh_cache) - dropped, lightmapped))
    return env.file.save(packer=PACKER)


def main():
    src, out = sys.argv[1], sys.argv[2]
    only = set(sys.argv[3:])
    zin = zipfile.ZipFile(src)
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_STORED, allowZip64=True) as zout:
        for info in zin.infolist():
            data = zin.read(info)
            n = info.filename
            if n.endswith('.unity3d') and (not only or n in only) and data[:7] == b'UnityFS':
                try:
                    env = UnityPy.load(data)
                    is_scene = any(k.lower().startswith('buildplayer-') for k in env.cabs)
                except Exception:
                    is_scene = False
                if is_scene:
                    say('シーン: %s' % n)
                    new = convert_bundle(data, n)
                    if new is not None:
                        data = new
            zout.writestr(info, data)
    say('出力: %s' % out)


if __name__ == '__main__':
    main()
