import AppKit
import SwiftUI
import MetalKit
import QuartzCore
import Darwin

final class Settings: ObservableObject {
    @Published var options:MotionOptions { didSet { persist() } }
    @Published var enabled:Bool { didSet { persist() } }
    private let store=UserDefaults.standard
    init(){
        let defaults=UserDefaults.standard
        defaults.register(defaults:["size":68.0,"response":86.0,"scroll":true,"boost":true,
          "click":true,"fold":true,"trails":true,"blur":true,"blurIntensity":BlurProfile.defaultLevel,"idle":false,"enabled":false])
        var o=MotionOptions()
        o.size=clamp(defaults.double(forKey:"size"),44,96);o.response=clamp(defaults.double(forKey:"response"),0,100)
        o.scroll=defaults.bool(forKey:"scroll");o.boost=defaults.bool(forKey:"boost");o.click=defaults.bool(forKey:"click")
        o.fold=defaults.bool(forKey:"fold");o.trails=defaults.bool(forKey:"trails");o.blur=defaults.bool(forKey:"blur");o.blurIntensity=BlurProfile.level(defaults.double(forKey:"blurIntensity"));o.idle=defaults.bool(forKey:"idle")
        options=o;enabled=defaults.bool(forKey:"enabled")
    }
    private func persist(){
        store.set(options.size,forKey:"size");store.set(options.response,forKey:"response")
        store.set(options.scroll,forKey:"scroll");store.set(options.boost,forKey:"boost")
        store.set(options.click,forKey:"click");store.set(options.fold,forKey:"fold")
        store.set(options.trails,forKey:"trails");store.set(options.blur,forKey:"blur");store.set(options.blurIntensity,forKey:"blurIntensity");store.set(options.idle,forKey:"idle");store.set(enabled,forKey:"enabled")
    }
}
struct SettingsView: View {
    @ObservedObject var settings:Settings
    let quit:()->Void
    var body:some View {
        VStack(alignment:.leading,spacing:18){
            HStack(alignment:.center){
                VStack(alignment:.leading,spacing:3){
                    Text("BALI").font(.system(size:27,weight:.bold,design:.rounded))
                    Text("Kinetic cursor for macOS").font(.subheadline).foregroundColor(.secondary)
                }
                Spacer()
                Toggle("Enable BALI",isOn:$settings.enabled).toggleStyle(.switch)
            }
            HStack(alignment:.top,spacing:18){
                VStack(alignment:.leading,spacing:13){
                    Text("Appearance").font(.headline)
                    HStack {Text("Cursor size");Spacer();Text("\(Int(settings.options.size)) pt").foregroundColor(.secondary).monospacedDigit()}
                    Slider(value:$settings.options.size,in:44...96,step:1)
                    Toggle("Air streaks",isOn:$settings.options.trails).toggleStyle(.switch)
                    Toggle("Motion blur",isOn:$settings.options.blur).toggleStyle(.switch)
                    HStack {Text("Blur intensity");Spacer();Text("\(Int(settings.options.blurIntensity))%").foregroundColor(.secondary).monospacedDigit()}
                    Slider(value:$settings.options.blurIntensity,in:0...100,step:1).disabled(!settings.options.blur)
                    Text("Applies to the knife and air streaks.").font(.caption).foregroundColor(.secondary)
                    Text("Air streaks appear only during deliberate tricks.").font(.caption).foregroundColor(.secondary)
                }.frame(maxWidth:.infinity,alignment:.leading).padding(16)
                 .background(RoundedRectangle(cornerRadius:12).fill(Color.secondary.opacity(0.09)))
                VStack(alignment:.leading,spacing:13){
                    Text("Motion").font(.headline)
                    HStack{Text("Response");Spacer();Text(settings.options.response>75 ? "Snappy":settings.options.response<35 ? "Loose":"Balanced").foregroundColor(.secondary)}
                    Slider(value:$settings.options.response,in:0...100,step:1)
                    Toggle("Scroll tricks",isOn:$settings.options.scroll).toggleStyle(.switch)
                    Toggle("Zoom in during scroll tricks",isOn:$settings.options.boost).toggleStyle(.switch).disabled(!settings.options.scroll)
                    Text("2× size during continuous scrolling.").font(.caption).foregroundColor(.secondary)
                    Toggle("Click animation",isOn:$settings.options.click).toggleStyle(.switch)
                    Toggle("Right-click fold",isOn:$settings.options.fold).toggleStyle(.switch)
                    Toggle("Idle tricks",isOn:$settings.options.idle).toggleStyle(.switch)
                }.frame(maxWidth:.infinity,alignment:.leading).padding(16)
                 .background(RoundedRectangle(cornerRadius:12).fill(Color.secondary.opacity(0.09)))
            }
            Text("The standard macOS pointer remains visible. BALI's 3D visual layer never receives mouse input. Pause or quit using the menu bar item.").font(.caption).foregroundColor(.secondary).fixedSize(horizontal:false,vertical:true)
            HStack{
                Button("Reset defaults"){settings.options=MotionOptions()}
                Spacer()
                Button("Quit BALI",action:quit)
            }
        }.padding(22).frame(width:640)
    }
}
final class CursorPanel:NSPanel {
    override var canBecomeKey:Bool{false}
    override var canBecomeMain:Bool{false}
    override func constrainFrameRect(_ frameRect:NSRect,to screen:NSScreen?)->NSRect{frameRect}
}
final class AppDelegate:NSObject,NSApplicationDelegate {
    private let settings=Settings()
    private var engine:MotionEngine?, renderer:MetalRenderer?, metalView:TransparentMetalView?, panel:CursorPanel?
    private var timer:Timer?,globalMonitor:Any?, localMonitor:Any?
    private var status:NSStatusItem?,toggleItem:NSMenuItem?,settingsWindow:NSWindow?
    private var lastEnabled=false,canvasSide:CGFloat=512
    private var down:CGPoint?,dragged=false
    private var lastLocation=CGPoint(x:Double.greatestFiniteMagnitude,y:Double.greatestFiniteMagnitude)
    func applicationDidFinishLaunching(_ notification:Notification) {
        NSApp.setActivationPolicy(.accessory)
        createMenu()
        do {
            guard let assetURL=Bundle.main.url(forResource:"motion",withExtension:"json"),
                  let shaderURL=Bundle.main.url(forResource:"BALI",withExtension:"metal"),
                  let device=MTLCreateSystemDefaultDevice() else{
                throw NSError(domain:"BALI",code:6,userInfo:[NSLocalizedDescriptionKey:"Resources or a Metal-capable GPU are unavailable."])
            }
            let asset=try MotionData.load(from:assetURL);engine=MotionEngine(asset)
            let view=TransparentMetalView(frame:NSRect(x:0,y:0,width:canvasSide,height:canvasSide),device:device)
            view.colorPixelFormat = .bgra8Unorm;view.depthStencilPixelFormat = .depth32Float
            view.clearColor=MTLClearColorMake(0,0,0,0);view.clearDepth=1
            view.sampleCount=device.supportsTextureSampleCount(4) ? 4:1
            view.isPaused=true;view.enableSetNeedsDisplay=false;view.framebufferOnly=true
            view.wantsLayer=true;view.layer?.isOpaque=false;view.layer?.backgroundColor=NSColor.clear.cgColor
            if let layer=view.layer as? CAMetalLayer{layer.isOpaque=false}
            let r=try MetalRenderer(view:view,asset:asset,shaderURL:shaderURL)
            view.delegate=r;renderer=r;metalView=view
            let p=CursorPanel(contentRect:NSRect(x:0,y:0,width:canvasSide,height:canvasSide),
             styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
            p.isOpaque=false;p.backgroundColor = .clear;p.hasShadow=false;p.isReleasedWhenClosed=false
            p.hidesOnDeactivate=false;p.ignoresMouseEvents=true;p.acceptsMouseMovedEvents=false
            p.level = .statusBar
            p.collectionBehavior=[.canJoinAllSpaces,.fullScreenAuxiliary,.stationary,.ignoresCycle]
            p.contentView=view;panel=p
            let mask:NSEvent.EventTypeMask=[.scrollWheel,.leftMouseDown,.leftMouseUp,.rightMouseUp,.leftMouseDragged]
            globalMonitor=NSEvent.addGlobalMonitorForEvents(matching:mask){[weak self] event in self?.observe(event)}
            // Observe events in BALI's own settings without altering any NSEvent.
            localMonitor=NSEvent.addLocalMonitorForEvents(matching:mask){[weak self] event in self?.observe(event);return event}
            let timer=Timer(timeInterval:1/60,repeats:true){[weak self] _ in self?.tick()}
            timer.tolerance=0.002;RunLoop.main.add(timer,forMode:.common);self.timer=timer
            if !settings.enabled {showSettings()}
        }catch{
            settings.enabled=false;let alert=NSAlert();alert.messageText="BALI could not start";alert.informativeText=error.localizedDescription
            alert.addButton(withTitle:"OK");alert.runModal();NSApp.terminate(nil)
        }
    }
    private func createMenu(){
        let item=NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength)
        item.button?.title="BALI"
        let menu=NSMenu()
        let toggle=NSMenuItem(title:"Enable BALI",action:#selector(toggleEnabled),keyEquivalent:"");toggle.target=self;menu.addItem(toggle);toggleItem=toggle
        let settings=NSMenuItem(title:"Settings…",action:#selector(showSettings),keyEquivalent:",");settings.target=self;menu.addItem(settings)
        menu.addItem(NSMenuItem.separator())
        let quit=NSMenuItem(title:"Quit BALI",action:#selector(quitApp),keyEquivalent:"q");quit.target=self;menu.addItem(quit)
        item.menu=menu;status=item
    }
    @objc private func toggleEnabled(){settings.enabled.toggle()}
    @objc private func quitApp(){NSApp.terminate(nil)}
    @objc private func showSettings(){
        if settingsWindow==nil {
            let win=NSWindow(contentRect:NSRect(x:0,y:0,width:640,height:500),styleMask:[.titled,.closable,.miniaturizable],backing:.buffered,defer:false)
            win.title="BALI Settings";win.isReleasedWhenClosed=false
            let controller=NSHostingController(rootView:SettingsView(settings:settings,quit:{NSApp.terminate(nil)}))
            win.contentViewController=controller;win.center();settingsWindow=win
        }
        NSApp.activate(ignoringOtherApps:true);settingsWindow?.makeKeyAndOrderFront(nil)
    }
    private func observe(_ event:NSEvent){
        guard settings.enabled,let engine=engine else{return}
        let pos=NSEvent.mouseLocation,now=ProcessInfo.processInfo.systemUptime
        engine.move(pos,now)
        switch event.type{
        case .scrollWheel:
            let y=Double(event.scrollingDeltaY),x=Double(event.scrollingDeltaX)
            // Trackpads and wheel mice both generate scroll pulses; never consume any event.
            engine.wheel(abs(y)>abs(x) ? y:x,now,settings.options,precise:event.hasPreciseScrollingDeltas)
        case .leftMouseDown:down=pos;dragged=false;engine.button(pressed:true,click:false,now:now,opt:settings.options)
        case .leftMouseDragged:if let d=down, hypot(pos.x-d.x,pos.y-d.y)>6{dragged=true}
        case .leftMouseUp:
            let clicked=down.map{!dragged && hypot(pos.x-$0.x,pos.y-$0.y)<=6} ?? false
            down=nil;engine.button(pressed:false,click:clicked,now:now,opt:settings.options)
        case .rightMouseUp:engine.fold(settings.options)
        default:break
        }
    }
    private func tick(){
        guard let engine=engine,let panel=panel,let renderer=renderer,let view=metalView else{return}
        toggleItem?.title=settings.enabled ? "Pause BALI":"Enable BALI"
        let now=ProcessInfo.processInfo.systemUptime
        if !settings.enabled {
            if lastEnabled {panel.orderOut(nil);engine.reset(now);lastEnabled=false;down=nil}
            return
        }
        let loc=NSEvent.mouseLocation
        if !lastEnabled {
            engine.reset(now);lastEnabled=true;lastLocation=CGPoint(x:Double.greatestFiniteMagnitude,y:Double.greatestFiniteMagnitude)
        }
        // AppKit's native hit-testing excludes windows that ignore mouse events.
        // Explicitly pause if that attribute has been changed unexpectedly.
        guard panel.ignoresMouseEvents else{settings.enabled=false;panel.orderOut(nil);return}
        engine.move(loc,now)
        if let d=down,hypot(loc.x-d.x,loc.y-d.y)>6{dragged=true}
        let frame=engine.frame(now,settings.options)
        let required=renderer.update(frame)
        // Grow before drawing when necessary. Keep a generous frame at rest and
        // during animation to avoid changing the actual pointer position.
        if required != canvasSide {
            canvasSide=required
            panel.setContentSize(NSSize(width:canvasSide,height:canvasSide))
            view.frame=NSRect(x:0,y:0,width:canvasSide,height:canvasSide)
            lastLocation=CGPoint(x:Double.greatestFiniteMagnitude,y:Double.greatestFiniteMagnitude)
        }
        if loc != lastLocation{
            panel.setFrameOrigin(NSPoint(x:loc.x-canvasSide/2,y:loc.y-canvasSide/2));lastLocation=loc
        }
        if !panel.isVisible{panel.orderFrontRegardless()}
        if NSWindow.windowNumber(at:loc,belowWindowWithWindowNumber:0)==panel.windowNumber{settings.enabled=false;panel.orderOut(nil);return}
        view.draw()
    }
    func applicationWillTerminate(_ notification:Notification) {
        timer?.invalidate();if let m=globalMonitor{NSEvent.removeMonitor(m)};if let m=localMonitor{NSEvent.removeMonitor(m)}
        panel?.orderOut(nil)
    }
}
if CommandLine.arguments.contains("--self-test"){
    do {
        guard let assetURL=Bundle.main.url(forResource:"motion",withExtension:"json"),
              let shaderURL=Bundle.main.url(forResource:"BALI",withExtension:"metal") else{throw NSError(domain:"BALI self-test",code:6)}
        try verifyMacAsset(try MotionData.load(from:assetURL),shaderURL:shaderURL)
        exit(0)
    }catch {fputs("Self-test failed: \(error)\n",stderr);exit(1)}
}
let app=NSApplication.shared
let delegate=AppDelegate()
app.delegate=delegate
app.run()


