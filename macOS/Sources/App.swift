import AppKit
import SwiftUI

final class IslandPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

private final class Host: NSHostingView<AnyView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@MainActor final class Controller: NSObject, NSApplicationDelegate, NSMenuDelegate {
    let model = Model()
    var window: IslandPanel!
    private var item: NSStatusItem!
    private var state = Hover()
    private var pointer: Timer?
    private var clock: Timer?
    private var mouseMonitor: Any?
    private var screenFrame = CGRect.zero
    private var wasVisible = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        window = IslandPanel(contentRect:.zero,styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = false
        window.isMovable = false
        window.hidesOnDeactivate = false
        window.isReleasedWhenClosed = false
        window.ignoresMouseEvents = true
        window.level = NSWindow.Level(rawValue:NSWindow.Level.statusBar.rawValue + 1)
        window.collectionBehavior = [.canJoinAllSpaces,.stationary,.fullScreenAuxiliary,.ignoresCycle]
        let host = Host(rootView:AnyView(Island(model:model).frame(maxWidth:.infinity,maxHeight:.infinity,alignment:.top)))
        host.sizingOptions = []
        window.contentView = host
        position()
        NotificationCenter.default.addObserver(self,selector:#selector(position),name:NSApplication.didChangeScreenParametersNotification,object:nil)
        NSWorkspace.shared.notificationCenter.addObserver(self,selector:#selector(wake),name:NSWorkspace.didWakeNotification,object:nil)
        item = NSStatusBar.system.statusItem(withLength:NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName:"waveform",accessibilityDescription:"Pulselet")
        item.button?.toolTip = "Pulselet · Hold ⌘ and hover"
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        // Local events only. No event tap, keyboard capture or Accessibility permission.
        mouseMonitor = NSEvent.addLocalMonitorForEvents(matching:[.flagsChanged]) { [weak self] event in
            self?.pointerTick()
            return event
        }
        let timer = Timer(timeInterval:0.033,target:self,selector:#selector(pointerTick),userInfo:nil,repeats:true)
        timer.tolerance = 0.005
        RunLoop.main.add(timer,forMode:.common)
        pointer = timer
        clock = Timer.scheduledTimer(timeInterval:1,target:self,selector:#selector(refreshClock),userInfo:nil,repeats:true)
        model.configureLogin(firstLaunch:true)
        model.tick()
    }

    @objc func refreshClock() { model.tick() }
    @objc func wake() { position(); model.tick(manual:true) }
    @objc func position() {
        guard let screen = NSScreen.screens.first else { return }
        screenFrame = screen.frame
        let top = screen.safeAreaInsets.top
        var gap: CGFloat = 0
        if top > 0 {
            if let left = screen.auxiliaryTopLeftArea, let right = screen.auxiliaryTopRightArea {
                gap = 2 * max(screenFrame.midX-left.maxX,right.minX-screenFrame.midX) + 8
            } else { gap = 240 }
        }
        model.cutout = Cutout(gap:gap,inset:top)
        let width = model.cutout.width(3)+56
        let height = 516+top
        window.setFrame(CGRect(x:screenFrame.midX-width/2,y:screenFrame.maxY-height,width:width,height:height),display:true)
    }

    @objc func pointerTick() {
        let visible = !model.hidden && !model.feeds.isEmpty
        if visible != wasVisible {
            wasVisible = visible
            if visible { window.orderFrontRegardless() }
            else {
                state = Hover()
                model.opened = false
                model.pinned = false
                model.faded = false
                model.page = .summary
                window.ignoresMouseEvents = true
                window.orderOut(nil)
            }
        }
        guard visible else { return }
        let point = NSEvent.mouseLocation
        let flags = NSEvent.modifierFlags.intersection([.command,.option,.control,.shift])
        state.pinned = model.pinned
        state.update(x:point.x-screenFrame.midX,y:screenFrame.maxY-point.y,strip:model.strip,panel:model.panel,
                     radius:model.radius,command:flags == .command,mouseDown:NSEvent.pressedMouseButtons != 0,
                     time:ProcessInfo.processInfo.systemUptime)
        if state.opened != model.opened {
            model.opened = state.opened
            if !state.opened { model.page = .summary }
            else { model.updateLoginStatus(); model.tick() }
        }
        if model.faded != state.faded { model.faded = state.faded }
        if window.ignoresMouseEvents == state.interactive { window.ignoresMouseEvents = !state.interactive }
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        model.updateLoginStatus()
        menu.removeAllItems()
        func add(_ title:String,_ action:Selector,_ enabled:Bool = true) {
            let button = NSMenuItem(title:title,action:action,keyEquivalent:"")
            button.target = self
            button.isEnabled = enabled
            menu.addItem(button)
        }
        menu.autoenablesItems = false
        let message = model.feeds.isEmpty ? (model.busy.isEmpty ? "No supported subscription detected" : "Checking subscriptions…") : "Hold ⌘ near the top of the screen"
        menu.addItem(withTitle:message,action:nil,keyEquivalent:"").isEnabled = false
        menu.addItem(.separator())
        add(model.hidden ? "Show Pulselet" : "Hide Pulselet",#selector(toggleHidden))
        add("Recheck subscriptions",#selector(recheck))
        add(model.light ? "Switch to dark mode" : "Switch to light mode",#selector(theme))
        add(model.requiresApproval ? "Approve in Login Items…" : "Open at login",#selector(login))
        menu.items.last?.state = model.login ? .on : .off
        add(model.release == nil && !model.updateBusy ? "Check for updates" : model.updateLabel,#selector(update),!model.updateBusy)
        add("Setup and downloads…",#selector(help))
        menu.addItem(.separator())
        add("Quit Pulselet",#selector(quit))
    }
    @objc func toggleHidden() { model.hidden.toggle() }
    @objc func theme() { model.flip() }
    @objc func recheck() { model.tick(manual:true) }
    @objc func update() { model.updateAction() }
    @objc func login() { model.configureLogin() }
    @objc func help() { NSWorkspace.shared.open(URL(string:"https://github.com/GigiBeridzeAxal/Pulselet#readme")!) }
    @objc func quit() { NSApp.terminate(nil) }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows:Bool) -> Bool {
        model.hidden = false
        model.tick(manual:true)
        return false
    }
}

#if !CHECKS
@main struct Pulselet {
    @MainActor static func main() {
        signal(SIGPIPE,SIG_IGN)
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let controller = Controller()
        app.delegate = controller
        withExtendedLifetime(controller) { app.run() }
    }
}
#endif
