"""把文字轉成向量外框。字型來源：npm pack @fontsource/zen-antique 後解壓縮，FONT_DIR 指到 package/files 的上兩層。"""
import glob,os
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
_c={}
def fonts(name,w):
    k=(name,w)
    if k not in _c: _c[k]=[TTFont(p) for p in sorted(glob.glob(f'{os.environ["FONT_DIR"]}/fontsource-{name}/package/files/*-{w}-normal.woff2'))]
    return _c[k]
def text(name,w,s,size,track=0,x=0,y=0,vertical=False):
    """文字轉外框，回傳 (path d, 總長)"""
    d=[];pos=0
    for i,ch in enumerate(s):
        f=next(f for f in fonts(name,w) if ord(ch) in f.getBestCmap()); g=f.getGlyphSet(); n=f.getBestCmap()[ord(ch)]; k=size/f['head'].unitsPerEm; p=SVGPathPen(g,lambda v:f'{v:.1f}'.rstrip('0').rstrip('.'))
        ox,oy=(x,y+pos+size*.88) if vertical else (x+pos,y); g[n].draw(TransformPen(p,(k,0,0,-k,ox,oy))); d.append(p.getCommands())
        pos+=(size if vertical else g[n].width*k)+(track if i<len(s)-1 else 0)
    return ''.join(d),pos
def fit(name,w,s,size,width,**k):  # 用字距撐到指定寬度
    _,a=text(name,w,s,size); return text(name,w,s,size,track=(width-a)/(len(s)-1),**k)
