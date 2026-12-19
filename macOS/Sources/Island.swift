import SwiftUI
import AppKit

extension Color {
    init(hex n: Int) {
        self.init(.sRGB, red:Double(n>>16&255)/255, green:Double(n>>8&255)/255, blue:Double(n&255)/255)
    }
}

extension Provider {
    func color(_ light: Bool) -> Color {
        switch self {
        case .claude: return Color(hex:light ? 0xBD4922 : 0xFF9977)
        case .codex: return Color(hex:light ? 0x1E62BF : 0x79B8FF)
        case .antigravity: return Color(hex:light ? 0x04725D : 0x65E1C2)
        }
    }
    private static let marks: [Provider:NSImage] = Dictionary(uniqueKeysWithValues: allCases.map { p in
        let file = Bundle.main.url(forResource:p.rawValue.lowercased(),withExtension:"png")
        let art = file.flatMap { NSImage(contentsOf:$0) } ?? NSImage(size:NSSize(width:24,height:24))
        art.isTemplate = true
        return (p,art)
    })
    func logo(_ size: CGFloat, light: Bool) -> some View {
        Image(nsImage:Self.marks[self]!).renderingMode(.template).resizable()
            .frame(width:size,height:size).foregroundColor(color(light)).accessibilityHidden(true)
    }
}

// A vector path keeps the meters available without a Metal-backed Canvas.
private struct Segments: Shape {
    let percentage: Double
    func path(in rect: CGRect) -> Path {
        var path = Path()
        let step = (rect.width+2)/40
        for i in 0..<40 {
            let part = max(0,min(1,percentage*0.4-Double(i)))
            if part <= 0 { break }
            let segment = CGRect(x:CGFloat(i)*step,y:0,width:(step-2)*part,height:rect.height)
            path.addRoundedRect(in:segment,cornerSize:CGSize(width:1.2,height:1.2))
        }
        return path
    }
}

private struct IslandShape: Shape {
    func path(in r: CGRect) -> Path {
        let w = r.width, h = r.height, d: CGFloat = 10, radius = min(24,h/2)
        var p = Path()
        p.move(to:.zero)
        p.addCurve(to:CGPoint(x:d,y:d),control1:CGPoint(x:6,y:0),control2:CGPoint(x:d,y:4))
        p.addLine(to:CGPoint(x:d,y:h-radius))
        p.addQuadCurve(to:CGPoint(x:d+radius,y:h),control:CGPoint(x:d,y:h))
        p.addLine(to:CGPoint(x:w-d-radius,y:h))
        p.addQuadCurve(to:CGPoint(x:w-d,y:h-radius),control:CGPoint(x:w-d,y:h))
        p.addLine(to:CGPoint(x:w-d,y:d))
        p.addCurve(to:CGPoint(x:w,y:0),control1:CGPoint(x:w-d,y:4),control2:CGPoint(x:w-6,y:0))
        p.closeSubpath()
        return p
    }
}

private struct Highlight: ButtonStyle {
    var compact = false
    func makeBody(configuration: Configuration) -> some View {
        Pad(label:configuration.label,pressed:configuration.isPressed,compact:compact)
    }
    private struct Pad: View {
        let label: ButtonStyleConfiguration.Label
        let pressed: Bool
        let compact: Bool
        @State private var over = false
        var body: some View {
            label.contentShape(Rectangle()).background(RoundedRectangle(cornerRadius:compact ? 7 : 10)
                .fill(Color.primary.opacity(pressed ? 0.14 : over ? 0.075 : 0)))
                .onHover { over = $0 }
        }
    }
}

struct Island: View {
    @ObservedObject var model: Model
    @Environment(\.accessibilityReduceMotion) private var reduced
    private var m: Model { model }
    private var dim: Color { Color(hex:m.light ? 0x526078 : 0xB5B9C6) }
    private var fg: Color { Color(hex:m.light ? 0x151B29 : 0xF7F8FB) }
    private var base: CGSize { m.opened ? m.panel : m.strip }
    private var motion: Animation? { reduced ? nil : .easeOut(duration:m.opened ? 0.235 : 0.17) }
    var body: some View {
        ZStack(alignment:.top) {
            if m.opened {
                expanded.frame(width:max(1,m.panel.width),height:m.panel.height,alignment:.top)
                    .transition(.opacity)
            } else {
                compact.frame(width:max(1,m.strip.width),height:m.strip.height)
                    .transition(.opacity)
            }
        }
        .frame(width:max(1,base.width)+20,height:base.height,alignment:.top)
        .clipShape(IslandShape())
        .background(IslandShape().fill(LinearGradient(
            colors:m.light ? [.white,Color(hex:0xF7F9FD)] : [.black,Color(hex:0x070709)],
            startPoint:.top,endPoint:.bottom)).shadow(color:.black.opacity(0.18),radius:6,y:3))
        .foregroundColor(fg).environment(\.colorScheme,m.light ? .light : .dark)
        .opacity(m.faded ? 0.12 : 1)
        .animation(reduced ? nil : .easeOut(duration:0.1),value:m.faded)
        .animation(motion,value:m.opened)
        .animation(motion,value:base)
        .animation(reduced ? nil : .easeOut(duration:0.12),value:m.page)
        .lineLimit(1)
    }
    private var commandKey: some View {
        Image(systemName:"command").font(.system(size:11,weight:.semibold)).frame(width:27,height:17)
            .background(RoundedRectangle(cornerRadius:4.5).fill(fg.opacity(0.09)))
            .overlay(RoundedRectangle(cornerRadius:4.5).stroke(fg.opacity(0.21),lineWidth:0.75))
            .accessibilityLabel("Hold Command and hover")
    }
    private func slots(_ feeds: [Feed]) -> some View {
        HStack(spacing:0) {
            ForEach(feeds) { feed in
                HStack(spacing:5) {
                    feed.provider.logo(16,light:m.light)
                    Text(m.primary(feed)?.value(m.used,m.now) ?? "—")
                        .font(.system(size:12,weight:.semibold)).monospacedDigit().minimumScaleFactor(0.82)
                }.frame(width:65)
                .overlay(alignment:.trailing) {
                    if feeds.last?.id != feed.id { Rectangle().fill(fg.opacity(0.2)).frame(width:1,height:13) }
                }.accessibilityLabel(feed.provider.rawValue + " " + (m.primary(feed)?.value(m.used,m.now) ?? ""))
            }
        }
    }
    @ViewBuilder private var compact: some View {
        if m.cutout.gap > 0 {
            let split = m.feeds.count == 3 ? 2 : 1
            HStack(spacing:0) {
                slots(Array(m.feeds.prefix(split))).frame(maxWidth:.infinity)
                Color.black.frame(width:m.cutout.gap)
                HStack(spacing:4) {
                    slots(Array(m.feeds.dropFirst(split)))
                    commandKey
                }.frame(maxWidth:.infinity)
            }
        } else {
            HStack(spacing:8) { slots(m.feeds); commandKey }
        }
    }
    private var theme: some View {
        Button(action:m.flip) {
            ZStack {
                Capsule().fill(Color(hex:m.light ? 0xD6E6FE : 0x383D49))
                Capsule().strokeBorder(Color(hex:m.light ? 0xBCD3F3 : 0x535A68),lineWidth:0.7)
                Circle().fill(Color(hex:m.light ? 0x215FC0 : 0xF7F9FF))
                    .overlay(Image(systemName:m.light ? "sun.max.fill" : "moon.fill")
                        .font(.system(size:10,weight:.medium)).foregroundColor(m.light ? .white : Color(hex:0x192135)))
                    .frame(width:16,height:16).offset(x:m.light ? 9 : -9)
                    .animation(reduced ? nil : .spring(response:0.30,dampingFraction:0.7),value:m.light)
            }.frame(width:38,height:20).frame(width:46,height:30)
        }.buttonStyle(Highlight(compact:true))
            .help(m.light ? "Switch to dark mode" : "Switch to light mode")
            .accessibilityLabel(m.light ? "Switch to dark mode" : "Switch to light mode")
    }
    private func tool(_ icon:String, _ label:String, accent: Bool = false, _ action:@escaping ()->Void) -> some View {
        Button(action:action) {
            Image(systemName:icon).font(.system(size:14,weight:.medium)).foregroundColor(accent ? .blue : dim)
                .frame(width:29,height:30)
        }.buttonStyle(Highlight(compact:true)).help(label).accessibilityLabel(label)
    }
    private var header: some View {
        HStack(spacing:2) {
            if m.page == .summary {
                HStack(spacing:3) {
                    ForEach([8,15,10],id:\.self) { h in Capsule().fill(fg).frame(width:3,height:CGFloat(h)) }
                }.frame(width:28)
            } else { tool("arrow.left","All providers") { m.page = .summary } }
            Text(m.heading).font(.system(size:15,weight:.semibold)).minimumScaleFactor(0.83)
            Spacer(minLength:1)
            if m.release != nil {
                Button(action:m.updateAction) {
                    Text(m.updateBusy ? "…" : "Update").font(.system(size:11,weight:.semibold))
                        .padding(.horizontal,8).frame(height:24).background(.blue.opacity(0.18),in:Capsule())
                }.buttonStyle(.plain).disabled(m.updateBusy)
            }
            theme
            if m.page != .options { tool("arrow.clockwise","Refresh usage") { m.tick(manual:true) } }
            tool(m.pinned ? "pin.fill" : "pin",m.pinned ? "Unpin" : "Keep open",accent:m.pinned) { m.pinned.toggle() }
            tool("ellipsis","Options") { m.page = m.page == .options ? .summary : .options }
        }.padding(.horizontal,12).frame(height:48)
    }
    private func row(_ feed: Feed, _ meter: Meter, detail: Bool) -> some View {
        let color = feed.provider.color(m.light)
        let expired = meter.expired(m.now)
        let secondary = detail || expired ? nil : feed.companion(to:meter,at:m.now)
        let percentage = expired ? 0 : meter.percent(m.used)
        return Button {
            if detail { m.select(feed.provider,meter) } else { m.page = .detail(feed.provider) }
        } label: {
            VStack(spacing:7) {
                HStack(spacing:9) {
                    if !detail { feed.provider.logo(20,light:m.light) }
                    Text(detail ? meter.caption : feed.provider.rawValue).font(.system(size:15,weight:.semibold))
                        .truncationMode(.tail)
                    if !detail && !meter.group.isEmpty { Text(meter.group).foregroundColor(dim).font(.system(size:11)) }
                    if detail && m.primary(feed)?.id == meter.id {
                        Text("On strip").font(.system(size:11)).foregroundColor(color)
                    }
                    Spacer(minLength:1)
                    Text(meter.value(m.used,m.now)).font(.system(size:18,weight:.semibold))
                        .monospacedDigit().layoutPriority(2)
                }.frame(height:22)
                Segments(percentage:100).fill(fg.opacity(0.115))
                    .overlay(Segments(percentage:percentage).fill(color))
                    .frame(height:7)
                HStack(spacing:7) {
                    if expired { Text("Waiting for a new limit…") }
                    else if let reset = meter.reset {
                        if detail {
                            Text(reset.formatted(.dateTime.weekday().month().day().hour().minute()))
                        } else {
                            Text((secondary == nil ? "" : meter.window+"  ·  ")+"Resets in "+meter.countdown(m.now))
                        }
                    } else { Text("No reset scheduled") }
                    Spacer(minLength:0)
                    if let other = secondary {
                        Text(other.window)
                        GeometryReader { proxy in
                            Capsule().fill(fg.opacity(0.18))
                            Capsule().fill(color).frame(width:proxy.size.width*other.percent(m.used)/100)
                        }.frame(width:51,height:4)
                        Text(other.value(m.used,m.now)).monospacedDigit().fontWeight(.semibold).foregroundColor(color)
                    } else if detail && !expired && meter.reset != nil {
                        Text("In "+meter.countdown(m.now))
                    } else if !detail { Text(meter.window) }
                }.font(.system(size:11.5)).foregroundColor(dim).minimumScaleFactor(0.85)
            }.padding(.horizontal,11).frame(height:77)
        }.buttonStyle(Highlight())
    }
    private func option(_ label:String, _ note:String, danger: Bool = false, _ action:@escaping ()->Void) -> some View {
        Button(action:action) {
            HStack {
                Text(label).font(.system(size:13,weight:.medium)).foregroundColor(danger ? .red : fg)
                Spacer()
                Text(note).font(.system(size:12)).foregroundColor(dim)
            }.padding(.horizontal,11).frame(height:38)
        }.buttonStyle(Highlight())
    }
    private var options: some View {
        VStack(spacing:0) {
            option("Display",m.used ? "Quota used" : "Quota remaining") { m.used.toggle() }
            option("⌘ + hover",m.radius == 0 ? "On strip" : m.radius == 26 ? "Near" : "Wide") {
                m.radius = m.radius == 0 ? 26 : m.radius == 26 ? 55 : 0
            }
            option("Open at login",m.requiresApproval ? "Approve in Settings" : m.login ? "On" : "Off") { m.configureLogin() }
            option("Reset displayed limits","Default windows",m.reset)
            option(m.updateLabel,m.release == nil ? "v"+Bundle.main.version : "Install and restart",m.updateAction)
                .disabled(m.updateBusy)
            option("Hide widget","Restore in menu bar") { m.hidden = true }
            option("Quit Pulselet","Exit",danger:true) { NSApp.terminate(nil) }
        }
    }
    @ViewBuilder private var rows: some View {
        if m.page == .options { options }
        else if let feed = m.focus {
            ForEach(m.detailSlice) { item in row(feed,item,detail:true) }
        } else {
            ForEach(m.feeds) { feed in
                if let meter = m.primary(feed) { row(feed,meter,detail:false) }
            }
        }
    }
    private var expanded: some View {
        VStack(spacing:0) {
            if m.cutout.inset > 0 {
                Color.black.frame(width:m.cutout.gap,height:m.cutout.inset)
            }
            header
            Rectangle().fill(fg.opacity(0.12)).frame(height:1)
            VStack(spacing:0) { rows }.padding(.horizontal,9).padding(.vertical,6)
            Rectangle().fill(fg.opacity(0.12)).frame(height:1)
            HStack(spacing:8) {
                Circle().fill(m.busy.isEmpty ? Color(hex:m.light ? 0x128768 : 0x75EDB7) : .blue).frame(width:6,height:6)
                Text(m.status)
                Spacer(minLength:1)
                if m.pageCount > 1 {
                    let current = min(m.pageCount-1,m.detailPage)
                    tool("chevron.left","Previous limits") { m.detailPage = current - 1 }.disabled(current == 0)
                    Text("\(current+1) / \(m.pageCount)").monospacedDigit()
                    tool("chevron.right","More limits") { m.detailPage = current + 1 }.disabled(current+1 == m.pageCount)
                } else { Text(m.pinned ? "Hold ⌘" : "Pulselet") }
            }.foregroundColor(dim).font(.system(size:11.5)).padding(.horizontal,20).frame(height:36)
        }
    }
}
