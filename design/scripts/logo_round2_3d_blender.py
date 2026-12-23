"""第二輪 3D（Blender）。pip install bpy；python logo_round2_3d_blender.py 1024 96 [3A 3B …]，輸出到目前資料夾。"""
import bpy, bmesh, math, os, sys, time
from mathutils import Vector
def hexc(h):
    f=lambda v:(v/12.92 if v<=.04045 else ((v+.055)/1.055)**2.4); return tuple(f(int(h[i:i+2],16)/255) for i in(0,2,4))+(1,)
def mat(h,rough=.55,metal=0,coat=0,sub=0):
    m=bpy.data.materials.new('m'); m.use_nodes=True; b=m.node_tree.nodes['Principled BSDF']
    b.inputs['Base Color'].default_value=hexc(h); b.inputs['Roughness'].default_value=rough; b.inputs['Metallic'].default_value=metal; b.inputs['Coat Weight'].default_value=coat; b.inputs['Coat Roughness'].default_value=.06
    return m
def add(me,m,bev=0,seg=4,smooth=True,name='o'):
    o=bpy.data.objects.new(name,me); bpy.context.collection.objects.link(o); me.materials.append(m)
    if smooth:
        for p in me.polygons: p.use_smooth=True
    if bev: 
        x=o.modifiers.new('b','BEVEL'); x.width=bev; x.segments=seg; x.limit_method='ANGLE'; x.angle_limit=math.radians(40); x.harden_normals=True
    return o
def prism(pts,y0,y1,m,bev=.03):   # xz 平面的輪廓往 y 方向拉伸
    bm=bmesh.new(); a=[bm.verts.new((x,y0,z)) for x,z in pts]; b=[bm.verts.new((x,y1,z)) for x,z in pts]; n=len(pts)
    bm.faces.new(a); bm.faces.new(b[::-1])
    for i in range(n): bm.faces.new((a[i],b[i],b[(i+1)%n],a[(i+1)%n]))
    bmesh.ops.recalc_face_normals(bm,faces=bm.faces); me=bpy.data.meshes.new('p'); bm.to_mesh(me); return add(me,m,bev)
def stroke(c,t):   # 中心線 → 有厚度的輪廓
    L=[];Rr=[]
    for i,p in enumerate(c):
        a=c[max(i-1,0)]; b=c[min(i+1,len(c)-1)]; d=Vector((b[0]-a[0],b[1]-a[1])).normalized(); n=(-d.y*t/2,d.x*t/2); L.append((p[0]+n[0],p[1]+n[1])); Rr.append((p[0]-n[0],p[1]-n[1]))
    return L+Rr[::-1]
def bx(c,s,m,bev=.05,rot=0,rx=0):
    bm=bmesh.new(); bmesh.ops.create_cube(bm,size=1); bmesh.ops.scale(bm,vec=s,verts=bm.verts); me=bpy.data.meshes.new('c'); bm.to_mesh(me); o=add(me,m,bev); o.location=c; o.rotation_euler=(rx,rot,0); return o
def cyl(a,b,r,m,bev=0):
    a,b=Vector(a),Vector(b); d=b-a; bpy.ops.mesh.primitive_cylinder_add(vertices=64,radius=r,depth=d.length,location=(a+b)/2,rotation=d.to_track_quat('Z','Y').to_euler()); o=bpy.context.object; o.data.materials.append(m); bpy.ops.object.shade_smooth_by_angle(angle=.7)
    if bev: x=o.modifiers.new('b','BEVEL'); x.width=bev; x.segments=4; x.limit_method='ANGLE'
    return o
def tube(pts,r,m):
    c=bpy.data.curves.new('t','CURVE'); c.dimensions='3D'; c.bevel_depth=r; c.bevel_resolution=8; c.use_fill_caps=True; s=c.splines.new('POLY'); s.points.add(len(pts)-1)
    for i,p in enumerate(pts): s.points[i].co=(*p,1)
    o=bpy.data.objects.new('t',c); bpy.context.collection.objects.link(o); c.materials.append(m)
    for p in(pts[0],pts[-1]): bpy.ops.mesh.primitive_uv_sphere_add(radius=r,location=p,segments=32,ring_count=16); k=bpy.context.object; k.data.materials.append(m); bpy.ops.object.shade_smooth()
def wheel(x,y,z,R,rim,hub,n=6):
    w=.2; prof=[(R+.0,-w/2),(R,w/2),(R-.24,w/2),(R-.24,-w/2)]; bm=bmesh.new(); N=96; rings=[[bm.verts.new((x+q*math.cos(2*math.pi*i/N),y+e,z+q*math.sin(2*math.pi*i/N))) for q,e in prof] for i in range(N)]
    for i in range(N):
        for k in range(4): bm.faces.new((rings[i][k],rings[i][(k+1)%4],rings[(i+1)%N][(k+1)%4],rings[(i+1)%N][k]))
    bmesh.ops.recalc_face_normals(bm,faces=bm.faces); me=bpy.data.meshes.new('w'); bm.to_mesh(me); add(me,rim,.05)
    for i in range(n): t=math.pi/2+2*math.pi*i/n; cyl((x,y,z),(x+(R-.15)*math.cos(t),y,z+(R-.15)*math.sin(t)),.065,rim)
    cyl((x,y-.19,z),(x,y+.16,z),.25,hub,.06)
def arc(cx,cz,r,a0,a1,n=28): return [(cx+r*math.cos(math.radians(a0+(a1-a0)*i/n)),cz+r*math.sin(math.radians(a0+(a1-a0)*i/n))) for i in range(n+1)]
def flat(x0,x1,z0,h,y0,y1,cov,pag,t=.17,sheets=7,gap=.035):   # 平放的書：封面包住書背，書頁一疊疊
    r=h/2-t/2; cx,cz=x0+h/2,z0+h/2
    c=[(x1,z0+h-t/2)]+arc(cx,cz,r,90,270)+[(x1,z0+t/2)]; prism(stroke(c,t),y0,y1,cov,.045)
    H=h-2*t; ri=r-t/2
    for i in range(sheets):
        a=z0+t+H*i/sheets+gap/2; b=z0+t+H*(i+1)/sheets-gap/2; e=x1-.12-.02*(i%2)
        xx=lambda z:cx-math.sqrt(max(ri**2-(z-cz)**2,0))+.01
        zs=[a+(b-a)*k/6 for k in range(7)]; prism([(xx(z),z) for z in zs]+[(e,b),(e,a)],y0+.1,y1-.1,pag,.012)
def shaft(z,x0,x1,y0,y1,m,r=.085):
    for y in(y0,y1): tube([(x1,y,z),(x0+.25,y,z)]+[(x0+.25-.25*math.sin(t*math.pi/16),y,z+.25-.25*math.cos(t*math.pi/16)) for t in range(1,9)]+[(x0,y,z+.55)],r,m)
    tube([(x0,y0,z+.5),(x0,y1,z+.5)],r,m)
def scene(bg,floor=True,az=-24,el=17,tgt=(0,0,1.75),dist=15,fov=18.2,key=900,env=.55):
    bpy.ops.wm.read_factory_settings(use_empty=True); s=bpy.context.scene; s.render.engine='CYCLES'; s.cycles.device='CPU'; s.cycles.samples=SAMPLES; s.cycles.use_denoising=True; s.cycles.max_bounces=6
    s.render.resolution_x=s.render.resolution_y=RES; s.view_settings.view_transform='Standard'; s.view_settings.look='None'
    w=bpy.data.worlds.new('w'); s.world=w; w.use_nodes=True; w.node_tree.nodes['Background'].inputs[0].default_value=(1,1,1,1); w.node_tree.nodes['Background'].inputs[1].default_value=env
    a,e=math.radians(az),math.radians(el); p=Vector(tgt)+dist*Vector((math.sin(a)*math.cos(e),-math.cos(a)*math.cos(e),math.sin(e)))
    c=bpy.data.cameras.new('c'); co=bpy.data.objects.new('c',c); bpy.context.collection.objects.link(co); co.location=p; co.rotation_euler=(Vector(tgt)-p).to_track_quat('-Z','Y').to_euler(); c.angle=math.radians(fov); s.camera=co
    def area(loc,pw,size,col=(1,1,1)):
        l=bpy.data.lights.new('a','AREA'); l.energy=pw; l.size=size; l.color=col; o=bpy.data.objects.new('a',l); bpy.context.collection.objects.link(o); o.location=loc; o.rotation_euler=(Vector((0,0,1.4))-Vector(loc)).to_track_quat('-Z','Y').to_euler()
    area((-5,-6,8),key,4); area((7,-4,4),key*.28,5,(1,.93,.82)); area((2,7,7),key*.55,4)
    # 地面和背景連成一片的攝影棚
    m=mat(bg,.75); pr=[(-14,0)]+[(3+3*math.sin(t*math.pi/24),3-3*math.cos(t*math.pi/24)) for t in range(13)]+[(6,16)]
    bm=bmesh.new(); L=[(bm.verts.new((-22,y,z)),bm.verts.new((22,y,z))) for y,z in pr]
    for u,v in zip(L,L[1:]): bm.faces.new((u[0],u[1],v[1],v[0]))
    me=bpy.data.meshes.new('bg'); bm.to_mesh(me); add(me,m)
def render(n):
    t=time.time(); bpy.context.scene.render.filepath=f'{os.getcwd()}/{n}.png'; bpy.ops.render.render(write_still=True); print(n,round(time.time()-t,1),'s',flush=True)
Y,I,Wt,O='f3b61f','1f1f1b','f6f4ec','c96f24'
def A(cov,pag,rim,hub,sh,roof=None):
    flat(-1.55,1.75,1.12,1.55,-.85,.85,cov,pag); shaft(1.13,-2.0,1.95,-.72,.72,sh)
    wheel(.25,-1.12,.92,.92,rim,hub); wheel(.25,1.12,.92,.92,rim,hub); cyl((.25,-1.1,.92),(.25,1.1,.92),.09,sh)
def B(cov,pag,ink,rim,hub):   # 攤開的書
    f=lambda u:1.66+1.0*math.sin(min(u/1.5,1)*math.pi/2)**.9*(1-.10*max(u-1.5,0))  # 書頁上緣
    U=[1.95*i/30 for i in range(31)]
    for s in(-1,1):
        for k in range(4):
            top=[(s*u,f(u)-.085*k+(.0)) for u in U]; bot=[(s*u,f(u)-.085*k-.07) for u in U]; prism(top+bot[::-1],-1.05+.0*k,1.05,pag,.012)
        prism([(s*u*1.06,f(u)-.36) for u in U]+[(s*u*1.06,f(u)-.5) for u in U][::-1],-1.17,1.17,cov,.035)
        for q,(a,b) in((-.55,(8,27)),(-.12,(8,27)),(.31,(8,21))): prism([(s*U[i],f(U[i])+.018) for i in range(a,b)]+[(s*U[i],f(U[i])-.02) for i in range(a,b)][::-1],q-.06,q+.06,ink,0)
    bx((0,0,1.2),(.34,2.3,.3),cov,.08); wheel(0,-1.4,.92,.92,rim,hub); wheel(0,1.4,.92,.92,rim,hub); cyl((0,-1.4,.92),(0,1.4,.92),.09,rim)
def C(cs,pag,plank,rim,hub):   # 一疊書
    bx((-.05,0,1.12),(3.5,1.9,.16),plank,.06); shaft(1.12,-2.1,-1.5,-.72,.72,plank)
    z=1.2
    for cov,x0,x1,h,r in((cs[0],-1.3,1.45,.62,0),(cs[1],-1.05,1.3,.5,.12),(cs[2],-1.0,1.05,.56,-.1)):
        n=len(bpy.data.objects); before=set(bpy.data.objects); flat(x0,x1,z,h,-.78,.78,cov,pag,.1,5,.03)
        for o in set(bpy.data.objects)-before: o.rotation_euler[2]=r
        z+=h+.005
    wheel(.1,-1.14,.92,.92,rim,hub); wheel(.1,1.14,.92,.92,rim,hub); cyl((.1,-1.1,.92),(.1,1.1,.92),.09,rim)
def D(cs,pag,plank,band,rim,hub):   # 立著的書
    bx((0,0,1.12),(3.7,1.75,.16),plank,.06); shaft(1.12,-2.1,-1.6,-.66,.66,plank)
    x=-1.35
    for i,(cov,w,h,r) in enumerate(((cs[0],.55,1.75,0),(cs[1],.42,2.05,0),(cs[2],.62,1.6,0),(cs[0],.4,1.8,.2))):
        bef=set(bpy.data.objects); cx=x+w/2; bx((cx,-.02,1.2+h/2),(w,1.35,h),cov,.07); bx((cx,.03,1.2+h/2+.02),(w-.18,1.3,h-.02),pag,.02)
        bx((cx,-.7,1.2+h*.78),(w*.98,.05,.07),band,.01); bx((cx,-.7,1.2+h*.2),(w*.98,.05,.07),band,.01)
        if r:
            for o in set(bpy.data.objects)-bef:
                v=o.location-Vector((x+w,0,1.2)); c_,s_=math.cos(r),math.sin(r); o.location=(x+w+.1+v.x*c_+v.z*s_,o.location.y,1.2+(-v.x*s_+v.z*c_)); o.rotation_euler[1]=r
        x+=w+.05
    wheel(.15,-1.1,.92,.92,rim,hub); wheel(.15,1.1,.92,.92,rim,hub); cyl((.15,-1.1,.92),(.15,1.1,.92),.09,rim)
def F(cov,pag,ink,rim,hub):   # 書封正面
    bx((-.25,-.36,2.0),(2.7,.13,3.3),cov,.06); bx((-.25,.36,2.0),(2.7,.13,3.3),cov,.06); bx((-1.55,0,2.0),(.16,.84,3.3),cov,.07)
    for k in range(6): bx((-.27,-.24+.096*k,2.0),(2.5,.075,3.08),pag,.01)
    bx((-1.2,-.43,2.0),(.07,.03,3.3),ink,.01); bx((.1,-.44,2.95),(1.35,.05,.17),ink,.02); bx((-.15,-.44,2.55),(.85,.05,.17),ink,.02)
    wheel(.85,-.78,.98,.98,rim,hub)
if __name__=='__main__':
    RES,SAMPLES=(int(x) for x in sys.argv[1:3]); only=sys.argv[3:]
    def go(n): return not only or n in only
    clay=lambda h:mat(h,.6)
    if go('3A'): scene('20201c',tgt=(-.02,0,1.35)); A(clay(Y),clay(Wt),clay(Wt),clay(Y),clay(O)); render('3A')
    if go('3B'): scene('20201c',el=24,tgt=(.08,0,1.45),az=-14,fov=21.5); B(clay(Y),clay(Wt),clay(I),clay(Wt),clay(Y)); render('3B')
    if go('3C'): scene('20201c',tgt=(-.12,0,1.55),fov=19.5); C([clay(Y),clay(Wt),clay(O)],clay(Wt),clay(Wt),clay(Wt),clay(Y)); render('3C')
    if go('3D'): scene('20201c',tgt=(-.12,0,1.65),fov=19.5); D([clay(Y),clay(Wt),clay(O)],clay(Wt),clay(Wt),clay(I),clay(Wt),clay(Y)); render('3D')
    if go('3F'): scene('20201c',az=-28,tgt=(.12,0,1.85),fov=18.6); F(clay(Y),clay(Wt),clay(I),clay(Wt),clay(Y)); render('3F')
    if go('3L'):   # 黑漆描金
        scene('f3b61f',env=.45,key=720,tgt=(-.02,0,1.35)); k=mat('100e0d',.42,0,.25); g=mat('e0a93a',.22,1); A(k,clay(Wt),k,g,g); render('3L')
    if go('3P'):   # 亮面玩具
        scene('f3b61f',env=.45,key=700,tgt=(-.02,0,1.35)); p=lambda h:mat(h,.25,0,.7); A(p('ffffff'),p('f1ead6'),p(I),p('ffffff'),p(I)); render('3P')
    if go('3W'):   # 木作
        scene('d9d2c2',env=.45,key=680,tgt=(-.02,0,1.35)); A(mat('7a2f1d',.4,0,.4),clay('fffaf0'),mat('a8703a',.5),mat('5a3517',.5),mat('a8703a',.5)); render('3W')
