# 文言の表を読み出す（{言語: {キー: 文}}）
import re,glob
def load(src='src'):
    d={}
    s=open(src+'/Services/Loc.cs',encoding='utf-8').read(); b=s.index('En = new()'); a=s.index('Ja = new()')
    pat=re.compile(r'^\s*\["(\w+)"\] = (".*"),?\s*(?://.*)?$',re.M)
    d['ja']=dict(pat.findall(s[a:b])); d['en']=dict(pat.findall(s[b:]))
    for p in glob.glob(src+'/Services/Lang/Loc.*.cs'):
        k=re.search(r'Loc\.([\w-]+)\.cs',p).group(1)
        if k!='Mac': d[k]=dict(pat.findall(open(p,encoding='utf-8').read()))
    return d
