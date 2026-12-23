import AppKit

let image = NSImage(size: NSSize(width: 1024, height: 1024))
image.lockFocus()
let tile = NSBezierPath(roundedRect: NSRect(x: 100, y: 100, width: 824, height: 824), xRadius: 184, yRadius: 184)
let shadow = NSShadow()
shadow.shadowOffset = NSSize(width: 0, height: -13)
shadow.shadowBlurRadius = 22
shadow.shadowColor = NSColor.black.withAlphaComponent(0.24)
shadow.set()
NSColor.black.setFill()
tile.fill()
NSShadow().set()
let ocean = NSColor(srgbRed: 0.015, green: 0.18, blue: 0.25, alpha: 1)
let jade = NSColor(srgbRed: 0.04, green: 0.72, blue: 0.63, alpha: 1)
NSGradient(starting: ocean, ending: jade)!.draw(in: tile, angle: 70)
func stroke(_ start: CGPoint, _ end: CGPoint, width: CGFloat, color: NSColor) {
    color.setStroke()
    let path = NSBezierPath()
    path.move(to: start)
    path.line(to: end)
    path.lineCapStyle = .round
    path.lineWidth = width
    path.stroke()
}
let mint = NSColor(srgbRed: 0.66, green: 1, blue: 0.81, alpha: 1)
stroke(CGPoint(x: 613, y: 411), CGPoint(x: 759, y: 265), width: 95, color: mint)
let lens = NSBezierPath(ovalIn: NSRect(x: 259, y: 342, width: 422, height: 422))
NSColor.white.setStroke()
lens.lineWidth = 68
lens.stroke()
stroke(CGPoint(x: 364, y: 597), CGPoint(x: 576, y: 597), width: 45, color: .white)
stroke(CGPoint(x: 364, y: 510), CGPoint(x: 503, y: 510), width: 45, color: mint)
image.unlockFocus()
let bitmap = NSBitmapImageRep(data: image.tiffRepresentation!)!
try bitmap.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
