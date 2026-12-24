import re,glob
def load(src='src'):
    d={}
    for p in [src+'/Services/HelpContent.cs']+glob.glob(src+'/Services/Lang/Help.*.cs'):
        s=open(p,encoding='utf-8').read()
        for m in re.finditer(r'string (\w+) = """\n(.*?)\n\s*""";',s,re.S): d[p.split('Help')[-1][:-3]+':'+m.group(1)]=m.group(2).split('\n')
    return d
