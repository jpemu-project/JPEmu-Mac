"""Windows版の Colors.*.xaml を Avalonia 用（.axaml）に直す（src/Ui で実行）"""
import re,glob,os
def pt(m):
    v=[float(x) for x in m.group(2).split(',')]
    return m.group(1)+'="'+','.join(f'{x*100:g}%' for x in v)+'"'
for f in glob.glob('Colors.*.xaml'):
    s=open(f,encoding='utf-8-sig').read()
    s=s.replace('http://schemas.microsoft.com/winfx/2006/xaml/presentation','https://github.com/avaloniaui')
    s=re.sub(r'\s+xmlns:sys="[^"]*"','',s).replace('sys:Double','x:Double').replace('sys:String','x:String')
    s=re.sub(r'\b(StartPoint|EndPoint|Center|GradientOrigin)="([\d.,-]+)"',pt,s)
    s=re.sub(r'\b(RadiusX|RadiusY)="([\d.]+)"',lambda m:f'{m.group(1)}="{float(m.group(2))*100:g}%"',s)
    s=s.replace('DropShadowEffect ','DropShadowDirectionEffect ')
    s=re.sub(r'\s*<x:Null x:Key="[^"]*" />','',s)
    s=s.replace('clr-namespace:JPEmuRenamer.Ui','using:JPEmuRenamer.Ui').replace('pack://application:,,,/JPEmuRenamer;component/','pack://application:,,,/')
    s=re.sub(r'<ui:SkinSlice.Emblem><BitmapImage UriSource="pack://application:,,,/([^"]+)" /></ui:SkinSlice.Emblem>',r'<ui:SkinSlice.Emblem><ImageBrush Source="avares://JPEmuMac/\1" /></ui:SkinSlice.Emblem>',s)
    s=s.replace('ImageSource="pack://application:,,,/','Source="avares://JPEmuMac/')
    s=re.sub(r'ViewportUnits="Absolute" Viewport="','DestinationRect="',s)
    s=s.replace(' ViewboxUnits="Absolute"','')
    open(f[:-5]+'.axaml','w',encoding='utf-8',newline='\n').write(s); os.remove(f)
