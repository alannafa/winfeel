import AppKit
let out = CommandLine.arguments[1]
for (n, px) in [("16x16",16),("16x16@2x",32),("32x32",32),("32x32@2x",64),("128x128",128),("128x128@2x",256),("256x256",256),("256x256@2x",512),("512x512",512),("512x512@2x",1024)] {
    let r = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState(); NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: r)
    let s = CGFloat(px)
    NSColor(red: 0.047, green: 0.055, blue: 0.078, alpha: 1).setFill()
    NSBezierPath(roundedRect: NSRect(x: s*0.1, y: s*0.1, width: s*0.8, height: s*0.8), xRadius: s*0.18, yRadius: s*0.18).fill()
    func line(_ c: NSColor, _ b: (NSBezierPath) -> Void) { let p = NSBezierPath(); p.lineWidth = s*0.06; p.lineCapStyle = .round; b(p); c.setStroke(); p.stroke() }
    line(NSColor(red: 0.188, green: 0.204, blue: 0.263, alpha: 1)) { $0.move(to: NSPoint(x: s*0.25, y: s*0.27)); $0.line(to: NSPoint(x: s*0.76, y: s*0.45)) }
    line(NSColor(red: 0.737, green: 0.667, blue: 1, alpha: 1)) { $0.move(to: NSPoint(x: s*0.25, y: s*0.27)); $0.curve(to: NSPoint(x: s*0.76, y: s*0.74), controlPoint1: NSPoint(x: s*0.5, y: s*0.3), controlPoint2: NSPoint(x: s*0.62, y: s*0.5)) }
    NSGraphicsContext.restoreGraphicsState()
    try! r.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "\(out)/icon_\(n).png"))
}
