"""第二輪平面：書＋車輪的八種部位組合（2A–2H）。"""
import math
from logo_round1 import wrap, spokes, PAL
def wheel(cx,cy,r,b,m,l,n=6,gap=18,sw=24): return f'<circle cx="{cx}" cy="{cy}" r="{r+gap}" fill="{b}"/><g fill="none">{spokes(cx,cy,r-10,n,15,l,math.pi/n)}<circle cx="{cx}" cy="{cy}" r="{r-sw/2}" stroke="{l}" stroke-width="{sw}"/></g><circle cx="{cx}" cy="{cy}" r="{max(r*.25,14):.0f}" fill="{m}"/>'
R='stroke-linecap="round" stroke-linejoin="round"'
def a(b,m,l,x):   # 平放書＋拉桿
    return wrap(b,f'''<path d="M404 134H196a78 78 0 0 0 0 156h208z" fill="{l}"/><path d="M270 184h134M240 228h164" stroke="{b}" stroke-width="11"/>
<path d="M418 122H194a84 84 0 0 0 0 168" fill="none" stroke="{m}" stroke-width="36" {R}/><path d="M440 290H76q-16 0-16-16v-34" fill="none" stroke="{m}" stroke-width="36" {R}/>{wheel(290,350,92,b,m,l)}''')
def b_(b,m,l,x):  # 攤開的書＋大輪
    return wrap(b,f'''<path d="M256 176C214 130 140 112 62 122v154c78-10 152 8 194 54 42-46 116-64 194-54V122c-78-10-152 8-194 54z" fill="{l}"/>
<path d="M104 172c40 0 76 9 106 28M104 222c30 0 58 5 82 15M408 172c-40 0-76 9-106 28M408 222c-30 0-58 5-82 15" fill="none" stroke="{b}" stroke-width="11" {R}/>
<path d="M44 158v146c80-12 166 4 212 58 46-54 132-70 212-58V158" fill="none" stroke="{m}" stroke-width="30" {R}/>{wheel(256,362,82,b,m,l)}''')
def c(b,m,l,x):   # 一疊書＋拉桿
    bk=lambda y,x0,x1,f:f'<rect x="{x0}" y="{y}" width="{x1-x0}" height="54" rx="12" fill="{f}"/><path d="M{x0+38} {y+15}h{x1-x0-38}v24h-{x1-x0-38}z" fill="{b}" opacity=".22"/>'
    return wrap(b,f'''{bk(84,196,378,x)}{bk(146,158,420,l)}{bk(208,186,400,m)}<path d="M444 284H76q-16 0-16-16v-34" fill="none" stroke="{l}" stroke-width="28" {R}/>{wheel(290,352,88,b,m,l)}''')
def d(b,m,l,x):   # 立著的書＋車板
    s=lambda X,y,w,f,line:f'<rect x="{X}" y="{y}" width="{w}" height="{274-y}" rx="9" fill="{f}"/><path d="M{X+12} {y+34}h{w-24}" stroke="{line}" stroke-width="10" stroke-linecap="round"/>'
    return wrap(b,f'''{s(138,104,66,m,b)}{s(212,76,54,l,b)}{s(274,120,78,x,b)}<g transform="rotate(13 392 274)">{s(362,112,52,m,b)}</g>
<path d="M448 288H76q-16 0-16-16v-34" fill="none" stroke="{l}" stroke-width="28" {R}/>{wheel(272,356,86,b,m,l)}''')
def e(b,m,l,x):   # 平放書＋屋頂
    return wrap(b,f'''<path d="M88 156v-14c50-8 92-30 122-64h108c30 34 72 56 122 64v14z" fill="{m}"/>
<path d="M394 186H190a64 64 0 0 0 0 128h204z" fill="{l}"/><path d="M270 226h124M240 262h154" stroke="{b}" stroke-width="10"/>
<path d="M404 180H190a67 67 0 0 0 0 134h232" fill="none" stroke="{m}" stroke-width="28" {R}/>{wheel(278,366,80,b,m,l,sw=22)}''')
def f(b,m,l,x):   # 書封正面＋大輪
    return wrap(b,f'''<path d="M150 72h206a26 26 0 0 1 26 26v250H150a34 34 0 0 1-34-34V106a34 34 0 0 1 34-34z" fill="{m}"/><path d="M150 304h232v44H150a22 22 0 0 1 0-44z" fill="{l}"/>
<path d="M168 72v216" stroke="{b}" stroke-width="11"/><path d="M216 134h112M216 176h76" stroke="{b}" stroke-width="17" stroke-linecap="round"/>{wheel(336,356,92,b,m,l)}''')
def g(b,m,l,x):   # 書籤當拉桿
    return wrap(b,f'''<path d="M356 126H176a86 86 0 0 0 0 172h180z" fill="{l}"/><path d="M252 180h104M220 226h136" stroke="{b}" stroke-width="11"/>
<path d="M370 114H174a92 92 0 0 0 0 184h212" fill="none" stroke="{m}" stroke-width="36" {R}/><path d="M356 194h104v66l-26-20-26 20v-24h-52z" fill="{x}"/>{wheel(232,352,88,b,m,l)}''')
def h(b,m,l,x):   # 卷軸即車輪
    cx,cy=196,312; pts=[]
    for i in range(0,181): 
        t=i/180*2.35*2*math.pi; r=18+t/(2.35*2*math.pi)*112; pts.append((cx+r*math.cos(t-2.35*2*math.pi-math.pi/2),cy+r*math.sin(t-2.35*2*math.pi-math.pi/2)))
    p='M'+'L'.join(f'{u:.1f} {v:.1f}' for u,v in pts)
    return wrap(b,f'''<path d="M196 182h218v176H196z" fill="{l}"/><circle cx="{cx}" cy="{cy}" r="148" fill="{b}"/><path d="M356 226h58M364 270h50M360 314h54" stroke="{b}" stroke-width="12"/>
<path d="{p}H424" fill="none" stroke="{m}" stroke-width="30" {R}/><path d="M432 148v240" stroke="{m}" stroke-width="30" stroke-linecap="round"/><circle cx="{cx}" cy="{cy}" r="17" fill="{l}"/>''')
V=[('A','平放的書＋拉桿',a),('B','攤開的書',b_),('C','一疊書＋拉桿',c),('D','立著的書＋車板',d),('E','平放的書＋屋頂',e),('F','書封正面',f),('G','平放的書＋書籤',g),('H','卷軸就是輪子',h)]
