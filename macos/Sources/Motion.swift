import Foundation
import simd
import CoreGraphics

typealias V3 = SIMD3<Float>
typealias M4 = simd_float4x4
typealias Q = simd_quatf
let identity = matrix_identity_float4x4
func clamp<T: Comparable>(_ n: T,_ lo: T,_ hi: T) -> T { min(max(n,lo),hi) }
func smooth(_ n: Double) -> Double { let t=clamp(n,0,1); return t*t*(3-2*t) }
func mix(_ a: Float,_ b: Float,_ t: Float) -> Float { a+(b-a)*t }
func rad(_ degrees: Float) -> Float { degrees * .pi / 180 }
func quat(_ angle: Float,_ axis: V3) -> Q { Q(angle:rad(angle),axis:axis) }
func rot(_ x: Float,_ y: Float,_ z: Float) -> Q {
    (quat(z,V3(0,0,1))*quat(x,V3(1,0,0))*quat(y,V3(0,1,0))).normalized
}
func translate(_ x: Float,_ y: Float,_ z: Float) -> M4 {
    var m=identity; m.columns.3=SIMD4(x,y,z,1); return m
}
func scale3(_ x: Float,_ y: Float,_ z: Float) -> M4 {
    M4(diagonal: SIMD4(x,y,z,1))
}
func point(_ m: M4,_ v: V3) -> V3 { let r=m*SIMD4(v.x,v.y,v.z,1); return V3(r.x,r.y,r.z) }
func project(_ p: V3,_ scale: Float) -> CGPoint {
    let factor=13/max(0.5,13-p.z)*scale
    return CGPoint(x: CGFloat(p.x*factor), y: CGFloat(p.y*factor))
}
func matrix(_ a: [Float]) -> M4 {
    M4(columns:(SIMD4(a[0],a[1],a[2],a[3]), SIMD4(a[4],a[5],a[6],a[7]),
                SIMD4(a[8],a[9],a[10],a[11]), SIMD4(a[12],a[13],a[14],a[15])))
}

struct MotionData: Decodable {
    struct Slot: Decodable { let name: String; let start: Double; let length: Double; let bridge: Double }
    let meshes: [String:[Float]]
    let routinePeriod: Double
    let basePeriod: Double
    let slots: [Slot]
    let anchor: [Float]
    let routine: [[Float]]
    let click: [[[Float]]]

    static func load(from url: URL) throws -> MotionData {
        let d=try JSONDecoder().decode(Self.self,from:Data(contentsOf:url))
        let required=["blade","handle","side","pivot","cap","stud","collar"]
        guard d.anchor.count==3, d.routine.count>1, d.routine.allSatisfy({$0.count==6}), d.click.count>1,
              d.click.allSatisfy({$0.count==3 && $0.allSatisfy({$0.count==16})}),
              !d.slots.isEmpty, d.routinePeriod>0, d.basePeriod>0,
              required.allSatisfy({ k in let a=d.meshes[k] ?? []; return !a.isEmpty && a.count%18==0 })
        else { throw NSError(domain:"BALI",code:1,userInfo:[NSLocalizedDescriptionKey:"Invalid motion asset"]) }
        return d
    }
}
struct Pose {
    var q: Q; var l: Float; var r: Float
    static let rest=Pose(q:rot(20,-33,-32),l:9,r:-9)
    init(q: Q,l: Float,r: Float) { self.q=q; self.l=l; self.r=r }
    init(_ a: [Float]) { q=Q(ix:a[1],iy:a[2],iz:a[3],r:a[0]).normalized;l=a[4];r=a[5] }
    func blended(to p:Pose,_ progress:Double) -> Pose {
        let t=Float(clamp(progress,0,1))
        return Pose(q:simd_slerp(q,p.q,t),l:mix(l,p.l,t),r:mix(r,p.r,t))
    }
}
struct Parts {
    var blade:M4; var left:M4; var right:M4
    init(blade:M4,left:M4,right:M4) { self.blade=blade; self.left=left; self.right=right }
    init(_ p:Pose,anchor:V3) {
        let r=M4(p.q), shift=anchor-point(r,V3(0,3.38,0))
        let b=translate(shift.x,shift.y,shift.z)*r
        blade=b
        left=b*translate(-0.43,3.38,0)*M4(quat(p.l,V3(0,0,1)))
        right=b*translate(0.43,3.38,0)*M4(quat(p.r,V3(0,0,1)))
    }
    init(_ a:[[Float]]) { blade=matrix(a[0]);left=matrix(a[1]);right=matrix(a[2]) }
    // Subframe exposure uses proper quaternion rotation and translation for
    // each rigid 3D part rather than stretching its projected silhouette.
    func exposure(to old:Parts,_ t:Float)->Parts {
        func interpolate(_ a:M4,_ b:M4)->M4{
            func orientation(_ m:M4)->Q{
                let x=m.columns.0,y=m.columns.1,z=m.columns.2
                let basis=simd_float3x3(columns:(simd_normalize(V3(x.x,x.y,x.z)),simd_normalize(V3(y.x,y.y,y.z)),simd_normalize(V3(z.x,z.y,z.z))))
                return Q(basis).normalized
            }
            var out=M4(simd_slerp(orientation(a),orientation(b),t))
            out.columns.3=a.columns.3+(b.columns.3-a.columns.3)*t;out.columns.3.w=1
            return out
        }
        return Parts(blade:interpolate(blade,old.blade),left:interpolate(left,old.left),right:interpolate(right,old.right))
    }
    func projectedMotion(to old:Parts,scale:Float)->CGFloat{
        var maxDistance:CGFloat=0
        for (a,b) in [(blade,old.blade),(left,old.left),(right,old.right)]{
            for v in [V3(0,0,0),V3(0,1.7,0),V3(0,3.38,0),V3(-0.5,1.7,0),V3(0.5,1.7,0)]{
                let p=project(point(a,v),scale),q=project(point(b,v),scale)
                maxDistance=max(maxDistance,hypot(p.x-q.x,p.y-q.y))
            }
        }
        return maxDistance
    }
    struct Entry { let name:String; let transform:M4; let metal:Float }
    func entries() -> [Entry] {
        var e=[Entry(name:"blade",transform:blade,metal:0)]
        for h in [left,right] {
            for sign in [Float(-1),Float(1)] {
                let plate=h*translate(0,0,sign*0.247)*scale3(1,1,0.31)
                e.append(Entry(name:"handle",transform:plate,metal:0))
                e.append(Entry(name:"side",transform:plate,metal:1))
                e.append(Entry(name:"pivot",transform:h*translate(0,0,sign*0.345),metal:0))
                e.append(Entry(name:"cap",transform:h*translate(0,0,sign*0.411),metal:3))
                e.append(Entry(name:"stud",transform:h*translate(0,3.03,sign*0.33),metal:2))
            }
            e.append(Entry(name:"collar",transform:h,metal:1))
            e.append(Entry(name:"collar",transform:h*translate(0,2.94,0)*scale3(1,1,0.88),metal:1))
        }
        return e
    }
}

enum BlurProfile {
    static let defaultLevel=50.0
    static func level(_ n:Double)->Double{clamp(n,0,100)}
    static func length(_ n:Double)->Double{0.25+1.5*level(n)/100}
    static func strength(_ n:Double)->Double{min(1.5,level(n)/50)}
    static func cap(_ n:Double,_ scale:Float)->CGFloat{
        min(42,min(26,13+CGFloat(scale)*0.5)*CGFloat(length(n)))
    }
    // Same analytic directional fringe model as Windows.
    static func trail(_ n:Double,_ speed:CGFloat)->(CGFloat,CGFloat,CGFloat){
        let soft=CGFloat(strength(n)*smooth(Double((speed-0.8)/(12-0.8))))
        return (min(4,soft*(0.55+speed*0.075)),min(18,soft*speed*0.60),soft)
    }
}
struct MotionOptions {
    var size:Double=68
    var response:Double=86
    var blurIntensity:Double=BlurProfile.defaultLevel
    var scroll=true, boost=true, click=true, fold=true, trails=true, blur=true, idle=false
}
struct AirStroke {
    let a:CGPoint
    let b:CGPoint
    let opacity:Float
    let radius:CGFloat
}
struct MotionFrame {
    let parts:Parts
    let scale:Float
    let strokes:[AirStroke]
    let blur:Bool
    let blurIntensity:Double
    let timestamp:Double
}

// Timestamped intensity envelope, measured in normalized scroll detents.
final class ScrollTempo {
    private var energy=0.0, lastPulse = -1e9, cadence=0.18
    private(set) var rate=0.72
    var grace:Double { clamp(0.35+1.3*cadence,0.52,0.85) }
    func reset(){ energy=0;lastPulse = -1e9;cadence=0.18;rate=0.72 }
    func pulse(_ ticks:Double,_ time:Double){
        guard ticks.isFinite,abs(ticks)>0 else{return}
        let t=max(lastPulse,time), gap=t-lastPulse
        energy *= exp(-min(gap,5)/0.18)
        if gap>=0.025 && gap<=0.8 {cadence=0.65*cadence+0.35*gap}
        energy=min(7,energy+min(6,abs(ticks)));lastPulse=t
    }
    func update(_ now:Double,_ dt:Double)->Double{
        let live=energy*exp(-max(0,now-lastPulse)/0.18)
        let target=clamp(0.48+0.49*live,0.48,2.65)
        rate += (target-rate)*(1-exp(-max(0,dt)/0.105));return rate
    }
}
final class MotionEngine {
    enum Mode: Equatable { case tracking, entry, trick, settle, click }
    let asset:MotionData
    let anchor:V3
    private var mode:Mode = .tracking
    private var pose=Pose.rest, seed=Pose.rest
    private var deadline:Double=0, lastWheel:Double = -1000
    private let tempo=ScrollTempo()
    private var rng:UInt32=0x8A5CB731
    private var clip=0, previousClip = -1, clipDir=1, wheelDir=1
    private var travel=0.0, clipDL:Float=0, clipDR:Float=0
    private var alignment=Q(ix:0,iy:0,iz:0,r:1), clipReady=false
    private var transition:Double=0, clickAt:Double=0, lastFrame:Double=0
    private var lastMotion:Double = -1000, lastMove:Double = -1000
    private var vx:Double=0, vy:Double=0, zoom:Double=1, zoomFrom:Double=1, zoomTarget:Double=1
    private var zoomStart:Double=0, zoomDuration:Double=0.115
    private var pointer=CGPoint.zero, seen=false, held=false, folded=false
    private var burst=0, idleDue:Double=Double.greatestFiniteMagnitude
    private var paths=[[(CGPoint,Double)]](repeating:[],count:3)
    init(_ asset:MotionData) { self.asset=asset; anchor=V3(asset.anchor[0],asset.anchor[1],asset.anchor[2]) }
    func reset(_ now:Double) {
        mode = .tracking;pose = .rest;seed = .rest;deadline=0;lastWheel = -1000;clipReady=false;previousClip = -1;tempo.reset()
        zoom=1;zoomFrom=1;zoomTarget=1;zoomStart=now;burst=0;held=false;folded=false
        vx=0;vy=0;seen=false;lastFrame=now;idleDue=now+5;clearPaths()
    }
    private func wrap(_ p:Double)->Double {
        let r=p.truncatingRemainder(dividingBy:asset.routinePeriod)
        return r<0 ? r+asset.routinePeriod:r
    }
    private func sample(_ p:Double) -> Pose {
        let f=wrap(p)*Double(asset.routine.count-1)/asset.routinePeriod
        let i=clamp(Int(f),0,asset.routine.count-2)
        return Pose(asset.routine[i]).blended(to:Pose(asset.routine[i+1]),f-Double(i))
    }
    // Every captured motion starts exactly at the previous clip's final
    // orientation. Reorienting the whole clip preserves real 3D articulation.
    private func nextRandom()->UInt32 {
        rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return rng
    }
    private func beginClip(_ index:Int,_ direction:Int,_ from:Pose){
        previousClip=clipReady ? clip : -1;clip=index;clipDir=direction;travel=0
        let slot=asset.slots[clip],first=sample(slot.start+(clipDir<0 ? slot.length:0))
        alignment=(from.q*first.q.inverse).normalized
        clipDL=from.l-first.l;clipDR=from.r-first.r;clipReady=true
    }
    private func clipPose()->Pose {
        let slot=asset.slots[clip]
        let p=sample(slot.start+(clipDir>0 ? travel:slot.length-travel))
        let fade=Float(1-smooth(travel/0.11))
        return Pose(q:(alignment*p.q).normalized,l:p.l+clipDL*fade,r:p.r+clipDR*fade)
    }
    private func chooseClip()->Int{
        var choices=asset.slots.indices.filter{$0 != clip && $0 != previousClip}
        if choices.isEmpty {choices=asset.slots.indices.filter{$0 != clip}}
        guard !choices.isEmpty else{return clip}
        return choices[Int(nextRandom()%UInt32(choices.count))]
    }
    private func chooseDirection()->Int {nextRandom()%5==0 ? -wheelDir:wheelDir}
    private func advanceClip(_ amount:Double,_ stopAtBoundary:Bool)->(Pose,Bool){
        var left=amount, boundary=false, result=clipPose()
        while left>1e-8 {
            let remaining=max(0,asset.slots[clip].length-travel),take=min(left,remaining)
            travel += take;left -= take;result=clipPose()
            if remaining-take<=1e-8 {
                boundary=true
                if stopAtBoundary {break}
                let next=chooseClip(),dir=chooseDirection()
                beginClip(next,dir,result)
            }
        }
        return (result,boundary)
    }
    private func beginFlow(_ now:Double,_ direction:Int){
        wheelDir=direction;seed=pose
        let next=clipReady ? chooseClip():0
        beginClip(next,wheelDir,pose);mode = .entry;transition=now;folded=false
    }
    // Deterministic test hooks: pose, speed, clip ID and mode.
    var testMode:Mode {mode}
    var testRate:Double {tempo.rate}
    var testClip:Int {clip}
    func testSeams() throws -> ([Parts],Double) {
        let slow=ScrollTempo(),fast=ScrollTempo()
        var sumSlow=0.0,sumFast=0.0
        for i in 0..<600 {
            let t=Double(i)/120
            if i%48==0 {slow.pulse(1,t)}
            if i%6==0 {fast.pulse(1,t)}
            let a=slow.update(t,1/120),b=fast.update(t,1/120)
            if i>=120 {sumSlow += a;sumFast += b}
        }
        guard sumFast>sumSlow*1.6 else{throw NSError(domain:"Scroll acceleration",code:1)}
        let peak=fast.rate
        for i in 600..<720 {_=fast.update(Double(i)/120,1/120)}
        guard fast.rate<peak*0.75 else{throw NSError(domain:"Scroll decay",code:2)}
        clipReady=false;previousClip = -1;wheelDir=1;beginClip(0,1,.rest)
        var order=[Int](),parts=[Parts](),reverse=0
        for _ in 0..<80 {
            let old=clip;travel=asset.slots[clip].length
            let end=clipPose(),next=chooseClip(),direction=chooseDirection()
            guard next != old || asset.slots.count==1 else{throw NSError(domain:"Repeated trick",code:3)}
            if direction<0 {reverse += 1}
            beginClip(next,direction,end)
            let start=clipPose()
            guard abs(simd_dot(end.q.vector,start.q.vector))>0.99999,
                  abs(end.l-start.l)<0.0001,abs(end.r-start.r)<0.0001
            else{throw NSError(domain:"Trick seam",code:4)}
            order.append(next)
            for j in 0...12 {
                travel=asset.slots[clip].length*Double(j)/12
                parts.append(Parts(clipPose(),anchor:anchor))
            }
        }
        guard Set(order).count>=min(4,asset.slots.count),reverse>0,
              (4..<order.count).contains(where:{order[$0] != order[$0%4]})
        else{throw NSError(domain:"Trick variety",code:5)}
        reset(0)
        return (parts,sumFast/sumSlow)
    }
    private func setZoom(_ n:Double,_ now:Double) {
        guard n != zoomTarget else { return }
        zoomFrom=zoom;zoomTarget=n;zoomStart=now;zoomDuration=n>zoom ? 0.115:0.205
    }
    func move(_ p:CGPoint,_ now:Double) {
        if seen {
            let dx=Double(p.x-pointer.x),dy=Double(pointer.y-p.y)
            if hypot(dx,dy)>0.35 {
                lastMotion=now;idleDue=now+5
                if now<=deadline { deadline=max(deadline,lastWheel+0.78) }
                let dt=clamp(now-lastMove,0.005,0.15)
                vx=clamp(0.12*vx+0.88*dx/dt,-2200,2200)
                vy=clamp(0.12*vy+0.88*dy/dt,-2200,2200);lastMove=now
            }
        } else { seen=true;lastMove=now;idleDue=now+5 }
        pointer=p
    }
    func wheel(_ delta:Double,_ now:Double,_ opt:MotionOptions,precise:Bool=false) {
        guard opt.scroll,delta.isFinite,abs(delta)>0.0001 else {return}
        let running=mode == .entry || mode == .trick
        let same=(running || mode == .settle) && now<=deadline
        if !same && !running && mode != .settle {tempo.reset();burst=0;clipReady=false}
        // Precise trackpad input is measured in pixels; wheel input in detents.
        tempo.pulse(delta/(precise ? 14:1),now);wheelDir=delta<0 ? -1:1
        let grace=now-lastMotion<=0.18 ? max(0.78,tempo.grace):tempo.grace
        burst=(same || running) ? max(1,burst)+1:1
        lastWheel=now;idleDue=now+6.5;deadline=now+grace
        if burst>=2 && opt.boost {setZoom(2,now)}
        if !running {beginFlow(now,wheelDir)}
    }
    func button(pressed:Bool,click:Bool,now:Double,opt:MotionOptions) {
        held=pressed
        if !pressed && click && opt.click {tempo.reset();clipReady=false;mode = .click;clickAt=now;folded=false;idleDue=now+6.5 }
    }
    func fold(_ opt:MotionOptions) { if opt.fold {folded.toggle();mode = .tracking;clipReady=false;tempo.reset()} }
    private func clearPaths() { for i in paths.indices { paths[i].removeAll(keepingCapacity:true) } }
    func frame(_ now:Double,_ opt:MotionOptions) -> MotionFrame {
        let dt=lastFrame>0 ? clamp(now-lastFrame,0,0.10):1/60;lastFrame=now
        if !opt.scroll && (mode == .entry || mode == .trick || mode == .settle) {mode = .tracking;deadline=0;clipReady=false;tempo.reset()}
        if (!opt.boost || now>=deadline) && zoomTarget>1 { setZoom(1,now) }
        zoom=zoomFrom+(zoomTarget-zoomFrom)*smooth((now-zoomStart)/zoomDuration)
        if mode == .tracking && opt.idle && !held && !folded && now>idleDue {
            tempo.reset();clipReady=false;beginFlow(now,1);deadline=now+0.32;idleDue=now+8
        }
        let active=mode != .tracking
        var parts=Parts(pose,anchor:anchor)
        switch mode {
        case .entry,.trick:
            let released=now>=deadline,rate=tempo.update(now,dt)
            let releaseProgress=released ? smooth((now-deadline)/0.24):0
            let step=dt*rate*(0.84+opt.response/100*0.24)*(1-0.76*releaseProgress)
            let (target,boundary)=advanceClip(step,released)
            if mode == .entry {
                let u=smooth((now-transition)/0.11);pose=seed.blended(to:target,u)
                if u>=1 {mode = .trick}
            } else {pose=target}
            if released && (boundary || now-deadline>=0.24) {seed=pose;mode = .settle;transition=now}
            parts=Parts(pose,anchor:anchor)
        case .settle:
            let u=smooth((now-transition)/0.235);pose=seed.blended(to:.rest,u)
            if u>=1 {mode = .tracking;clipReady=false;tempo.reset()};parts=Parts(pose,anchor:anchor)
        case .click:
            let t=clamp((now-clickAt)/0.24,0,1)
            let i=clamp(Int((t*Double(asset.click.count-1)).rounded()),0,asset.click.count-1)
            parts=Parts(asset.click[i]);if t>=1 {mode = .tracking;pose = .rest}
        case .tracking:
            if now-lastMove>0.018 {let decay=exp(-dt*19);vx*=decay;vy*=decay}
            let target=Pose(q:rot(Float(20+clamp(vy/68,-20,20)-(held ? 12:0)),
                                  Float(-33+clamp(-vx/60,-24,24)),Float(-32+clamp(-vx/120,-9,9))),
                            l:folded ? 161:Float(clamp(9+vx/140+vy/220,6,28)+(held ? 14:0)),
                            r:folded ? -161:Float(clamp(-9+vx/140-vy/220,-28,-6)-(held ? 12:0)))
            pose=pose.blended(to:target,1-exp(-dt*35));parts=Parts(pose,anchor:anchor)
        }
        let scale=Float(opt.size/6.8*zoom)
        var strokes=[AirStroke]()
        if active && opt.trails {
            let endpoints=[point(parts.blade,V3(0,0.02,0)),point(parts.left,V3(0,3.21,0)),point(parts.right,V3(0,3.21,0))]
            for i in paths.indices {
                let p=project(endpoints[i],scale)
                paths[i].append((CGPoint(x:pointer.x+p.x,y:pointer.y-p.y),now))
                paths[i].removeAll{now-$0.1>0.095}
                if paths[i].count>18 {paths[i].removeFirst(paths[i].count-18)}
                guard paths[i].count>=2 else {continue}
                for j in 1..<paths[i].count {
                    let a=paths[i][j-1], b=paths[i][j]
                    let dx=b.0.x-a.0.x,dy=b.0.y-a.0.y, length2=dx*dx+dy*dy
                    if length2<0.7 || length2>10000 {continue}
                    strokes.append(AirStroke(a:CGPoint(x:a.0.x-pointer.x,y:pointer.y-a.0.y),
                         b:CGPoint(x:b.0.x-pointer.x,y:pointer.y-b.0.y),
                         opacity:Float(clamp(1-(now-b.1)/0.095,0,1)*0.8),radius:CGFloat(0.7*zoom)))
                }
            }
        } else {clearPaths()}
        return MotionFrame(parts:parts,scale:scale,strokes:strokes,blur:active && opt.blur && opt.blurIntensity>0,blurIntensity:BlurProfile.level(opt.blurIntensity),timestamp:now)
    }
}


