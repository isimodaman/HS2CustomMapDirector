# -*- coding: utf-8 -*-
"""
unbatch_map.py の変換結果を検査する。

    python verify_unbatch.py <変換後.zipmod> <元.zipmod> <シーンバンドルのパス> [抜き取り数]

見るもの: シーン以外のエントリが同一 / 静的バッチが残っていない / 全 Mesh が読める /
変換後の頂点をワールドへ戻すと元と一致（位置・法線）/ 位置・法線・接線以外のバイトが同一 /
ライトマップの位置が UV1 に焼き込み済みで、描画側が (1,1,0,0) に戻っている。
ライトマップの範囲は scale が負のこともある（Unity が縮退した区画を反転で記録する。
[MFD]Cyberpunk Interiors_01 で9区画）ので、offset と offset+scale の小さいほう〜大きいほうで見る。
"""
import os,sys,zipfile,UnityPy,numpy as np,random
from UnityPy.files import SerializedFile
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
import unbatch_map as U
newp,oldp,P=sys.argv[1],sys.argv[2],sys.argv[3]; nsample=int(sys.argv[4]) if len(sys.argv)>4 else 0
zo=zipfile.ZipFile(oldp); zn=zipfile.ZipFile(newp)
print('entry names same',[i.filename for i in zo.infolist()]==[i.filename for i in zn.infolist()])
for i in zo.infolist():
    if i.filename!=P: print('  same' if zo.read(i)==zn.read(i.filename) else '  DIFF', i.filename)
new=UnityPy.load(zn.read(P)); old=UnityPy.load(zo.read(P))
def sfs(env): return {k:c for k,c in env.cabs.items() if isinstance(c,SerializedFile)}
print('nonSF old',[k for k,c in old.cabs.items() if not isinstance(c,SerializedFile)],'new',[k for k,c in new.cabs.items() if not isinstance(c,SerializedFile)])
scene=[k for k in sfs(old) if not k.endswith('sharedassets')][0]
def idx(env):
    t={}
    for ck,c in sfs(env).items():
        for pid,o in c.objects.items(): t[(ck,pid)]=o
    return t
N,O=idx(new),idx(old)
tr={pid:o.read_typetree() for (ck,pid),o in N.items() if o.type.name=='Transform' and ck==scene}
gos={pid:o.read_typetree() for (ck,pid),o in N.items() if o.type.name=='GameObject' and ck==scene}
def mfmap(I): return {o.read_typetree()['m_GameObject']['m_PathID']:o.read_typetree()['m_Mesh'] for (ck,pid),o in I.items() if o.type.name=='MeshFilter' and ck==scene}
mfn,mfo=mfmap(N),mfmap(O)
ro={o.read_typetree()['m_GameObject']['m_PathID']:o.read_typetree() for (ck,pid),o in O.items() if o.type.name=='MeshRenderer' and ck==scene}
rn={o.read_typetree()['m_GameObject']['m_PathID']:o.read_typetree() for (ck,pid),o in N.items() if o.type.name=='MeshRenderer' and ck==scene}
print('static left',sum(1 for r in rn.values() if r['m_StaticBatchInfo']['subMeshCount']>0))
nbad=0
for (ck,pid),o in N.items():
    if o.type.name=='Mesh':
        try: o.read_typetree()
        except Exception: nbad+=1
print('mesh parse errors',nbad)
def mesh(I,ref): return I.get((scene,ref['m_PathID'])) if ref['m_FileID']==0 else None
gids=[g for g,r in ro.items() if r['m_StaticBatchInfo']['subMeshCount']>0]
if nsample and len(gids)>nsample: random.seed(1); gids=random.sample(gids,nsample)
oc={}
def odata(k):
    if k not in oc:
        d=O[k].read_typetree(); vd=d['m_VertexData']; lay=U.vertex_layout(vd)
        oc[k]=(d,lay,np.frombuffer(bytes(vd['m_DataSize']),np.uint8).reshape(-1,lay[0]))
    return oc[k]
errs=[];nerr=[];other=0;lmn=0;lmout=0;stbad=0
for g in gids:
    r=ro[g]; sbi=r['m_StaticBatchInfo']
    tid=[c['component']['m_PathID'] for c in gos[g]['m_Component'] if c['component']['m_PathID'] in tr][0]
    W=U.world_matrix(tid,tr,{})
    od,(so,po,no_,to),vbo=odata((scene,mfo[g]['m_PathID']))
    nd=mesh(N,mfn[g]).read_typetree(); vdn=nd['m_VertexData']; sn,pn,nn,tn_=U.vertex_layout(vdn)
    vbn=np.frombuffer(bytes(vdn['m_DataSize']),np.uint8).reshape(-1,sn)
    Po=U.read_vec(vbo,*po); Pn=U.read_vec(vbn,*pn)
    isz=2 if od['m_IndexFormat']==0 else 4; dt=np.uint16 if isz==2 else np.uint32
    oib=np.frombuffer(bytes(od['m_IndexBuffer']),dt); nib=np.frombuffer(bytes(nd['m_IndexBuffer']),dt)
    ch5=od['m_VertexData']['m_Channels'][5]
    keep=np.ones(so,bool)
    for c in (po,no_,to):
        if c: keep[c[0]:c[0]+(4 if c[1]==0 else 2)*c[2]]=False
    for s_o,s_n in zip(od['m_SubMeshes'][sbi['firstSubMesh']:sbi['firstSubMesh']+sbi['subMeshCount']], nd['m_SubMeshes']):
        a=s_o['firstByte']//isz; ti=oib[a:a+s_o['indexCount']].astype(int)+s_o['baseVertex']
        b=s_n['firstByte']//isz; tt=nib[b:b+s_n['indexCount']].astype(int)
        pw=(W@np.c_[Pn[tt],np.ones(len(tt))].T).T[:,:3]; errs.append(np.abs(pw-Po[ti]).max())
        if no_:
            On=U.read_vec(vbo,*no_); Nn=U.read_vec(vbn,*nn)
            nw=U.normalize((np.linalg.inv(W[:3,:3]).T@Nn[tt][:,:3].T).T); nerr.append(np.abs(nw-On[ti][:,:3]).max())
        other+=int((vbn[tt][:,keep]!=vbo[ti][:,keep]).sum())
        if r['m_LightmapIndex']!=65535 and ch5['dimension']&0xF:
            lmn+=1; st=r['m_LightmapTilingOffset']; uv=U.read_vec(vbo,ch5['offset'],ch5['format'],ch5['dimension']&0xF)[ti]; e=1e-3
            x0,x1=sorted((st['z'],st['z']+st['x'])); y0,y1=sorted((st['w'],st['w']+st['y']))
            if not (uv[:,0].min()>=x0-e and uv[:,0].max()<=x1+e and uv[:,1].min()>=y0-e and uv[:,1].max()<=y1+e): lmout+=1
    assert rn[g]['m_LightmapIndex']==r['m_LightmapIndex']
    if r['m_LightmapIndex']!=65535 and rn[g]['m_LightmapTilingOffset']!={'x':1.0,'y':1.0,'z':0.0,'w':0.0}: stbad+=1
print('checked renderers',len(gids),'submeshes',len(errs),'pos max err',max(errs),'normal max err',max(nerr) if nerr else None,'other-byte diffs',other)
print('lightmapped submeshes',lmn,'UV1 outside offset range',lmout,'renderer ST not reset',stbad)
