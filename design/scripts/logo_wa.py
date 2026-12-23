"""第三輪日式圖案 J1–J8。J4 是正式 logo，J1–J3 是素材。"""
import math,random
from fontTools.ttLib import TTCollection
from fontTools.pens.svgPathPen import SVGPathPen
# 每組色系有深底、紙底兩種用法
S={'朱印':dict(ink='#1f1e1d',pop='#f0562c',deep='#d9421c',paper='#f3f3f1',sub='#afafb0'),'桜鼠':dict(ink='#413042',pop='#f0a8b4',deep='#9e3d3f',paper='#f9f2f5',sub='#b08fa3')}
F=None
def glyph(ch,x,y,size,fill):
    global F   # 只有 J5 的題簽用到，需要系統裝有 Noto Serif CJK
    if F is None: F=next(f for f in TTCollection('/usr/share/fonts/opentype/noto/NotoSerifCJK-Bold.ttc').fonts if 'JP' in f['name'].getDebugName(1))
    g=F.getGlyphSet(); p=SVGPathPen(g); g[F.getBestCmap()[ord(ch)]].draw(p); k=size/1000; return f'<path transform="translate({x} {y+size*.88}) scale({k} {-k})" d="{p.getCommands()}" fill="{fill}"/>'
R='stroke-linecap="round" stroke-linejoin="round"'
def W(bg,s): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><rect width="512" height="512" fill="{bg}"/>{s}</svg>'
def rot(n,s,cx=256,cy=256,a0=0): return ''.join(f'<g transform="translate({cx} {cy}) rotate({a0+360*k/n:.2f})">{s}</g>' for k in range(n))
def wheel(cx,cy,r,n,c,hub,gap=None,sw=.2,sp=.13):   # 源氏車：輪框分段、輪輻略寬
    w=r*sw; o=f'<circle cx="{cx}" cy="{cy}" r="{r*1.17:.1f}" fill="{gap}"/>' if gap else ''
    o+=rot(n,f'<path d="M0 0V{-(r-w/2):.1f}" stroke="{c}" stroke-width="{r*sp:.1f}"/>',cx,cy)
    return o+f'<circle cx="{cx}" cy="{cy}" r="{r-w/2:.1f}" fill="none" stroke="{c}" stroke-width="{w:.1f}"/><circle cx="{cx}" cy="{cy}" r="{r*.27:.1f}" fill="{hub}"/>'
def kamon(c):   # 書車紋：八本書當輪輻
    b,m,l=c['ink'],c['pop'],c['paper']
    book=f'<path d="M-25-158q0-8 8-8h34q8 0 8 8v92l-14 20h-22l-14-20z" fill="{l}"/><path d="M-25-140h50M-25-126h50" stroke="{b}" stroke-width="6"/>'
    arc=f'<path d="M{-205*math.sin(.33):.1f} {-205*math.cos(.33):.1f}A205 205 0 0 1 {205*math.sin(.33):.1f} {-205*math.cos(.33):.1f}" fill="none" stroke="{m}" stroke-width="30"/>'
    return W(b,rot(8,book)+rot(8,arc)+f'<circle cx="256" cy="256" r="34" fill="{m}"/><circle cx="256" cy="256" r="12" fill="{b}"/>')
def sakura(c):  # 桜書紋：五本攤開的書圍成櫻花
    b,m,l=c['ink'],c['pop'],c['paper']
    pet=f'<path d="M0-38C-30-62-92-104-88-158C-85-196-40-214 0-176C40-214 85-196 88-158C92-104 30-62 0-38z" fill="{m}"/><path d="M0-176V-66" stroke="{b}" stroke-width="9" {R}/><path d="M-62-158q26-14 46 4M-56-132q22-10 40 4M62-158q-26-14-46 4M56-132q-22-10-40 4" fill="none" stroke="{b}" stroke-width="6.5" stroke-linecap="round"/>'
    return W(b,rot(5,pet,256,268)+f'<circle cx="256" cy="268" r="50" fill="{b}"/>'+wheel(256,268,40,5,l,l,sw=.24,sp=.2))
def seal(c):    # 蔵書印：角字「文車」
    random.seed(7); m,p=c['deep'],c['paper']; pts=[]
    for (x0,y0),(x1,y1) in(((88,72),(424,72)),((440,88),(440,424)),((424,440),(88,440)),((72,424),(72,88))):
        for i in range(15): t=i/14; pts.append((x0+(x1-x0)*t+random.uniform(-1.7,1.7),y0+(y1-y0)*t+random.uniform(-1.7,1.7)))
    edge='M'+'L'.join(f'{x:.1f} {y:.1f}' for x,y in pts)+'z'
    chip=''.join(f'<circle cx="{x}" cy="{y}" r="{r}" fill="{p}"/>' for x,y,r in((74,150,6),(438,330,7),(300,438,6),(424,82,7),(92,430,5),(200,74,4)))
    return W(p,f'''<path d="{edge}" fill="{m}" stroke="{m}" stroke-width="10" stroke-linejoin="round"/>{chip}<g fill="none" stroke="{p}" stroke-width="22" stroke-linejoin="miter">
<path d="M256 94v42M112 142h288M176 150L392 240M336 150L120 240"/>
<path d="M136 288h240M160 317h192v58H160zM160 346h192M112 404h288M256 268v156"/></g>''')
def kata(c):    # 片輪車：半沉水中的車輪，水波就是攤開的書頁
    b,m,l=c['ink'],c['pop'],c['paper']
    wave=lambda y,x0,s,w:f'<path d="M{x0} {y}C{x0+70} {y-44} 196 {y-34} 256 {y+22}C316 {y-34} {512-x0-70} {y-44} {512-x0} {y}" fill="none" stroke="{s}" stroke-width="{w}" {R}/>'
    return W(b,f'<clipPath id="k"><path d="M0 0H512V278C410 236 316 246 256 300C196 246 102 236 0 278z"/></clipPath><g clip-path="url(#k)">{wheel(256,290,186,12,m,m,sw=.17,sp=.085)}</g>'+wave(316,52,l,24)+wave(362,84,l,20)+wave(404,122,l,16)+f'<path d="M256 338v104" stroke="{l}" stroke-width="10" {R}/>')
def wahon(c):   # 和綴じ本＋車輪
    b,m,l=c['ink'],c['pop'],c['paper']; y=[96,170,276,350]
    st=f'M344 72V400'+''.join(f'M344 {q}h52' for q in(104,188,284,368))
    return W(b,f'''<path d="M140 66h252a8 8 0 0 1 8 8v324a8 8 0 0 1-8 8H140a8 8 0 0 1-8-8V74a8 8 0 0 1 8-8z" fill="{m}"/><path d="{st}" stroke="{l}" stroke-width="9" fill="none"/>
<path d="M160 92h66v178h-66z" fill="{l}"/>{glyph('文',164,100,58,b)}{glyph('車',164,168,58,b)}{wheel(206,366,88,8,l,m,gap=b,sw=.2,sp=.12)}''')
def enso(c):    # 円相：一筆畫的圓當車輪，書載在圓裡
    p,m,k=c['paper'],c['deep'],c['ink']; random.seed(4); O=[];I=[]; n=360
    ph=[random.uniform(0,6.3) for _ in range(6)]; wob=lambda t,o:sum(math.sin(t*f+ph[(q+o)%6])*h for q,(f,h) in enumerate(((9,1.6),(23,.9),(47,.5))))   # 低頻起伏，像筆壓變化
    for i in range(n+1):
        t=i/n; a=math.radians(-62+t*334); w=56*(1-.64*t)*math.sin(min(t/.035,1)*math.pi/2)**.5*(1 if t<.97 else math.sqrt(max((1-t)/.03,0))); r=182-6*t
        O.append((256+(r+w/2+wob(t,0))*math.cos(a),256+(r+w/2+wob(t,0))*math.sin(a))); I.append((256+(r-w/2+wob(t,3))*math.cos(a),256+(r-w/2+wob(t,3))*math.sin(a)))
    d='M'+'L'.join(f'{x:.1f} {y:.1f}' for x,y in O+I[::-1])+'z'; dry=''
    for q in range(6):   # 收筆的飛白
        r=170+q*4.6+random.uniform(-1,1); a0=math.radians(random.uniform(150,195)); a1=math.radians(random.uniform(258,270)); dry+=f'<path d="M{256+r*math.cos(a0):.1f} {256+r*math.sin(a0):.1f}A{r:.1f} {r:.1f} 0 0 1 {256+r*math.cos(a1):.1f} {256+r*math.sin(a1):.1f}" stroke="{p}" stroke-width="{random.uniform(1.2,2.6):.1f}" fill="none"/>'
    book=f'<path d="M256 214C222 186 178 182 140 192v118c38-10 82-6 116 22 34-28 78-32 116-22V192c-38-10-82-6-116 22z" fill="{m}"/><path d="M256 214v118M168 224c22-2 42 2 60 12M168 254c22-2 42 2 60 12M344 224c-22-2-42 2-60 12M344 254c-22-2-42 2-60 12" fill="none" stroke="{p}" stroke-width="9" {R}/>'
    return W(p,f'<path d="{d}" fill="{k}"/>{dry}{book}')
def gosho(c):   # 御所車：唐破風屋頂，車廂裡站著書
    b,m,l,x=c['ink'],c['pop'],c['paper'],c['sub']; bk=''
    for X,w,y,f in((158,34,176,l),(196,28,162,m),(228,40,182,x),(272,30,166,l),(306,44,178,m)): bk+=f'<path d="M{X} {y}h{w}v{282-y}h-{w}z" fill="{f}"/><path d="M{X} {y+18}h{w}" stroke="{b}" stroke-width="6"/>'
    return W(b,f'''<path d="M96 150c26 2 44-6 66-26 26-24 56-36 94-36s68 12 94 36c22 20 40 28 66 26" fill="none" stroke="{m}" stroke-width="32" {R}/><path d="M256 60v26" stroke="{m}" stroke-width="24" {R}/>
{bk}<path d="M140 150v146M372 150v146" stroke="{l}" stroke-width="14"/><path d="M452 296H72q-18 0-22-20" fill="none" stroke="{l}" stroke-width="22" {R}/>{wheel(256,362,98,12,l,m,gap=b,sw=.19,sp=.09)}''')
def maru(c):    # 丸に車：「車」字紋，中間四格是書頁
    m,p=c['deep'],c['paper']
    return W(m,f'''<circle cx="256" cy="256" r="196" fill="none" stroke="{p}" stroke-width="22"/><g stroke="{p}" stroke-width="30" fill="none"><path d="M256 96v320M162 152h188M128 356h256"/></g>
<path d="M150 190h212v128H150z" fill="{p}"/><path d="M170 210h71v34h-71zM271 210h71v34h-71zM170 264h71v34h-71zM271 264h71v34h-71z" fill="{m}"/>''')
V=[('J1','書車紋','八本書當輪輻的家紋',kamon),('J2','桜書紋','五本攤開的書圍成櫻花',sakura),('J3','蔵書印','角字「文車」',seal),('J4','片輪車','水波就是書頁',kata),('J5','和綴じ本','線裝書＋源氏車輪',wahon),('J6','円相','一筆畫的圓當車輪',enso),('J7','御所車','車廂裡站著書',gosho),('J8','丸に車','「車」字紋',maru)]
