import sys,zipfile,re,glob,os
for f in sys.argv[1:]:
    z=zipfile.ZipFile(f); n=[x for x in z.namelist() if x.lower().endswith('.nuspec') and '/' not in x][0]
    t=z.read(n).decode('utf-8-sig'); g=re.findall(r'<group targetFramework="([^"]+)"\s*>(.*?)</group>',t,re.S)
    print(os.path.basename(f)); 
    for a,b in g:
        if a in('net8.0','.NETStandard2.0','net6.0'): print('  ',a,re.findall(r'id="([^"]+)" version="([^"]+)"',b))
