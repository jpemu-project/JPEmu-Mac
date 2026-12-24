"""出来上がった zip を点検する：署名の印（全ファイルのハッシュ）・実行の印・個人の情報・余計なもの"""
import getpass,zipfile,hashlib,plistlib,struct,sys,re,glob,subprocess,os,tempfile
z=zipfile.ZipFile(sys.argv[1]); N='JPEmu Renamer.app/Contents/'; f={n:z.read(n) for n in z.namelist() if not n.endswith('/')}; bad=[]
res=plistlib.loads(f[N+'_CodeSignature/CodeResources'])['files2']
for n,b in f.items():
    k=n[len(N):]
    if k in('_CodeSignature/CodeResources','Info.plist','PkgInfo','MacOS/JPEmuRenamer'): continue
    e=res.get(k)
    if e is None: bad.append('封印に無い '+k); continue
    if 'hash2' in e and e['hash2']!=hashlib.sha256(b).digest(): bad.append('ハッシュ違い '+k)
    if 'hash2' not in e and 'cdhash' not in e: bad.append(f'形が不明 {k} {e}')
for k in res:
    if N+k not in f: bad.append('ファイルが無い '+k)
def codedir(b):
    ncmd=struct.unpack_from('<I',b,16)[0]; o=32; out=[]
    for _ in range(ncmd):
        c,s=struct.unpack_from('<II',b,o)
        if c==0x1d:
            so,ss=struct.unpack_from('<II',b,o+8); cnt=struct.unpack_from('>I',b,so+8)[0]
            for i in range(cnt):
                t,off=struct.unpack_from('>II',b,so+12+8*i); q=so+off
                if struct.unpack_from('>I',b,q)[0]!=0xfade0c02: continue
                _,L,v,fl,ho,io,ns,nc,lim=struct.unpack_from('>9I',b,q); hs,ht,_,pg=struct.unpack_from('>4B',b,q+36)
                h={1:hashlib.sha1,2:hashlib.sha256}[ht]; P=1<<pg; ok=nc==-(-lim//P) and lim==so
                for p in range(nc): ok&=h(b[p*P:min(lim,(p+1)*P)]).digest()[:hs]==b[q+ho+p*hs:q+ho+(p+1)*hs]
                sl={k:b[q+ho-k*hs:q+ho-(k-1)*hs] for k in range(1,ns+1)}
                out.append((b[q+io:b.index(b'\0',q+io)].decode(),fl,ok,h,hs,sl))
        o+=s
    return out
machs=0
# 入っていてはいけない言葉。このパソコンの利用者名と、手元だけの一覧（downloads/private-words.txt、1行に1つ）
ME=getpass.getuser(); WORDS=[f'{ME}\\'.encode(),f'Users\\{ME}'.encode(),f'Users/{ME}'.encode(),b'JPEMU_DEV\0',b'\\Desktop\\']
PW=os.path.join(os.path.dirname(os.path.abspath(__file__)),'../downloads/private-words.txt')
if os.path.exists(PW): WORDS+=[l.strip().encode() for l in open(PW,encoding='utf-8') if l.strip()]
else: print('注意: downloads/private-words.txt が無いので、利用者名だけを調べる')
for n,b in f.items():
    if b[:4] in(b'\xca\xfe\xba\xbe',): bad.append('両用のまま '+n)
    if b[:4]==b'\xcf\xfa\xed\xfe':
        machs+=1; cd=codedir(b); mode=z.getinfo(n).external_attr>>16
        if not cd or not all(c[2] for c in cd): bad.append('署名が合わない '+n)
        if any(not c[1]&2 or c[1]&0x10000 for c in cd): bad.append(f'署名の種類 {n} {[hex(c[1]) for c in cd]}')
        if mode!=0o100755: bad.append('実行の印 '+n)
        if n.endswith('MacOS/JPEmuRenamer'):
            for c in cd:
                print('起動ファイル:',c[0],hex(c[1]),'Info.plist',c[5][1]==c[3](f[N+'Info.plist']).digest()[:c[4]],'CodeResources',c[5][3]==c[3](f[N+'_CodeSignature/CodeResources']).digest()[:c[4]])
            assert b.count(b'../Resources/app/JPEmuMac.dll\0')==1
    for w in WORDS:
        for v in (w,w.decode().encode('utf-16le')):
            if v.lower() in b.lower(): bad.append(f'含まれている {w} : {n}')
    if re.search(r'libretro\.(dylib|dll)$|\.(sfc|nes|z64|n64|gb|pce|srm)$|bios',n,re.I): bad.append('余計なもの '+n)
print('ファイル',len(f),'Mach-O',machs,'封印',len(res)); print('問題:',bad or 'なし'); sys.exit(bool(bad))
