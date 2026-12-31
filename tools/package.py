"""Mac 用のリリース版を作る（Windows 上でも動く）。
使い方: python tools/package.py   → dist/JPEmuRenamer-<版>-mac-arm64.zip
  1. dotnet publish  2. .app を組み立てる  3. rcodesign でその場限りの署名（ad-hoc）  4. zip（実行の印つき）
"""
import os,re,shutil,struct,subprocess,sys,zipfile,plistlib,glob,time,io
from PIL import Image
ROOT=os.path.dirname(os.path.dirname(os.path.abspath(__file__))); os.chdir(ROOT)
VER=re.search(r'<Version>([^<]+)',open('src/JPEmuMac.csproj',encoding='utf-8').read())[1]
NAME='JPEmu Renamer.app'; EXE='JPEmuRenamer'; HOST='8.0.34'
RCS=glob.glob('downloads/rcodesign/*/rcodesign.exe')[0]
KEY=b'c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2'
LANGS=['ja','en','zh-Hans','zh-Hant','ko','fr','it','es','pt-BR','ru','de','pl','tr','id','vi','th']

def thin(data):
    """両方の CPU 用が入った部品から、Apple シリコン用だけを取り出す"""
    if data[:4]!=b'\xca\xfe\xba\xbe': return data
    n=struct.unpack('>I',data[4:8])[0]
    for i in range(n):
        cpu,_,off,size,_=struct.unpack('>5I',data[8+20*i:28+20*i])
        if cpu==0x0100000C: return data[off:off+size]
    raise SystemExit('arm64 が入っていない')

def icon(path):
    im=Image.open('src/Assets/app.ico'); im.size=max(im.info['sizes']); im=im.convert('RGBA')
    big=im.resize((824,824),Image.LANCZOS); c=Image.new('RGBA',(1024,1024)); c.paste(big,(100,100))  # Mac のアイコンの余白
    parts=b''
    for tag,s in (('icp4',16),('icp5',32),('ic07',128),('ic08',256),('ic09',512),('ic10',1024),('ic11',32),('ic12',64),('ic13',256),('ic14',512)):
        b=io.BytesIO(); c.resize((s,s),Image.LANCZOS).save(b,'PNG'); parts+=tag.encode()+struct.pack('>I',len(b.getvalue())+8)+b.getvalue()
    open(path,'wb').write(b'icns'+struct.pack('>I',len(parts)+8)+parts)

env=dict(os.environ,AVALONIA_TELEMETRY_OPTOUT='1',DOTNET_CLI_TELEMETRY_OPTOUT='1')
OUT='work/release-'+time.strftime('%Y%m%d-%H%M%S'); PUB=OUT+'/publish'; APP=f'{OUT}/{NAME}'; C=APP+'/Contents'; RES=C+'/Resources'
r=subprocess.run(['dotnet','publish','src/JPEmuMac.csproj','-c','Release','-r','osx-arm64','--self-contained','-o',PUB],env=env,capture_output=True)
if r.returncode: sys.exit(r.stdout.decode('utf-8','replace')[-3000:])
os.makedirs(C+'/MacOS'); os.makedirs(RES+'/app')
for f in os.listdir(PUB):
    if f in ('JPEmuMac','createdump') or f.endswith('.pdb'): continue
    d=open(f'{PUB}/{f}','rb').read()
    open(f'{RES}/app/{f}','wb').write(thin(d) if f.endswith('.dylib') else d)
# 起動ファイル：中に本体の場所を書き込む
with zipfile.ZipFile(f'downloads/nuget/microsoft.netcore.app.host.osx-arm64.{HOST}.nupkg') as z: host=z.read('runtimes/osx-arm64/native/apphost')
assert host.count(KEY)==1; to=b'../Resources/app/JPEmuMac.dll'
open(f'{C}/MacOS/{EXE}','wb').write(host.replace(KEY,to+b'\0'*(len(KEY)-len(to))))
icon(RES+'/AppIcon.icns')
os.makedirs(RES+'/licenses'); shutil.copy('LICENSE',RES+'/licenses/LICENSE.txt'); shutil.copy('THIRD-PARTY.md',RES+'/licenses/')
for f in glob.glob('src/Assets/Fonts/OFL-*.txt'): shutil.copy(f,RES+'/licenses/')
with zipfile.ZipFile(f'downloads/nuget/microsoft.netcore.app.runtime.osx-arm64.{HOST}.nupkg') as z:
    for n in z.namelist():
        if n.upper() in ('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT'): open(f'{RES}/licenses/dotnet-{n}','wb').write(z.read(n))
for l in LANGS: os.makedirs(f'{RES}/{l}.lproj'); open(f'{RES}/{l}.lproj/InfoPlist.strings','w',encoding='utf-8').write('CFBundleDisplayName = "JPEmu Renamer";\n')
plist=dict(CFBundleName='JPEmu Renamer',CFBundleDisplayName='JPEmu Renamer',CFBundleIdentifier='io.github.jpemu-project.renamer',
  CFBundleExecutable=EXE,CFBundlePackageType='APPL',CFBundleInfoDictionaryVersion='6.0',CFBundleShortVersionString=VER,CFBundleVersion=VER,
  CFBundleIconFile='AppIcon',CFBundleDevelopmentRegion='en',CFBundleLocalizations=LANGS,CFBundleSupportedPlatforms=['MacOSX'],
  LSMinimumSystemVersion='12.0',LSApplicationCategoryType='public.app-category.games',LSArchitecturePriority=['arm64'],
  NSHighResolutionCapable=True,NSPrincipalClass='NSApplication',NSHumanReadableCopyright='JPEmu Renamer contributors / GPL-3.0-or-later',
  NSBluetoothAlwaysUsageDescription='ゲームコントローラーをつなぐために使います。 / Used to connect game controllers.')
plistlib.dump(plist,open(C+'/Info.plist','wb')); open(C+'/PkgInfo','wb').write(b'APPL????')

def sign(p,*a):
    r=subprocess.run([RCS,'sign',*a,p],capture_output=True)
    if r.returncode: sys.exit(p+'\n'+r.stderr.decode('utf-8','replace')[-2000:])
for f in sorted(glob.glob(RES+'/app/*.dylib')): sign(f,'--binary-identifier',os.path.basename(f)[:-6])
sign(APP)
os.makedirs('dist',exist_ok=True); zp=f'dist/JPEmuRenamer-{VER}-mac-arm64.zip'
with zipfile.ZipFile(zp,'w',zipfile.ZIP_DEFLATED,compresslevel=9) as z:
    for d,ds,fs in os.walk(APP):
        ds.sort(); rel=os.path.relpath(d,OUT).replace('\\','/')
        i=zipfile.ZipInfo(rel+'/',time.localtime()[:6]); i.create_system=3; i.external_attr=(0o40755<<16)|0x10; z.writestr(i,b'')
        for f in sorted(fs):
            p=f'{d}/{f}'; b=open(p,'rb').read(); i=zipfile.ZipInfo(f'{rel}/{f}',time.localtime()[:6]); i.create_system=3; i.compress_type=zipfile.ZIP_DEFLATED
            i.external_attr=(0o100755 if b[:4]==b'\xcf\xfa\xed\xfe' else 0o100644)<<16; z.writestr(i,b,compresslevel=9)
print(APP); print(zp,round(os.path.getsize(zp)/1e6,1),'MB')
