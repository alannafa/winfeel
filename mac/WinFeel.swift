// WinFeel (public version): gives any non-Apple mouse on a Mac a Windows-like speed curve.
// It sets the curve inside macOS's own mouse settings, so nothing sits between the mouse and a game.
// No network code, no key or click access, no macOS permissions. It reads one file only when you pick it
// in the "Load my Windows curve" window (a recording made by WinFeel Recorder on Windows; CurveFile.swift).
import AppKit
import ServiceManagement
import SwiftUI
import UniformTypeIdentifiers

// ---------------------------------------------------------------- curve math (no hardware)

enum Feel: String, CaseIterable, Identifiable {
    case windows, flat, custom
    var id: String { rawValue }
    var label: String {
        switch self {
        case .windows: return "Windows default (speeds up on fast moves)"
        case .flat: return "Flat (no acceleration)"
        case .custom: return "My Windows curve (from your recording)"
        }
    }
    /// nil for the curve loaded from a file: it lives in the model.
    var fit: Fit? {
        switch self {
        case .windows: return Fit(a: 0.61, b: 0.53, c: 0.25, tangent: 3.19)   // fitted to a Windows laptop, pointer precision on
        case .flat: return Fit(a: 400.0 / 96.0, b: 0, c: 0, tangent: 3.19)    // one pixel per count on a 1920-wide screen
        case .custom: return nil
        }
    }
}

let speedRange = 0.3...3.0

func fx(_ v: Double) -> Int { Int((v * 65536).rounded()) }

func curve(scale s: Double, fit: Fit) -> [String: Int] {
    ["HIDAccelIndex": 0, "HIDAccelGainLinear": fx(fit.a * s), "HIDAccelGainParabolic": fx(fit.b * s.squareRoot()),
     "HIDAccelGainCubic": fx(fit.c * pow(s, 1.0 / 3)), "HIDAccelGainQuartic": 0,
     "HIDAccelTangentSpeedLinear": fx(fit.tangent), "HIDAccelTangentSpeedParabolicRoot": 0]
}

struct MouseID: Equatable { let vendor, product, page, usage: Int; let builtIn: Bool }

/// Real third-party mice only: never the trackpad, an Apple mouse or macOS's own virtual pointers.
func wanted(_ m: MouseID) -> Bool {
    m.page == 1 && m.usage == 2 && !m.builtIn && ![0, 0x5ac, 0x4c, 0xff00].contains(m.vendor)
}

// ---------------------------------------------------------------- macOS mouse settings

final class MouseCurve {
    typealias CreateFn = @convention(c) (CFAllocator?) -> Unmanaged<AnyObject>?
    typealias ServicesFn = @convention(c) (AnyObject) -> Unmanaged<CFArray>?
    typealias GetFn = @convention(c) (AnyObject, CFString) -> Unmanaged<AnyObject>?
    typealias SetFn = @convention(c) (AnyObject, CFString, AnyObject) -> DarwinBoolean
    private var client: AnyObject?, services: ServicesFn?, getProp: GetFn?, setProp: SetFn?
    private var tableForced = false
    var available: Bool { client != nil }

    init() {
        guard let h = dlopen("/System/Library/Frameworks/IOKit.framework/IOKit", RTLD_NOW),
              let c = dlsym(h, "IOHIDEventSystemClientCreate"), let s = dlsym(h, "IOHIDEventSystemClientCopyServices"),
              let g = dlsym(h, "IOHIDServiceClientCopyProperty"), let p = dlsym(h, "IOHIDServiceClientSetProperty") else { return }
        services = unsafeBitCast(s, to: ServicesFn.self)
        getProp = unsafeBitCast(g, to: GetFn.self)
        setProp = unsafeBitCast(p, to: SetFn.self)
        client = unsafeBitCast(c, to: CreateFn.self)(kCFAllocatorDefault)?.takeRetainedValue()
    }

    private func get(_ s: AnyObject, _ k: String) -> AnyObject? { getProp?(s, k as CFString)?.takeRetainedValue() }
    private func set(_ s: AnyObject, _ k: String, _ v: Int) { _ = setProp?(s, k as CFString, NSNumber(value: v)) }
    private func int(_ s: AnyObject, _ k: String) -> Int { (get(s, k) as? NSNumber)?.intValue ?? 0 }

    private func mice() -> [AnyObject] {
        guard let client, let all = services?(client)?.takeRetainedValue() as? [AnyObject] else { return [] }
        return all.filter { wanted(MouseID(vendor: int($0, "VendorID"), product: int($0, "ProductID"), page: int($0, "PrimaryUsagePage"),
                                           usage: int($0, "PrimaryUsage"), builtIn: int($0, "Built-In") != 0)) }
    }
    func names() -> [String] {
        var seen = Set<String>()
        return mice().map { (get($0, "Product") as? String) ?? "Mouse" }.filter { seen.insert($0).inserted }
    }

    static func scale(_ speed: Double) -> Double { speed * Double(NSScreen.screens.first?.frame.width ?? 1920) / referenceWidth }

    private func key(_ m: AnyObject) -> String { "resolution-\(int(m, "VendorID"))-\(int(m, "ProductID"))" }

    func apply(speed: Double, fit: Fit) {
        let want = curve(scale: Self.scale(speed), fit: fit)
        let curves = [want.mapValues { NSNumber(value: $0) }] as NSArray
        for m in mice() {
            let k = key(m), now = int(m, "HIDPointerResolution")      // remembered once, so Off can put it back
            if now > 0, UserDefaults.standard.object(forKey: k) == nil { UserDefaults.standard.set(now, forKey: k) }
            if tableForced { set(m, "HIDPointerAccelerationAlgorithm", 2) }
            set(m, "HIDUseLinearScalingMouseAcceleration", 0)
            set(m, "HIDPointerResolution", fx(resolution))
            _ = setProp?(m, "HIDAccelCurves" as CFString, curves)
            set(m, "HIDMouseAcceleration", fx(0.6875))                // last: this one makes macOS rebuild the curve
        }
        tableForced = false
    }

    /// Back to macOS's own curve and the speed set in System Settings.
    func off() {
        let global = UserDefaults(suiteName: ".GlobalPreferences")
        let system = (global?.object(forKey: "com.apple.mouse.scaling") as? NSNumber)?.doubleValue ?? 0.6875
        let linear = (global?.object(forKey: "com.apple.mouse.linear") as? NSNumber)?.boolValue ?? false
        for m in mice() {
            let saved = UserDefaults.standard.integer(forKey: key(m))
            set(m, "HIDPointerResolution", saved > 0 ? saved : fx(resolution))
            set(m, "HIDUseLinearScalingMouseAcceleration", linear ? 1 : 0)
            set(m, "HIDPointerAccelerationAlgorithm", 0)
            set(m, "HIDMouseAcceleration", fx(system))
        }
        tableForced = true
    }

    /// False after a reconnect, a new mouse, or another app changing the settings.
    func isApplied(speed: Double, fit: Fit) -> Bool {
        let want = curve(scale: Self.scale(speed), fit: fit)
        return mice().allSatisfy { m in
            let have = (get(m, "HIDAccelCurves") as? [[String: Any]])?.first
            return have?["HIDAccelGainLinear"] as? Int == want["HIDAccelGainLinear"]
                && have?["HIDAccelGainParabolic"] as? Int == want["HIDAccelGainParabolic"]
        }
    }
}

// ---------------------------------------------------------------- state

/// A curve fitted from a recording, kept so it survives a restart.
struct SavedCurve: Codable { let fit: Fit; let reportHz: Double; let summary: String; let file: String }

final class Model: ObservableObject {
    static let shared = Model()
    private let hid = MouseCurve(), store = UserDefaults.standard
    private var timer: Timer?
    @Published var on: Bool { didSet { store.set(on, forKey: "on"); update() } }
    @Published var feel: Feel { didSet { store.set(feel.rawValue, forKey: "feel"); update() } }
    @Published var custom: SavedCurve?
    @Published var loadMessage = ""
    /// The curve macOS gets: the picked one, or the Windows default if "my curve" has nothing loaded.
    var fit: Fit { feel == .custom ? (custom?.fit ?? Feel.windows.fit!) : feel.fit! }
    @Published var speed: Double { didSet { store.set(speed, forKey: "speed"); update() } }
    @Published var mice: [String] = []
    @Published var atLogin = SMAppService.mainApp.status == .enabled
    var available: Bool { hid.available }

    private init() {
        on = store.object(forKey: "on") as? Bool ?? true
        let saved = store.data(forKey: "custom").flatMap { try? JSONDecoder().decode(SavedCurve.self, from: $0) }
        let f = Feel(rawValue: store.string(forKey: "feel") ?? "") ?? Feel.windows
        feel = (f == Feel.custom && saved == nil) ? Feel.windows : f
        custom = saved
        let s = store.object(forKey: "speed") as? Double ?? 1
        speed = min(max(s, speedRange.lowerBound), speedRange.upperBound)
    }
    func start() {
        mice = hid.names(); if on { hid.apply(speed: speed, fit: fit) }
        timer = Timer.scheduledTimer(withTimeInterval: 3, repeats: true) { [weak self] _ in self?.check() }
    }
    private func update() { on ? hid.apply(speed: speed, fit: fit) : hid.off() }
    private func check() {
        let n = hid.names(); if n != mice { mice = n }
        if on, !hid.isApplied(speed: speed, fit: fit) { hid.apply(speed: speed, fit: fit) }
    }
    func stop() { timer?.invalidate(); if on { hid.off() } }

    /// Reads a recording from Windows and, if it makes a curve, switches to it.
    func load(_ url: URL) {
        do {
            let text = try String(contentsOf: url, encoding: .utf8)
            let c = try curveFromRecording(try parseRecording(text))
            custom = SavedCurve(fit: c.fit, reportHz: c.reportHz, summary: curveSummary(c), file: url.lastPathComponent)
            store.set(try JSONEncoder().encode(custom), forKey: "custom")
            loadMessage = ""
            if feel == .custom { update() } else { feel = .custom }
        } catch let e as RecordingError { loadMessage = e.message }
        catch { loadMessage = "Could not read that file." }
    }
    func removeCustom() {
        custom = nil; store.removeObject(forKey: "custom"); loadMessage = ""
        if feel == .custom { feel = .windows }
    }
    func setLogin(_ want: Bool) {
        do { want ? try SMAppService.mainApp.register() : try SMAppService.mainApp.unregister() }
        catch { NSSound.beep() }
        atLogin = SMAppService.mainApp.status == .enabled
    }
}

// ---------------------------------------------------------------- window and menu bar

struct Panel: View {
    @ObservedObject var m = Model.shared
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Toggle("Windows mouse feel", isOn: $m.on).toggleStyle(.switch).font(.headline)
            Picker("Curve", selection: $m.feel) { ForEach(Feel.allCases.filter { $0 != .custom || m.custom != nil }) { Text($0.label).tag($0) } }
                .pickerStyle(.radioGroup).labelsHidden().disabled(!m.on)
            HStack {
                Button("Load my Windows curve…") { choose() }
                if m.custom != nil { Button("Remove it") { m.removeCustom() } }
            }
            if !m.loadMessage.isEmpty { Text(m.loadMessage).font(.callout).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true) }
            if let c = m.custom {
                DisclosureGroup("Loaded from \(c.file)") {
                    Text(c.summary).font(.system(.caption, design: .monospaced)).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                }.font(.callout)
            }
            HStack {
                Text("Speed")
                Slider(value: $m.speed, in: speedRange).accessibilityLabel("Speed")
                Text(String(format: "%.2f×", m.speed)).monospacedDigit().frame(width: 48, alignment: .trailing)
                Button("Reset") { m.speed = 1 }
            }.disabled(!m.on)
            Text(status).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Divider()
            Toggle("Open at login", isOn: Binding(get: { m.atLogin }, set: { m.setLogin($0) }))
            HStack {
                Text("Quitting puts your Mac's own mouse feel back.").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("Quit") { NSApp.terminate(nil) }
            }
        }.padding(16).frame(width: 440)
    }
    /// A file window: macOS lets the app read the one file you pick, with no permission to grant.
    func choose() {
        let p = NSOpenPanel()
        p.title = "Pick the recording made by WinFeel Recorder"
        p.message = "The .csv file you saved on your Windows PC."
        p.allowedContentTypes = [.commaSeparatedText, .plainText]
        p.allowsMultipleSelection = false; p.canChooseDirectories = false
        if p.runModal() == .OK, let url = p.url { m.load(url) }
    }
    var status: String {
        if !m.available { return "This version of macOS doesn't let WinFeel change the mouse curve." }
        return m.mice.isEmpty ? "No mouse found yet. Connect a USB or Bluetooth mouse. Apple mice and trackpads are left alone."
            : "Mouse: " + m.mice.joined(separator: ", ")
    }
}

final class Delegate: NSObject, NSApplicationDelegate {
    private var window: NSWindow?, item: NSStatusItem?, term: DispatchSourceSignal?
    func applicationDidFinishLaunching(_ n: Notification) {
        let i = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        i.button?.image = NSImage(systemSymbolName: "computermouse", accessibilityDescription: "WinFeel")
        i.button?.target = self; i.button?.action = #selector(show); item = i
        signal(SIGTERM, SIG_IGN)
        let t = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
        t.setEventHandler { NSApp.terminate(nil) }; t.resume(); term = t
        Model.shared.start()
        if !UserDefaults.standard.bool(forKey: "opened") { UserDefaults.standard.set(true, forKey: "opened"); show() }
    }
    func applicationShouldHandleReopen(_ a: NSApplication, hasVisibleWindows: Bool) -> Bool { show(); return false }
    func applicationWillTerminate(_ n: Notification) { Model.shared.stop() }
    @objc func show() {
        if window == nil {
            let w = NSWindow(contentViewController: NSHostingController(rootView: Panel()))
            w.title = "WinFeel"; w.styleMask = [.titled, .closable]; w.isReleasedWhenClosed = false; w.center(); window = w
        }
        NSApp.activate(ignoringOtherApps: true); window?.makeKeyAndOrderFront(nil)
    }
}

// ---------------------------------------------------------------- self-test (touches no hardware)

func selftest() -> Never {
    var pass = 0, fail = 0
    func check(_ ok: Bool, _ what: String) { if ok { pass += 1 } else { fail += 1; print("FAIL " + what) } }
    let w = Feel.windows.fit!, f = Feel.flat.fit!
    // The Windows laptop's measured pixels per count at each hand speed (same mouse, pointer precision on).
    for (v, g) in [(1131.0, 0.264), (2263, 0.379), (4525, 0.509), (9051, 0.578)] {
        let m = gain(countsPerSecond: v, reportHz: 125, scale: 1, fit: w)
        check(abs(m - g) / g < 0.12, String(format: "windows curve at %.0f: %.3f vs %.3f", v, m, g))
    }
    for v in [100.0, 1000, 20000] { check(abs(gain(countsPerSecond: v, reportHz: 1000, scale: 1, fit: f) - 1) < 1e-6, "flat is 1 px per count at \(v)") }
    check(gain(countsPerSecond: 8000, reportHz: 125, scale: 1, fit: w) > 2 * gain(countsPerSecond: 300, reportHz: 125, scale: 1, fit: w), "windows curve speeds up")
    for x in [w, f] { check(abs(gain(countsPerSecond: 2000, reportHz: 125, scale: 2, fit: x) / gain(countsPerSecond: 2000, reportHz: 125, scale: 1, fit: x) - 2) < 1e-9, "speed doubles evenly") }
    check(curve(scale: 1, fit: f)["HIDAccelGainParabolic"] == 0, "flat has no acceleration terms")
    check(wanted(MouseID(vendor: 0x46d, product: 1, page: 1, usage: 2, builtIn: false)), "Logitech mouse")
    check(wanted(MouseID(vendor: 0x1532, product: 1, page: 1, usage: 2, builtIn: false)), "Razer mouse")
    check(!wanted(MouseID(vendor: 0x5ac, product: 1, page: 1, usage: 2, builtIn: true)), "built-in trackpad left alone")
    check(!wanted(MouseID(vendor: 0x4c, product: 1, page: 1, usage: 2, builtIn: false)), "Magic Mouse left alone")
    check(!wanted(MouseID(vendor: 0xff00, product: 0xff00, page: 1, usage: 2, builtIn: false)), "virtual pointer left alone")
    check(!wanted(MouseID(vendor: 0x46d, product: 1, page: 1, usage: 6, builtIn: false)), "keyboard left alone")
    curveFileTests(check)
    print("\(pass)/\(pass + fail) passed"); exit(fail == 0 ? 0 : 1)
}

@main enum Main {
    static func main() {
        if CommandLine.arguments.contains("--selftest") { selftest() }
        if let i = CommandLine.arguments.firstIndex(of: "--fit"), i + 1 < CommandLine.arguments.count { fitCommand(Array(CommandLine.arguments[(i + 1)...])) }
        if CommandLine.arguments.contains("--status") {           // read-only
            let h = MouseCurve(); print("available: \(h.available)\nmice: \(h.names())"); exit(0)
        }
        let app = NSApplication.shared, d = Delegate()
        app.delegate = d; app.setActivationPolicy(.accessory); app.run()
    }
}
