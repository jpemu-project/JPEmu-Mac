# 同じ手順をくり返して、止まったら createdump で中身を取り、各スレッドの居場所を表示する
import subprocess,os,sys,time,struct,glob
S=os.environ.get('JPEMU_SCRATCH') or os.path.abspath(os.path.join(os.path.dirname(__file__),'../../work/dev'))
exe=os.path.join(os.path.dirname(os.path.abspath(__file__)),'../../src/bin/Debug/net8.0/win-x64/JPEmuMac.exe')
cd='C:/Program Files/dotnet/shared/Microsoft.NETCore.App/8.0.34/createdump.exe'
def dump(pid,f):
    import ctypes as C, msvcrt
    k=C.windll.kernel32; k.OpenProcess.restype=C.c_void_p
    h=k.OpenProcess(0x1FFFFF,0,pid)
    with open(f,'wb') as o:
        C.windll.dbghelp.MiniDumpWriteDump(C.c_void_p(h),pid,C.c_void_p(msvcrt.get_osfhandle(o.fileno())),0x1000,None,None,None)
def parse(p):
    d=open(p,'rb').read(); n,rva=struct.unpack_from('<II',d,8); st={}
    for i in range(n):
        t,sz,r=struct.unpack_from('<III',d,rva+12*i); st[t]=(sz,r)
    mods=[]; r=st[4][1]; c=struct.unpack_from('<I',d,r)[0]
    for i in range(c):
        b,sz,_,_,nm=struct.unpack_from('<QIIII',d,r+4+108*i); l=struct.unpack_from('<I',d,nm)[0]
        mods.append((b,b+sz,d[nm+4:nm+4+l].decode('utf-16le').split('\\')[-1]))
    mem=[]
    if 9 in st:
        r=st[9][1]; c,base=struct.unpack_from('<QQ',d,r)
        for i in range(c):
            a,s=struct.unpack_from('<QQ',d,r+16+16*i); mem.append((a,s,base)); base+=s
    if 5 in st:
        r=st[5][1]; c=struct.unpack_from('<I',d,r)[0]
        for i in range(c):
            a,s,o=struct.unpack_from('<QII',d,r+4+16*i); mem.append((a,s,o))
    def who(x):
        for a,b,nm in mods:
            if a<=x<b: return f'{nm}+{x-a:x}'
    r=st[3][1]; c=struct.unpack_from('<I',d,r)[0]
    for i in range(c):
        tid,_,_,_,teb,sa,ssz,srva,csz,crva=struct.unpack_from('<IIIIQQIIII',d,r+4+48*i)
        rsp=struct.unpack_from('<Q',d,crva+0x98)[0]; rip=struct.unpack_from('<Q',d,crva+0xF8)[0]
        out=[]
        for a,s,o in mem:
            if a<=rsp<a+s:
                blk=d[o+rsp-a:o+min(s,rsp-a+12000)]
                for k in range(0,len(blk)-7,8):
                    w=who(struct.unpack_from('<Q',blk,k)[0])
                    if w and not w.startswith(('JPEmuMac.exe',)): out.append(w)
                break
        if any('libretro' in o for o in out) or 'libretro' in (who(rip) or '') : print('THREAD',tid,'rip',who(rip) or hex(rip),'\n   ',' '.join(out[:45]))
if __name__=='__main__':
    if len(sys.argv)>1 and sys.argv[1].endswith('.dmp'): parse(sys.argv[1]); sys.exit()
    ps=[]; script=sys.argv[1]; t0=time.time()
    for h in sys.argv[2:]:
        e=dict(os.environ,JPEMU_HOME=f'{S}/{h}',JPEMU_DEV=script,JPEMU_DEV_OUT=f'{S}/hang{h}'); ps.append((h,subprocess.Popen([exe],env=e,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)))
    hung=[]
    while time.time()-t0<55 and any(p.poll() is None for _,p in ps):
        time.sleep(.5)
        for h,p in ps:
            if p.poll() is not None or h in hung: continue
            L=open(f'{S}/{h}/data/log.txt',encoding='utf-8').read().split('dev: close')
            if len(L)>1 and 'core stopped' not in L[-1]:
                now=time.localtime(); s=L[-2].strip().split('\n')[-1][:8]; sec=lambda x:sum(int(v)*m for v,m in zip(x.split(':'),(3600,60,1)))
                if now.tm_hour*3600+now.tm_min*60+now.tm_sec-sec(s)>4:
                    hung.append(h); f=f'{S}/{h}.dmp'; print(h,'HUNG',flush=True)
                    dump(p.pid,f); parse(f)
    for h,p in ps:
        if p.poll() is None: p.kill()
        print(h,p.returncode)
