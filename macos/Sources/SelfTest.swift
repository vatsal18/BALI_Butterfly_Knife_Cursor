import Foundation
import Metal
import simd
import CoreGraphics

func verifyMacAsset(_ asset:MotionData,shaderURL:URL)throws {
    struct Bounds {let low:V3;let high:V3}
    var bounds=[String:Bounds]()
    for (key,values) in asset.meshes {
        var low=V3(repeating:Float.greatestFiniteMagnitude),high=V3(repeating:-Float.greatestFiniteMagnitude)
        for i in stride(from:0,to:values.count,by:6){
            let v=V3(values[i],values[i+1],values[i+2])
            guard v.x.isFinite,v.y.isFinite,v.z.isFinite else{throw NSError(domain:"BALI self-test",code:1)}
            low=simd_min(low,v);high=simd_max(high,v)
        }
        bounds[key]=Bounds(low:low,high:high)
    }
    let a=asset.anchor, anchor=V3(a[0],a[1],a[2])
    let maxScale:Float=96/6.8*2
    var count=0
    var maxExtent:CGFloat=0
    func check(_ p:Parts)throws {
        var extent:CGFloat=0
        for entry in p.entries(){
            guard let bbox=bounds[entry.name] else{throw NSError(domain:"BALI self-test",code:2)}
            for i in 0..<8 {
                let v=V3((i&1)==0 ? bbox.low.x:bbox.high.x,(i&2)==0 ? bbox.low.y:bbox.high.y,(i&4)==0 ? bbox.low.z:bbox.high.z)
                let world=point(entry.transform,v)
                guard world.z<12.5,world.x.isFinite,world.y.isFinite,world.z.isFinite else{throw NSError(domain:"BALI self-test",code:3)}
                let q=project(world,maxScale);extent=max(extent,max(abs(q.x),abs(q.y)))
            }
        }
        let side=max(512,ceil((extent+16)*2/32)*32)
        guard side/2>=extent+15 else{throw NSError(domain:"BALI self-test",code:4)}
        maxExtent=max(maxExtent,extent);count+=1
    }
    for i in asset.routine.indices{
        let p=Pose(asset.routine[i]);try check(Parts(p,anchor:anchor))
        if i+1<asset.routine.count{try check(Parts(p.blended(to:Pose(asset.routine[i+1]),0.5),anchor:anchor))}
    }
    for click in asset.click{try check(Parts(click))}
    // Validate rigid subframe geometry at maximum zoom, including a range of
    // short exposure fractions between moving poses (not a flat blur).
    for i in stride(from:5,to:asset.routine.count,by:5){
        let old=Parts(Pose(asset.routine[i-5]),anchor:anchor)
        let current=Parts(Pose(asset.routine[i]),anchor:anchor)
        for t in [Float(0.15),Float(0.4),Float(0.7),Float(0.9)] {try check(current.exposure(to:old,t))}
    }
    // Verify that the shared setting increases both shutter length and streak
    // fringe, and that zero suppresses blur without disabling streak visibility.
    let (zeroFeather,zeroTail,zeroSoft)=BlurProfile.trail(0,20)
    let (midFeather,midTail,_)=BlurProfile.trail(50,20)
    let (maxFeather,maxTail,_)=BlurProfile.trail(100,20)
    guard zeroFeather==0,zeroTail==0,zeroSoft==0,midFeather>0,midTail>0,
          maxFeather>midFeather,maxTail>midTail,BlurProfile.length(50)==1,
          BlurProfile.length(100)>BlurProfile.length(50),BlurProfile.strength(0)==0
    else{throw NSError(domain:"Blur intensity",code:10)}
    print("PASS: adjustable knife shutter and directional air-streak fringe.")
    // Dynamic gesture state, including scroll+movement and boost transition.
    let engine=MotionEngine(asset)
    let (joined,ratio)=try engine.testSeams()
    for pose in joined {try check(pose)}
    print("PASS: 80 joined clips; seam continuity; fast/slow playback ratio \(ratio).")
    var options=MotionOptions();options.size=96
    engine.reset(0)
    var slowRate=0.0,fastRate=0.0,slowFrames=0,fastFrames=0
    var visited=Set<Int>()
    for i in 0..<1100{
        let t=Double(i)/60
        engine.move(CGPoint(x:200+30*sin(t*8),y:100+20*cos(t*11)),t)
        if i<900 && ((i<450 && i%24==0) || (i>=450 && i%3==0)) {engine.wheel(1,t,options)}
        let f=engine.frame(t,options);try check(f.parts)
        if i>12 && i<900 && engine.testMode != .entry && engine.testMode != .trick {throw NSError(domain:"Continuous scroll interrupted",code:7)}
        if i>100 && i<440 {slowRate += engine.testRate;slowFrames += 1}
        if i>550 && i<890 {fastRate += engine.testRate;fastFrames += 1}
        if i<900 {visited.insert(engine.testClip)}
        if i==1099 && (engine.testMode != .tracking || abs(Double(f.scale)-options.size/6.8)>0.01) {throw NSError(domain:"Scroll did not settle",code:8)}
    }
    guard fastRate/Double(fastFrames)>1.5*slowRate/Double(slowFrames),
          visited.count>=min(4,asset.slots.count)
    else {throw NSError(domain:"Scroll lacks speed response or variation",code:9)}
    print("PASS: 15 seconds of mixed scrolling and movement stayed active, then settled.")
    print("PASS: \(count) model poses at maximum 2x scale; maximum absolute projected extent \(maxExtent) pt.")
    if let device=MTLCreateSystemDefaultDevice(){
        let shader=try String(contentsOf:shaderURL,encoding:.utf8)
        let lib=try device.makeLibrary(source:shader,options:nil)
        for fn in ["meshVertex","chromeFragment","trailVertex","trailFragment","exposureVertex","exposureFragment"]{
            guard lib.makeFunction(name:fn) != nil else{throw NSError(domain:"BALI self-test",code:5)}
        }
        print("PASS: Metal shader compiled and all entry points found.")
    }else{print("SKIP: Metal shader compilation (no Metal GPU on this machine).")}
}
