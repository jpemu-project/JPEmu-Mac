"""nuget.org の公式配布先から nupkg を分割して取り、downloads/nuget に置く（途中から再開できる）"""
import sys, os, json, urllib.request, concurrent.futures as cf, zipfile, time
base='https://api.nuget.org/v3-flatcontainer/'
out=sys.argv[1]; CH=512*1024
def req(url,h={}):
    for i in range(12):
        try:
            with urllib.request.urlopen(urllib.request.Request(url,headers=h),timeout=60) as r: return r.read(), r.headers
        except Exception as e:
            if getattr(e,'code',0)==404: raise
            time.sleep(1+i)
    raise SystemExit('failed '+url)
def size(url):
    for i in range(12):
        try:
            with urllib.request.urlopen(urllib.request.Request(url,method='HEAD'),timeout=60) as r: return int(r.headers['Content-Length'])
        except Exception as e:
            if getattr(e,'code',0)==404: raise
            time.sleep(1+i)
pk=[p.split('/') for p in sys.argv[2:]]
with cf.ThreadPoolExecutor(10) as ex:
    jobs=[]
    todo=[]
    for n,v in pk:
        f=f'{out}/{n}.{v}.nupkg'
        if not os.path.exists(f): todo.append((n,v,f))
    sizes=list(ex.map(lambda t:size(f'{base}{t[0]}/{t[1]}/{t[0]}.{t[1]}.nupkg'),todo))
    for (n,v,f),s in zip(todo,sizes):
        print(n,v,s,flush=True)
        def part(i,n=n,v=v,f=f,s=s):
            p=f'{f}.{i}'; a=i*CH; b=min(s,a+CH)
            if os.path.exists(p) and os.path.getsize(p)==b-a: return
            d,_=req(f'{base}{n}/{v}/{n}.{v}.nupkg',{'Range':f'bytes={a}-{b-1}'})
            assert len(d)==b-a; open(p,'wb').write(d)
        jobs.append((f,s,[ex.submit(part,i) for i in range((s+CH-1)//CH)]))
    for f,s,fs in jobs:
        for x in fs: x.result()
        with open(f+'.tmp','wb') as o:
            for i in range(len(fs)): o.write(open(f'{f}.{i}','rb').read())
        assert zipfile.ZipFile(f+'.tmp').testzip() is None
        os.replace(f+'.tmp',f)
        for i in range(len(fs)): os.remove(f'{f}.{i}')
        print('ok',os.path.basename(f),time.strftime('%X'),flush=True)
