// Reads a recording made by WinFeel Recorder on Windows and turns it into a mouse curve for macOS.
// Pure maths and text parsing: it touches no hardware and needs no macOS permission. Opening the file is the
// caller's job (the app asks you to pick it in a file window).
//
// The maths is the same as tools/mouse_gain.py: strokes split at 50 ms pauses, windows of 4 reports, speed =
// counts per second, gain = cursor pixels per count, windows at a screen edge or near another device's move skipped.
// Gains are then scaled to a 1920-pixel-wide screen (the app scales them again to your Mac's screen width, so a swipe
// crosses the same share of the screen as it did on the Windows PC).

import Foundation

struct Fit: Codable, Equatable { let a, b, c, tangent: Double }

struct Row { let t, fx, fy, cx, cy: Double }

struct Recording {
    var meta: [String: String] = [:]
    var rows: [Row] = []
    var others: [Double] = []
    var display = (x: 0.0, y: 0.0, w: 0.0, h: 0.0)
}

enum RecordingError: Error, Equatable {
    case notARecording, notAMouse, noScreen, tooFewMoves(Int), tooFewSpeeds(Int)
    var message: String {
        switch self {
        case .notARecording: return "This is not a WinFeel Recorder file."
        case .notAMouse: return "This recording is from a touchpad, not a mouse."
        case .noScreen: return "The file does not say how big the Windows screen was."
        case .tooFewMoves(let n): return "Only \(n) moves in the file; record again for at least a minute."
        case .tooFewSpeeds(let n): return "The file covers only \(n) speed range\(n == 1 ? "" : "s"); a curve needs at least 3. Record again with slow, normal and fast moves."
        }
    }
}

func parseRecording(_ text: String) throws -> Recording {
    var r = Recording()
    var sawColumns = false
    for line in text.split(whereSeparator: \.isNewline) {
        if line.hasPrefix("#") {
            let body = line.dropFirst(2), k = body.prefix { $0 != "=" }
            let v = body.dropFirst(k.count + 1)
            if k == "other" { if let t = Double(v) { r.others.append(t) } } else { r.meta[String(k)] = String(v) }
        } else if line.hasPrefix("t,") {
            sawColumns = true
        } else if let c = line.first, c.isNumber {
            let p = line.split(separator: ",", omittingEmptySubsequences: false)
            guard p.count >= 6, let t = Double(p[0]), let fx = Double(p[2]), let fy = Double(p[3]), let cx = Double(p[4]), let cy = Double(p[5]) else { continue }
            r.rows.append(Row(t: t, fx: fx, fy: fy, cx: cx, cy: cy))
        }
    }
    guard r.meta["trackfeel"] == "1", sawColumns else { throw RecordingError.notARecording }
    guard r.meta["units"] == "counts" else { throw RecordingError.notAMouse }
    let d = (r.meta["display"] ?? "").split(separator: ",").compactMap { Double($0) }
    guard d.count >= 4, d[2] > 0, d[3] > 0 else { throw RecordingError.noScreen }
    r.display = (d[0], d[1], d[2], d[3])
    guard r.rows.count >= 500 else { throw RecordingError.tooFewMoves(r.rows.count) }
    return r
}

struct Window { let speed, gain: Double }

let referenceWidth = 1920.0
let pauseGap = 0.05, windowReports = 4, minWindowCounts = 40.0
let bandEdges: [Double] = [0, 50, 100, 200, 400, 800, 1600, 3200, 6400, 12800, 1e9]
let minPerBand = 15

func windows(_ r: Recording) -> [Window] {
    func edge(_ w: Row) -> Bool {
        let d = r.display
        return w.cx <= d.x + 1 || w.cx >= d.x + d.w - 2 || w.cy <= d.y + 1 || w.cy >= d.y + d.h - 2
    }
    let others = r.others.sorted()
    func nearOther(_ t0: Double, _ t1: Double) -> Bool {
        var lo = 0, hi = others.count                 // the first mark at or after t0 - 50 ms
        while lo < hi { let m = (lo + hi) / 2; if others[m] < t0 - pauseGap { lo = m + 1 } else { hi = m } }
        return lo < others.count && others[lo] <= t1 + pauseGap
    }
    var out: [Window] = [], stroke: [Row] = []
    func finish() {
        // A window is 4 reports, or longer for slow moves until the mouse has moved at least 40 counts: with fewer, the
        // cursor's whole-pixel steps are most of what a window sees and the gain reads high.
        var i = 0
        while i + windowReports < stroke.count {
            var j = i + windowReports
            while j < stroke.count - 1 && hypot(stroke[j].fx - stroke[i].fx, stroke[j].fy - stroke[i].fy) < minWindowCounts { j += 1 }
            let a = stroke[i], b = stroke[j]; i = j
            let dt = b.t - a.t, dc = hypot(b.fx - a.fx, b.fy - a.fy), dp = hypot(b.cx - a.cx, b.cy - a.cy)
            guard dt > 0, dc >= 2, !edge(a), !edge(b), !nearOther(a.t, b.t) else { continue }
            out.append(Window(speed: dc / dt, gain: dp / dc * referenceWidth / r.display.w))
        }
        stroke = []
    }
    for row in r.rows {
        if let last = stroke.last, row.t - last.t > pauseGap { finish() }
        stroke.append(row)
    }
    finish()
    return out
}

/// Report rate inside strokes, from the median gap between reports.
func reportRate(_ r: Recording) -> Double {
    var gaps: [Double] = []
    for i in 1..<r.rows.count { let g = r.rows[i].t - r.rows[i - 1].t; if g > 0 && g <= pauseGap { gaps.append(g) } }
    return gaps.isEmpty ? 0 : 1 / gaps.sorted()[gaps.count / 2]
}

struct Band { let lo, hi: Double; let n: Int; let speed, gain, p25, p75: Double }

func median(_ v: [Double]) -> Double {
    let s = v.sorted()
    return s.count % 2 == 1 ? s[s.count / 2] : (s[s.count / 2 - 1] + s[s.count / 2]) / 2
}

/// One row per speed range with at least 15 windows: the median speed and the median px per count (at 1920 px).
func bands(_ w: [Window]) -> [Band] {
    zip(bandEdges, bandEdges.dropFirst()).compactMap { lo, hi in
        let inBand = w.filter { $0.speed >= lo && $0.speed < hi }
        guard inBand.count >= minPerBand else { return nil }
        let g = inBand.map(\.gain).sorted(), q = { (p: Double) in g[min(g.count - 1, Int(p * Double(g.count)))] }
        return Band(lo: lo, hi: hi, n: inBand.count, speed: median(inBand.map(\.speed)), gain: median(g), p25: q(0.25), p75: q(0.75))
    }
}

// ---------------------------------------------------------------- the curve macOS applies

let resolution = 400.0      // the mouse resolution value macOS is given (counts per "inch")

/// What macOS's pointer filter turns a mouse speed into: x = counts per report scaled by 67 / resolution,
/// f(x) = a x + (b x)^2 + (c x)^3 up to the tangent speed, then its tangent line; gain = f(x) / x * 96 / resolution.
/// Pixels moved per mouse count, for a hand speed and a mouse report rate.
func gain(countsPerSecond: Double, reportHz: Double, scale s: Double, fit: Fit) -> Double {
    let a = fit.a * s, b = fit.b * s.squareRoot(), c = fit.c * pow(s, 1.0 / 3)
    let x = countsPerSecond / reportHz * 67 / resolution, T = fit.tangent
    func f(_ x: Double) -> Double { a * x + pow(b * x, 2) + pow(c * x, 3) }
    let y = x <= T ? f(x) : f(T) + (a + 2 * b * b * T + 3 * c * c * c * T * T) * (x - T)
    return y / x * 96 / resolution
}

struct CurveFit {
    let fit: Fit, reportHz: Double
    let bands: [Band], maxError: Double, rmsError: Double
    let moves: Int, seconds: Double, windows: Int
}

/// Solves the small least-squares problem for the given columns (at most 3) by normal equations; nil when singular.
private func solve(_ cols: [[Double]], _ y: [Double]) -> [Double]? {
    let n = cols.count
    var m = [[Double]](repeating: [Double](repeating: 0, count: n + 1), count: n)
    for i in 0..<n {
        for j in 0..<n { m[i][j] = zip(cols[i], cols[j]).map(*).reduce(0, +) }
        m[i][n] = zip(cols[i], y).map(*).reduce(0, +)
    }
    for i in 0..<n {
        guard let p = (i..<n).max(by: { abs(m[$0][i]) < abs(m[$1][i]) }), abs(m[p][i]) > 1e-12 else { return nil }
        m.swapAt(i, p)
        for r in 0..<n where r != i {
            let f = m[r][i] / m[i][i]
            for c in i...n { m[r][c] -= f * m[i][c] }
        }
    }
    return (0..<n).map { m[$0][n] / m[$0][$0] }
}

/// Fits macOS's curve (a, b, c, tangent) to the measured bands, by relative error, every speed range counting once.
/// For a fixed tangent speed the gain is linear in a, b^2 and c^3, so each tangent is solved exactly (with the three
/// coefficients kept at zero or above) and the best tangent wins.
func fitBands(_ bs: [Band], reportHz hz: Double) -> (fit: Fit, maxError: Double, rmsError: Double)? {
    let use = bs.filter { $0.lo >= 100 }
    guard use.count >= 3, hz > 0 else { return nil }
    let k = 96 / resolution
    let xs = use.map { $0.speed / hz * 67 / resolution }, ys = use.map { $0.gain }
    var best: (cost: Double, a: Double, B: Double, C: Double, T: Double)?
    var T = 1.0
    while T <= 30 {
        // columns of gain / k: a * 1 + B * h1 + C * h2, each divided by the measured gain (relative error)
        let c0 = zip(xs, ys).map { _, y in 1 / y }
        let c1 = zip(xs, ys).map { x, y in (x <= T ? x : 2 * T - T * T / x) / y }
        let c2 = zip(xs, ys).map { x, y in (x <= T ? x * x : 3 * T * T - 2 * T * T * T / x) / y }
        let target = ys.map { _ in 1.0 / k }
        let all = [c0, c1, c2]
        for mask in 1..<8 {
            let idx = (0..<3).filter { mask & (1 << $0) != 0 }
            guard let sol = solve(idx.map { all[$0] }, target), sol.allSatisfy({ $0 >= -1e-12 }) else { continue }
            var th = [0.0, 0.0, 0.0]
            for (j, i) in idx.enumerated() { th[i] = max(0, sol[j]) }
            let cost = (0..<use.count).map { i -> Double in
                let g = th[0] * c0[i] + th[1] * c1[i] + th[2] * c2[i]
                return pow(g * k - 1, 2)
            }.reduce(0, +)
            if best == nil || cost < best!.cost - 1e-15 { best = (cost, th[0], th[1], th[2], T) }
        }
        T += 0.25
    }
    guard let b = best else { return nil }
    let fit = Fit(a: b.a, b: b.B.squareRoot(), c: cbrt(b.C), tangent: b.T)
    let errs = zip(use, ys).map { band, y in gain(countsPerSecond: band.speed, reportHz: hz, scale: 1, fit: fit) / y - 1 }
    return (fit, errs.map(abs).max() ?? 0, (errs.map { $0 * $0 }.reduce(0, +) / Double(errs.count)).squareRoot())
}

func curveFromRecording(_ r: Recording) throws -> CurveFit {
    let w = windows(r), bs = bands(w), hz = reportRate(r)
    guard let f = fitBands(bs.filter { $0.lo >= 100 }, reportHz: hz) else { throw RecordingError.tooFewSpeeds(bs.filter { $0.lo >= 100 }.count) }
    return CurveFit(fit: f.fit, reportHz: hz, bands: bs, maxError: f.maxError, rmsError: f.rmsError,
                    moves: r.rows.count, seconds: (r.rows.last?.t ?? 0) - (r.rows.first?.t ?? 0), windows: w.count)
}

/// The text the app shows after loading: what was in the file and how well the curve matches it.
func curveSummary(_ c: CurveFit) -> String {
    var s = String(format: "%d moves over %.0f s, mouse reporting %.0f times a second.\n", c.moves, c.seconds, c.reportHz)
    s += String(format: "The curve matches your measurements within %.0f%% in every speed range (typical %.0f%%).\n\n", c.maxError * 100, c.rmsError * 100)
    s += "counts/s       windows   measured   curve (px per count)\n"
    for b in c.bands where b.lo >= 100 {
        let range = b.hi > 1e8 ? String(format: "%.0f+", b.lo) : String(format: "%.0f-%.0f", b.lo, b.hi)
        let model = gain(countsPerSecond: b.speed, reportHz: c.reportHz, scale: 1, fit: c.fit)
        s += range.padding(toLength: 14, withPad: " ", startingAt: 0) + String(format: "%7d   %8.3f   %8.3f\n", b.n, b.gain, model)
    }
    return s
}
