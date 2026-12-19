import Foundation

struct Cutout: Equatable {
    var gap: CGFloat = 0
    var inset: CGFloat = 0
    var height: CGFloat { max(31, inset) }
    func compactWidth(_ count: Int) -> CGFloat {
        guard count > 0 else { return 0 }
        if gap > 0 { return gap + (count == 1 ? 144 : count == 2 ? 222 : 282) }
        return CGFloat(66 * count + 53)
    }
    func width(_ count: Int) -> CGFloat { max(366, compactWidth(count)) }
}

struct Hover {
    private var started: TimeInterval?
    private var left: TimeInterval?
    private var suppress = false
    var opened = false
    var pinned = false
    var interactive = false
    var faded = false

    // Coordinates are in points from the center of the top edge, positive downwards.
    mutating func update(x: CGFloat, y: CGFloat, strip: CGSize, panel: CGSize, radius: CGFloat,
                         command: Bool, mouseDown: Bool, time: TimeInterval) {
        guard strip.width > 0 else { self = Hover(); return }
        let inside = abs(x) <= panel.width/2 && y >= 0 && y <= panel.height
        let near = abs(x) <= strip.width/2+radius && y >= 0 && y <= strip.height+radius
        if !command { suppress = false }
        if command && mouseDown && !interactive { suppress = true }
        if !command || suppress {
            started = nil
            left = nil
            interactive = false
            opened = pinned
            faded = pinned ? inside : (abs(x) <= strip.width/2+5 && y >= 0 && y <= strip.height+5)
            return
        }
        faded = false
        if !opened {
            guard near else { started = nil; return }
            if started == nil { started = time }
            guard time - (started ?? time) >= 0.145 else { return }
            opened = true
            started = nil
        }
        if pinned || inside || (mouseDown && interactive) {
            left = nil
        } else if let departed = left {
            if time - departed >= 0.23 { opened = false; left = nil }
        } else { left = time }
        interactive = opened && inside
    }
}
