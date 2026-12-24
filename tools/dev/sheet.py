# 画像を並べて1枚にする： sheet.py 出力 列数 幅 入力...
import sys
from PIL import Image
out,cols,w=sys.argv[1],int(sys.argv[2]),int(sys.argv[3]); im=[Image.open(p).convert('RGB') for p in sys.argv[4:]]
im=[i.resize((w,round(i.height*w/i.width))) for i in im]; h=max(i.height for i in im); rows=-(-len(im)//cols)
s=Image.new('RGB',(cols*w,rows*h),(90,90,90))
for k,i in enumerate(im): s.paste(i,(k%cols*w,k//cols*h))
s.save(out)
