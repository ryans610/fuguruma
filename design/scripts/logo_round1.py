"""第一輪：箱型文車、書即是車、「文」字車輪。"""
import math
# bg, 主色, 淺色, 副色
PAL={'山吹墨':('1a1a17','f3b61f','f4f4f1','c97a2b'),'青瓷':('14211e','6fc7ae','eef3ee','d8a63a'),'朱漆':('1d1416','e0564f','f5ece9','d3a544'),'藍染':('12203a','7fa9e3','eef3fa','f0b429'),'藤萌黃':('271d3d','b39ae0','f3eefa','b3cf5a')}
def spokes(cx,cy,r,n,w,c,rot=0): return ''.join(f'<path d="M{cx} {cy}L{cx+r*math.cos(rot+k*2*math.pi/n):.1f} {cy+r*math.sin(rot+k*2*math.pi/n):.1f}" stroke="{c}" stroke-width="{w}"/>' for k in range(n))
def wrap(b,s): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><rect width="512" height="512" fill="{b}"/>{s}</svg>'
def box(b,m,l,a):
    cx,cy,r=290,340,96
    return wrap(b,f'''<path d="M200 268H72q-14 0-14-14v-26" fill="none" stroke="{l}" stroke-width="22" stroke-linecap="round" stroke-linejoin="round"/>
<path d="M176 166h228v136H176z" fill="{m}"/>
<path d="M134 166v-15c44-9 80-34 104-70h104c24 36 60 61 104 70v15z" fill="{l}"/>
<path d="M233 198v80M290 198v80M347 198v80" stroke="{b}" stroke-width="13" stroke-linecap="round"/>
<circle cx="{cx}" cy="{cy}" r="{r+20}" fill="{b}"/>
<g fill="none">{spokes(cx,cy,r-10,8,14,l,math.pi/8)}<circle cx="{cx}" cy="{cy}" r="{r-12}" stroke="{l}" stroke-width="24"/></g><circle cx="{cx}" cy="{cy}" r="25" fill="{m}"/>''')
def book(b,m,l,a):
    cx,cy,r=262,358,88
    return wrap(b,f'''<path d="M416 124H170a92 92 0 0 0 0 184h246z" fill="{l}"/>
<path d="M250 178h166M218 226h198" stroke="{b}" stroke-width="11" stroke-linecap="butt"/>
<path d="M430 112H168a98 98 0 0 0 0 196h284" fill="none" stroke="{m}" stroke-width="38" stroke-linecap="round" stroke-linejoin="round"/>
<circle cx="{cx}" cy="{cy}" r="{r+18}" fill="{b}"/><g fill="none">{spokes(cx,cy,r-10,6,15,l,math.pi/6)}<circle cx="{cx}" cy="{cy}" r="{r-12}" stroke="{l}" stroke-width="24"/></g><circle cx="{cx}" cy="{cy}" r="22" fill="{m}"/>''')
def wen(b,m,l,a):
    # 撇捺帶弧度才像字；車輪以交叉點為圓心，完整放在筆畫後面
    x="M338 176C318 286 232 384 106 432M174 176C194 286 280 384 406 432"
    return wrap(b,f'''<circle cx="256" cy="333" r="90" fill="none" stroke="{l}" stroke-width="22"/>
<path d="{x}" fill="none" stroke="{b}" stroke-width="54"/>
<g fill="none" stroke="{m}" stroke-width="38" stroke-linecap="round" stroke-linejoin="round"><path d="M96 176h320"/><path d="{x}"/><path d="M238 78l32 38"/></g>
<circle cx="256" cy="333" r="13" fill="{b}"/>''')
L=[('box','1　箱型文車',box),('book','2　書即是車',book),('wen','3　「文」字車輪',wen)]
