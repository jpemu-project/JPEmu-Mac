"""画面写真用の試験フォルダを作る： demo.py <出力フォルダ> <DATのフォルダ>
機種を10個と、中身が数バイトの作り物のファイルを置く（ゲームのデータは使わない）。DAT は、名前だけを元の DAT から借りる"""
import sys,os,json,zlib,re
out,dats=os.path.abspath(sys.argv[1]),sys.argv[2]
SYS=[('ファミコン','JP_Family Computer','nes','ファミリーコンピュータ'),('スーパーファミコン','JP_Super Famicom','sfc',''),('ゲームボーイアドバンス','JP_Game Boy Advance','gba',''),
('NINTENDO64','JP_Nintendo 64','z64',''),('プレイステーション','JP_PlayStation','chd',''),('メガドライブ','JP_Mega Drive','md',''),('セガサターン','JP_Sega Saturn','chd',''),
('ニンテンドーDS','JP_Nintendo DS','nds',''),('PCエンジン','JP_PC Engine','pce',''),('ワンダースワン','JP_WonderSwan','ws','')]
systems=[]; ratings={}
for n,(name,dat,ext,_) in enumerate(SYS):
    t=open(f'{dats}/{dat}.xml',encoding='utf-8').read()
    games=re.findall(r'<game>.*?</game>',t,re.S)
    games.sort(key=lambda g:re.search(r'<title>(.*?)</title>',g)[1]); games=[g for g in games if g.count('romCRC')==2][:400:4][:25]
    d=f'{out}/roms/{n}'; os.makedirs(d,exist_ok=True); body=[]
    for i,g in enumerate(games):
        title=re.search(r'<title>(.*?)</title>',g)[1]; data=f'demo {n} {title}'.encode()*20; crc=f'{zlib.crc32(data):08X}'
        g=re.sub(r'(<romCRC[^>]*>)[0-9A-Fa-f]+',r'\g<1>'+crc,g); g=re.sub(r'<romSize>\d+',f'<romSize>{len(data)}',g); body.append(g)
        if i%8==3: continue
        f=re.sub(r'[\\/:*?"<>|]','',title.replace('&amp;','&'))
        if i==6: open(f'{d}/{f[:4]} copy.{ext}','wb').write(data)
        open(f'{d}/{f}{"." if i==9 else ""}.{ext}','wb').write(data); ratings[crc]=(3,1,2,0,3)[i%5]
    a=t.index('<game>'); b=t.rindex('</game>')+7
    p=f'{out}/dat{n}.xml'; open(p,'w',encoding='utf-8').write(t[:a]+'\n'.join(body)+t[b:])
    systems.append(dict(Id=f's{n}',Name=name,Preset=name,IconKind='cart',AutoIcon=True,RomFolders=[d],Extensions=['.'+ext],DatPath=p,LaunchMode='Core',CoreName='',HeaderMode='None',Play={}))
os.makedirs(out+'/data',exist_ok=True)
json.dump(dict(Language='ja',Theme='Light',UiScale=1,FontSize=14,ShowFlags=False,WindowWidth=1720,WindowHeight=923,WindowLeft=-6000,WindowTop=100,FirstRunDone=True,LastSystemId='s0',Systems=systems),open(out+'/data/settings.json','w',encoding='utf-8'),ensure_ascii=False,indent=1)
json.dump({k:v for k,v in ratings.items() if v},open(out+'/data/ratings.json','w'))
