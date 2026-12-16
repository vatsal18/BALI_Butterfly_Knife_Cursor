import AppKit
import Metal
import MetalKit
import QuartzCore
import simd

final class TransparentMetalView: MTKView {
    override var isOpaque: Bool { false }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}
final class MetalRenderer: NSObject, MTKViewDelegate {
    struct Mesh {
        let buffer:MTLBuffer
        let count:Int
        let lower:V3
        let upper:V3
    }
    // MSL layout: 64 byte matrix, 3 normal-matrix columns and two float4 values.
    struct Uniforms {
        var model:M4
        var n0:SIMD4<Float>
        var n1:SIMD4<Float>
        var n2:SIMD4<Float>
        var viewportOrigin:SIMD4<Float>
        var scaleMetal:SIMD4<Float>
    }
    let device:MTLDevice
    let queue:MTLCommandQueue
    let meshPipeline:MTLRenderPipelineState
    let trailPipeline:MTLRenderPipelineState
    let exposureMeshPipeline:MTLRenderPipelineState
    let exposureCompositePipeline:MTLRenderPipelineState
    private struct ExposureTap {let entries:[Parts.Entry];let weight:Float}
    private var taps=[ExposureTap]()
    private var exposureTextures=[MTLTexture]()
    private var exposureDepth:MTLTexture?
    private var history=[MotionFrame]()
    private struct TrailGPUVertex {let xyAlpha:SIMD4<Float>;let local:SIMD4<Float>;let params:SIMD4<Float>}
    let meshDepth:MTLDepthStencilState
    let trailDepth:MTLDepthStencilState
    let meshes:[String:Mesh]
    var current:MotionFrame?
    var entries:[Parts.Entry]=[]
    init(view:TransparentMetalView,asset:MotionData,shaderURL:URL)throws {
        guard let device=view.device,let queue=device.makeCommandQueue() else {
            throw NSError(domain:"BALI",code:2,userInfo:[NSLocalizedDescriptionKey:"Metal device unavailable"])
        }
        self.device=device;self.queue=queue
        let shader=try String(contentsOf:shaderURL,encoding:.utf8)
        let library=try device.makeLibrary(source:shader,options:nil)
        guard let vert=library.makeFunction(name:"meshVertex"),
              let frag=library.makeFunction(name:"chromeFragment"),
              let tv=library.makeFunction(name:"trailVertex"),
              let tf=library.makeFunction(name:"trailFragment"),
              let ev=library.makeFunction(name:"exposureVertex"),let ef=library.makeFunction(name:"exposureFragment") else {throw NSError(domain:"BALI",code:3,userInfo:[NSLocalizedDescriptionKey:"Could not load Metal shaders"])}
        let vd=MTLVertexDescriptor()
        vd.attributes[0].format = .float3;vd.attributes[0].offset=0;vd.attributes[0].bufferIndex=0
        vd.attributes[1].format = .float3;vd.attributes[1].offset=12;vd.attributes[1].bufferIndex=0
        vd.layouts[0].stride=24;vd.layouts[0].stepFunction = .perVertex
        let p=MTLRenderPipelineDescriptor()
        p.vertexFunction=vert;p.fragmentFunction=frag;p.vertexDescriptor=vd
        p.colorAttachments[0].pixelFormat=view.colorPixelFormat
        p.depthAttachmentPixelFormat=view.depthStencilPixelFormat;p.rasterSampleCount=view.sampleCount
        meshPipeline=try device.makeRenderPipelineState(descriptor:p)
        p.rasterSampleCount=1
        exposureMeshPipeline=try device.makeRenderPipelineState(descriptor:p)
        let e=MTLRenderPipelineDescriptor()
        e.vertexFunction=ev;e.fragmentFunction=ef;e.rasterSampleCount=view.sampleCount
        e.colorAttachments[0].pixelFormat=view.colorPixelFormat;e.depthAttachmentPixelFormat=view.depthStencilPixelFormat
        e.colorAttachments[0].isBlendingEnabled=true
        e.colorAttachments[0].sourceRGBBlendFactor = .one
        e.colorAttachments[0].destinationRGBBlendFactor = .oneMinusSourceAlpha
        e.colorAttachments[0].sourceAlphaBlendFactor = .one
        e.colorAttachments[0].destinationAlphaBlendFactor = .oneMinusSourceAlpha
        exposureCompositePipeline=try device.makeRenderPipelineState(descriptor:e)
        let t=MTLRenderPipelineDescriptor();t.vertexFunction=tv;t.fragmentFunction=tf
        t.colorAttachments[0].pixelFormat=view.colorPixelFormat;t.depthAttachmentPixelFormat=view.depthStencilPixelFormat
        t.rasterSampleCount=view.sampleCount
        t.colorAttachments[0].isBlendingEnabled=true
        t.colorAttachments[0].sourceRGBBlendFactor = .one
        t.colorAttachments[0].destinationRGBBlendFactor = .oneMinusSourceAlpha
        t.colorAttachments[0].sourceAlphaBlendFactor = .one
        t.colorAttachments[0].destinationAlphaBlendFactor = .oneMinusSourceAlpha
        trailPipeline=try device.makeRenderPipelineState(descriptor:t)
        let md=MTLDepthStencilDescriptor();md.depthCompareFunction = .less;md.isDepthWriteEnabled=true
        let td=MTLDepthStencilDescriptor();td.depthCompareFunction = .always;td.isDepthWriteEnabled=false
        guard let meshDepth=device.makeDepthStencilState(descriptor:md),
              let trailDepth=device.makeDepthStencilState(descriptor:td) else {throw NSError(domain:"BALI",code:4)}
        self.meshDepth=meshDepth;self.trailDepth=trailDepth
        var table=[String:Mesh]()
        for (key,values) in asset.meshes {
            let buf=values.withUnsafeBufferPointer { p -> MTLBuffer? in
                guard let base=p.baseAddress else {return nil}
                return device.makeBuffer(bytes:base,length:p.count*MemoryLayout<Float>.stride,options:.storageModeShared)
            }
            guard let buf=buf else {throw NSError(domain:"BALI",code:5,userInfo:[NSLocalizedDescriptionKey:"Mesh allocation failed: "+key])}
            var low=V3(repeating:Float.greatestFiniteMagnitude),high=V3(repeating:-Float.greatestFiniteMagnitude)
            for i in stride(from:0,to:values.count,by:6){
                let v=V3(values[i],values[i+1],values[i+2])
                low=simd_min(low,v);high=simd_max(high,v)
            }
            table[key]=Mesh(buffer:buf,count:values.count/6,lower:low,upper:high)
        }
        meshes=table
        super.init()
    }
    // Bounds include every rigid component including collars and caps. All model
    // points are measured relative to the true cursor, so zoom never changes the hotspot.
    func update(_ frame:MotionFrame)->CGFloat {
        current=frame;entries=frame.parts.entries();taps.removeAll(keepingCapacity:true)
        history.removeAll{frame.timestamp-$0.timestamp>0.07 || frame.timestamp<=$0.timestamp}
        let shutter=0.011*BlurProfile.length(frame.blurIntensity)
        // Match the requested exposure duration with recent real poses; avoid
        // extrapolating large rotations when intensity is raised above 50%.
        let selected=history.reversed().first{frame.timestamp-$0.timestamp>=shutter/0.9} ?? history.first
        if frame.blur,let previous=selected{
            let dt=frame.timestamp-previous.timestamp
            if dt>=0.003 && dt<=0.070{
                let fraction=min(0.9,shutter/dt)
                let distance=frame.parts.projectedMotion(to:previous.parts,scale:frame.scale)*CGFloat(fraction)
                let cap=BlurProfile.cap(frame.blurIntensity,frame.scale)
                if distance>0.85{
                    let samples=clamp(Int(ceil(min(cap,distance)/3.1)),3,8)
                    let strength=Float(BlurProfile.strength(frame.blurIntensity)*smooth(Double((distance-0.85)/(5.5-0.85))))
                    let span=Float(fraction*Double(min(1,cap/distance)))
                    // Oldest first, latest last. All taps have individual depth.
                    for i in stride(from:samples,through:1,by:-1){
                        let t=(Float(i)-0.35)/Float(samples)
                        let parts=frame.parts.exposure(to:previous.parts,t*span)
                        let weight=0.95*strength/Float(samples)*(1-0.5*t)
                        taps.append(ExposureTap(entries:parts.entries(),weight:weight))
                    }
                }
            }
        }
        history.append(frame);if history.count>5{history.removeFirst(history.count-5)}
        var extent:CGFloat=4
        for entry in entries+taps.flatMap({$0.entries}) {
            guard let mesh=meshes[entry.name] else {continue}
            for i in 0..<8 {
                let v=V3((i&1)==0 ? mesh.lower.x:mesh.upper.x,
                         (i&2)==0 ? mesh.lower.y:mesh.upper.y,
                         (i&4)==0 ? mesh.lower.z:mesh.upper.z)
                let p=project(point(entry.transform,v),frame.scale)
                extent=max(extent,max(abs(p.x),abs(p.y)))
            }
        }
        // A generously padded base frame avoids unnecessary resizing at trick speed.
        return max(512,ceil((extent+16)*2/32)*32)
    }
    func mtkView(_ view:MTKView,drawableSizeWillChange size:CGSize) {}
    private func drawMeshes(_ encoder:MTLRenderCommandEncoder,_ pipeline:MTLRenderPipelineState,_ drawEntries:[Parts.Entry],_ scale:Float,_ w:Float,_ h:Float,_ pointW:Float){
        encoder.setRenderPipelineState(pipeline);encoder.setDepthStencilState(meshDepth)
        encoder.setCullMode(.none)
        let pixelScale=w/pointW
        for entry in drawEntries {
            guard let mesh=meshes[entry.name] else {continue}
            let m=entry.transform
            let a=m.columns.0,b=m.columns.1,c=m.columns.2
            let mat=simd_float3x3(columns:(V3(a.x,a.y,a.z),V3(b.x,b.y,b.z),V3(c.x,c.y,c.z)))
            let n=simd_transpose(simd_inverse(mat))
            var uniforms=Uniforms(model:m,n0:SIMD4(n.columns.0.x,n.columns.0.y,n.columns.0.z,0),
                 n1:SIMD4(n.columns.1.x,n.columns.1.y,n.columns.1.z,0),
                 n2:SIMD4(n.columns.2.x,n.columns.2.y,n.columns.2.z,0),
                 viewportOrigin:SIMD4(w,h,w/2,h/2),scaleMetal:SIMD4(scale*pixelScale,entry.metal,0,0))
            encoder.setVertexBuffer(mesh.buffer,offset:0,index:0)
            encoder.setVertexBytes(&uniforms,length:MemoryLayout<Uniforms>.stride,index:1)
            encoder.drawPrimitives(type:.triangle,vertexStart:0,vertexCount:mesh.count)
        }
    }
    private func prepareExposureTextures(_ width:Int,_ height:Int,_ count:Int,_ format:MTLPixelFormat)->Bool{
        if let existing=exposureTextures.first,existing.width==width,existing.height==height,exposureTextures.count>=count,exposureDepth != nil{return true}
        exposureTextures.removeAll();exposureDepth=nil
        let color=MTLTextureDescriptor.texture2DDescriptor(pixelFormat:format,width:width,height:height,mipmapped:false)
        color.usage=[.renderTarget,.shaderRead];color.storageMode = .private
        let depth=MTLTextureDescriptor.texture2DDescriptor(pixelFormat:.depth32Float,width:width,height:height,mipmapped:false)
        depth.usage = .renderTarget;depth.storageMode = .private
        guard let z=device.makeTexture(descriptor:depth) else{return false}
        exposureDepth=z
        for _ in 0..<count {guard let t=device.makeTexture(descriptor:color) else{exposureTextures.removeAll();return false};exposureTextures.append(t)}
        return true
    }
    private func renderExposure(_ command:MTLCommandBuffer,_ frame:MotionFrame,_ w:Float,_ h:Float,_ pointW:Float,_ format:MTLPixelFormat)->Int{
        // Exposure is intentionally soft and can be rendered at reduced resolution
        // on Retina; the current mesh still uses the full native drawable.
        let ew=min(w,max(256,w*0.5)),eh=min(h,max(256,h*0.5))
        guard !taps.isEmpty,prepareExposureTextures(Int(ew),Int(eh),taps.count,format),let depth=exposureDepth else{return 0}
        var rendered=0
        for (i,tap) in taps.enumerated(){
            let pass=MTLRenderPassDescriptor()
            pass.colorAttachments[0].texture=exposureTextures[i];pass.colorAttachments[0].loadAction = .clear;pass.colorAttachments[0].storeAction = .store
            pass.colorAttachments[0].clearColor=MTLClearColorMake(0,0,0,0)
            pass.depthAttachment.texture=depth;pass.depthAttachment.loadAction = .clear;pass.depthAttachment.storeAction = .dontCare;pass.depthAttachment.clearDepth=1
            guard let encoder=command.makeRenderCommandEncoder(descriptor:pass) else{break}
            drawMeshes(encoder,exposureMeshPipeline,tap.entries,frame.scale,ew,eh,pointW)
            encoder.endEncoding();rendered += 1
        }
        return rendered
    }
    func draw(in view:MTKView) {
        guard let frame=current,let drawable=view.currentDrawable,
            let desc=view.currentRenderPassDescriptor,let command=queue.makeCommandBuffer() else{return}
        let w=Float(view.drawableSize.width),h=Float(view.drawableSize.height)
        let pointW=Float(view.bounds.width),pointH=Float(view.bounds.height)
        guard w>0,h>0,pointW>0,pointH>0 else{return}
        let exposureCount=renderExposure(command,frame,w,h,pointW,view.colorPixelFormat)
        guard let encoder=command.makeRenderCommandEncoder(descriptor:desc) else{return}
        // Composite the exposure behind normal air streaks and the sharp model.
        if exposureCount>0{
            encoder.setRenderPipelineState(exposureCompositePipeline);encoder.setDepthStencilState(trailDepth)
            for i in 0..<exposureCount{
                var weight=taps[i].weight
                encoder.setFragmentTexture(exposureTextures[i],index:0)
                encoder.setFragmentBytes(&weight,length:MemoryLayout<Float>.stride,index:0)
                encoder.drawPrimitives(type:.triangle,vertexStart:0,vertexCount:3)
            }
        }
        // Trails use the same screen-relative points as geometry projection, and
        // disappear at the edge so fast cursor moves never produce clipped streaks.
        var vertices=[TrailGPUVertex]()
        func trailPoint(_ x:CGFloat,_ y:CGFloat,_ alpha:Float,_ along:CGFloat,_ across:CGFloat,_ len:CGFloat,_ radius:CGFloat,_ feather:CGFloat,_ tail:CGFloat,_ soft:CGFloat)->TrailGPUVertex{
            let edge=min(CGFloat(pointW)/2-abs(x),CGFloat(pointH)/2-abs(y))
            let fade=Float(clamp(edge/10,0,1))
            return TrailGPUVertex(xyAlpha:SIMD4(Float(x)*2/pointW,-Float(y)*2/pointH,alpha*fade,0),
             local:SIMD4(Float(along),Float(across),Float(len),Float(radius)),params:SIMD4(Float(feather),Float(tail),Float(soft),0))
        }
        for stroke in frame.strokes {
            let dx=stroke.b.x-stroke.a.x,dy=stroke.b.y-stroke.a.y,len=hypot(dx,dy)
            if len<0.01{continue}
            let ux=dx/len,uy=dy/len
            let (feather,tail,soft)=BlurProfile.trail(frame.blur ? frame.blurIntensity:0,len)
            let halo=stroke.radius+feather,head=feather>0 ? stroke.radius:0
            func vertex(_ along:CGFloat,_ side:CGFloat)->TrailGPUVertex{
                let x=stroke.a.x+ux*along-uy*side,y=stroke.a.y+uy*along+ux*side
                return trailPoint(x,y,stroke.opacity,along,side,len,stroke.radius,feather,tail,soft)
            }
            let a0=vertex(-tail,halo),a1=vertex(-tail,-halo),b0=vertex(len+head,halo),b1=vertex(len+head,-halo)
            vertices += [a0,a1,b0,b0,a1,b1]
        }
        if !vertices.isEmpty,let buf=vertices.withUnsafeBufferPointer({p -> MTLBuffer? in
            guard let base=p.baseAddress else{return nil}
            return device.makeBuffer(bytes:base,length:p.count*MemoryLayout<TrailGPUVertex>.stride,options:.storageModeShared)
        }) {
            encoder.setRenderPipelineState(trailPipeline);encoder.setDepthStencilState(trailDepth)
            encoder.setVertexBuffer(buf,offset:0,index:0);encoder.drawPrimitives(type:.triangle,vertexStart:0,vertexCount:vertices.count)
        }
        drawMeshes(encoder,meshPipeline,entries,frame.scale,w,h,pointW)
        encoder.endEncoding();command.present(drawable);command.commit()
    }
}

