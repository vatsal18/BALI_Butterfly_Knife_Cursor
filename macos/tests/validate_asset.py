"""Cross-platform asset/projection sanity check. No AppKit or Metal required."""
import json, math, hashlib, plistlib, itertools, pathlib
ROOT = pathlib.Path(__file__).resolve().parents[1]
data=json.loads((ROOT/'Resources/motion.json').read_text())
meshes=data['meshes']
required=('blade','handle','side','pivot','cap','stud','collar')
assert set(meshes)==set(required)
bounds={}
for name,a in meshes.items():
    assert len(a)%18==0 and all(math.isfinite(x) for x in a)
    bounds[name]=[(min(a[i::6]),max(a[i::6])) for i in range(3)]
ident=(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1)
def mul(a,b): return tuple(sum(a[row+k*4]*b[k+col*4] for k in range(4)) for col in range(4) for row in range(4))
def tr(x,y,z): return ident[:12]+(x,y,z,1)
def sc(x,y,z):return (x,0,0,0,0,y,0,0,0,0,z,0,0,0,0,1)
def rz(a):
    t=math.radians(a);c=math.cos(t);s=math.sin(t)
    return (c,s,0,0,-s,c,0,0,0,0,1,0,0,0,0,1)
def chain(*a):
    r=ident
    for m in a:r=mul(r,m)
    return r
def transform(m,p):
    x,y,z=p
    return tuple(m[i]*x+m[4+i]*y+m[8+i]*z+m[12+i] for i in range(3))
def qm(a):
    w,x,y,z=a
    n=math.sqrt(w*w+x*x+y*y+z*z)
    w,x,y,z=(w/n,x/n,y/n,z/n)
    return (1-2*y*y-2*z*z,2*x*y+2*w*z,2*x*z-2*w*y,0,
            2*x*y-2*w*z,1-2*x*x-2*z*z,2*y*z+2*w*x,0,
            2*x*z+2*w*y,2*y*z-2*w*x,1-2*x*x-2*y*y,0,0,0,0,1)
def pose(a):
    r=qm(a[:4])
    v=transform(r,(0,3.38,0))
    b=mul(tr(*(p-q for p,q in zip(data['anchor'],v))),r)
    return b,chain(b,tr(-.43,3.38,0),rz(a[4])),chain(b,tr(.43,3.38,0),rz(a[5]))
def between(a,b):
    # Normalized midpoint of quaternion arc, then midpoint of handle angles.
    sign=1 if sum(x*y for x,y in zip(a[:4],b[:4]))>=0 else -1
    q=[x+sign*y for x,y in zip(a[:4],b[:4])]
    n=math.sqrt(sum(x*x for x in q))
    return [x/n for x in q]+[(a[4]+b[4])/2,(a[5]+b[5])/2]
def entries(parts):
    b,l,r=parts;yield 'blade',b
    for h in(l,r):
        for sign in (-1,1):
            p=chain(h,tr(0,0,sign*.247),sc(1,1,.31))
            yield 'handle',p;yield 'side',p
            yield 'pivot',chain(h,tr(0,0,sign*.345))
            yield 'cap',chain(h,tr(0,0,sign*.411))
            yield 'stud',chain(h,tr(0,3.03,sign*.33))
        yield 'collar',h
        yield 'collar',chain(h,tr(0,2.94,0),sc(1,1,.88))
def norm(q):
    n=math.sqrt(sum(x*x for x in q));return tuple(x/n for x in q)
def qmul(a,b):
    w,x,y,z=a;v,i,j,k=b
    return (w*v-x*i-y*j-z*k,w*i+x*v+y*k-z*j,w*j-x*k+y*v+z*i,w*k+x*j-y*i+z*v)
def inv(q):return (q[0],-q[1],-q[2],-q[3])
def interp(a,b,t):
    q=norm(a[:4]);r=norm(b[:4]);dot=sum(x*y for x,y in zip(q,r))
    if dot<0:r=tuple(-x for x in r);dot=-dot
    if dot>.9995:out=norm(tuple((1-t)*x+t*y for x,y in zip(q,r)))
    else:
        theta=math.acos(max(-1,min(1,dot)));st=math.sin(theta)
        out=norm(tuple((math.sin((1-t)*theta)*x+math.sin(t*theta)*y)/st for x,y in zip(q,r)))
    return out+tuple((1-t)*x+t*y for x,y in zip(a[4:],b[4:]))
def sample(t):
    a=data['routine'];f=(t%data['routinePeriod'])*(len(a)-1)/data['routinePeriod']
    i=min(len(a)-2,int(f));return interp(a[i],a[i+1],f-i)
def aligned_poses():
    slots=data['slots'];rng=0x8A5CB731
    def rand():
        nonlocal rng
        rng ^= (rng<<13)&0xffffffff;rng ^= rng>>17;rng ^= (rng<<5)&0xffffffff
        return rng
    clip=0;prev=-1;direction=1
    first=sample(0);end=first
    order=[]
    for _ in range(80):
        choices=[i for i in range(len(slots)) if i not in (clip,prev)]
        idx=choices[rand()%len(choices)];direction=-1 if rand()%5==0 else 1
        prev,clip=clip,idx;slot=slots[clip]
        start=sample(slot['start']+(slot['length'] if direction<0 else 0))
        align=norm(qmul(end[:4],inv(start[:4])))
        dl,dr=end[4]-start[4],end[5]-start[5]
        for j in range(13):
            travel=slot['length']*j/12
            a=sample(slot['start']+(travel if direction>0 else slot['length']-travel))
            t=min(1,travel/.11);fade=1-t*t*(3-2*t)
            out=norm(qmul(align,a[:4]))+(a[4]+dl*fade,a[5]+dr*fade)
            if j==0:
                assert abs(sum(x*y for x,y in zip(out[:4],end[:4])))>.999999
                assert abs(out[4]-end[4])<1e-8 and abs(out[5]-end[5])<1e-8
            yield pose(out)
        end=out;order.append(clip)
    assert len(set(order))==len(slots) and any(order[i]!=order[i%4] for i in range(4,len(order)))
def frommat(m):
    # Column-major rigid rotation -> normalized Hamilton quaternion.
    a,b,c,d,e,f,g,h,i=m[0],m[4],m[8],m[1],m[5],m[9],m[2],m[6],m[10]
    trc=a+e+i
    if trc>0:
        k=math.sqrt(trc+1)*2;q=(.25*k,(h-f)/k,(c-g)/k,(d-b)/k)
    elif a>e and a>i:
        k=math.sqrt(1+a-e-i)*2;q=((h-f)/k,.25*k,(b+d)/k,(c+g)/k)
    elif e>i:
        k=math.sqrt(1+e-a-i)*2;q=((c-g)/k,(b+d)/k,.25*k,(f+h)/k)
    else:
        k=math.sqrt(1+i-a-e)*2;q=((d-b)/k,(c+g)/k,(f+h)/k,.25*k)
    return norm(q)
def exposure_between(current,old,t):
    out=[]
    for a,b in zip(current,old):
        qa,qb=frommat(a),frommat(b)
        assert max(abs(x-y) for x,y in zip(qm(qa)[:12],a[:12]))<1e-4
        q=interp(qa+(0.,0.),qb+(0.,0.),t)[:4]
        out.append(qm(q)[:12]+tuple((1-t)*x+t*y for x,y in zip(a[12:],b[12:])))
    return out
def exposure_poses():
    for i in range(5,len(data['routine']),5):
        old=pose(data['routine'][i-5]);current=pose(data['routine'][i])
        for fraction in (.15,.4,.7,.9):
            yield exposure_between(current,old,fraction)
max_extent=0;max_canvas=0;poses=0
routine=data['routine'];click=data['click']
for parts in itertools.chain((pose(v) for v in routine),(pose(between(a,b)) for a,b in zip(routine,routine[1:])),click,aligned_poses(),exposure_poses()):
    extent=0
    for key,m in entries(parts):
        for corner in itertools.product(*bounds[key]):
            x,y,z=transform(m,corner)
            assert z<12.5, (key,z)
            extent=max(extent,abs(x)*13/(13-z)*96/6.8*2,abs(y)*13/(13-z)*96/6.8*2)
    side=max(512,math.ceil((extent+16)*2/32)*32)
    assert side/2>=extent+15
    max_extent=max(max_extent,extent);max_canvas=max(max_canvas,side);poses+=1
pl=plistlib.loads((ROOT/'Resources/Info.plist').read_bytes())
assert pl['CFBundleExecutable']=='BALI' and pl['LSMinimumSystemVersion']=='12.0'
assert (ROOT/'Resources/BALI.icns').read_bytes()[:4]==b'icns'
assert b'\r' not in (ROOT/'build.sh').read_bytes()
shader=(ROOT/'Resources/BALI.metal').read_text()
assert all(fn in shader for fn in ('meshVertex','chromeFragment','trailVertex','trailFragment','exposureVertex','exposureFragment'))
print(f'PASS: {poses} sampled/interpolated/click/aligned trick/exposure poses at max 96pt × 2. Maximum extent {max_extent:.2f}pt; padded canvas {max_canvas}pt.')
print('All 7 meshes valid, plist and icon valid, build.sh uses LF, shader entry points present.')
print('Asset SHA256:', hashlib.sha256((ROOT/'Resources/motion.json').read_bytes()).hexdigest())
print('This cross-platform test does not compile Swift/Metal or run macOS UI.')
