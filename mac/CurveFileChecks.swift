// Tests for CurveFile.swift and the command-line `--fit` used by the round-trip test (tests/roundtrip.sh).
// Nothing here touches a mouse or the screen.

import Foundation

/// The curve the test recorder plays: a Windows-style piecewise-linear table (SmoothMouseXCurve / YCurve of a stock
/// Windows install). It is not in the family the app fits, so the error it shows is the real error of the method.
func windowsStyleGain(_ cps: Double) -> Double {
    let X: [Double] = [0, 0.43, 1.25, 3.86, 40], Y: [Double] = [0, 1.0703, 4.1406, 18.9844, 443.75]
    let x = max(cps / 1000, 1e-6)
    var i = 1; while i < X.count - 1 && x > X[i] { i += 1 }
    let y = Y[i - 1] + (x - X[i - 1]) / (X[i] - X[i - 1]) * (Y[i] - Y[i - 1])
    return y / x * 0.0687
}

func truthGain(_ name: String) -> ((Double) -> Double)? {
    switch name {
    case "windows": return windowsStyleGain
    case "flat": return { _ in 0.25 }
    default: return nil
    }
}

/// `WinFeel --fit file.csv [--truth windows|flat]`: print what the loader makes of a recording; with --truth, the
/// error against the known curve. Exit 0 when the worst error is within 10%.
func fitCommand(_ args: [String]) -> Never {
    guard let path = args.first, let text = try? String(contentsOfFile: path, encoding: .utf8) else { print("usage: --fit file.csv [--truth windows|flat]"); exit(2) }
    do {
        let rec = try parseRecording(text), c = try curveFromRecording(rec)
        print(curveSummary(c))
        print(String(format: "fit a=%.4f b=%.4f c=%.4f tangent=%.2f", c.fit.a, c.fit.b, c.fit.c, c.fit.tangent))
        guard let ti = args.firstIndex(of: "--truth"), ti + 1 < args.count, let truth = truthGain(args[ti + 1]) else { exit(0) }
        // Compare at every speed the recording measured (200 counts/s up), against the known curve at the file's screen width.
        let ratio = referenceWidth / rec.display.w
        var worst = 0.0, sum = 0.0, n = 0
        print("\ncounts/s   known curve   loaded curve   difference")
        for b in c.bands where b.lo >= 200 {
            for v in [b.lo * 1.0, sqrt(b.lo * min(b.hi, 25600)), min(b.hi, 25600) * 0.97] {
                let t = truth(v) * ratio, m = gain(countsPerSecond: v, reportHz: c.reportHz, scale: 1, fit: c.fit)
                let e = m / t - 1; worst = max(worst, abs(e)); sum += e * e; n += 1
                if v == sqrt(b.lo * min(b.hi, 25600)) { print(String(format: "%7.0f   %11.4f   %12.4f   %+9.1f%%", v, t, m, e * 100)) }
            }
        }
        print(String(format: "\nworst difference %.1f%%, rms %.1f%% (200 counts/s and up, three points per speed range)", worst * 100, (sum / Double(n)).squareRoot() * 100))
        exit(worst < 0.10 ? 0 : 1)
    } catch let e as RecordingError { print(e.message); exit(1) }
    catch { print("could not read file"); exit(1) }
}

func curveFileTests(_ check: (Bool, String) -> Void) {
    // The fit recovers a curve that is in its own family, exactly.
    let known = Fit(a: 0.61, b: 0.53, c: 0.25, tangent: 3.19), hz = 125.0
    let speeds: [Double] = [150, 300, 600, 1200, 2400, 4800, 9600]
    let synth = speeds.map { Band(lo: $0 * 0.75, hi: $0 * 1.5, n: 100, speed: $0, gain: gain(countsPerSecond: $0, reportHz: hz, scale: 1, fit: known), p25: 0, p75: 0) }
    if let f = fitBands(synth, reportHz: hz) {
        check(f.maxError < 0.005, String(format: "fit: a curve in the family is matched to %.2f%%", f.maxError * 100))
        let at = { (v: Double) in gain(countsPerSecond: v, reportHz: hz, scale: 1, fit: f.fit) / gain(countsPerSecond: v, reportHz: hz, scale: 1, fit: known) - 1 }
        check([100.0, 700, 3000, 12000].allSatisfy { abs(at($0)) < 0.01 }, "fit: and so is every speed in between and above")
    } else { check(false, "fit: found no curve for a curve in the family") }
    check(fitBands(Array(synth.prefix(2)), reportHz: hz) == nil, "fit: two speed ranges are not enough")

    // Parsing.
    check((try? parseRecording("hello")) == nil, "file: not a recording is refused")
    var head = "# trackfeel=1\n# units=counts\n# display=0.00,0.00,1920.00,1080.00,0.000000\nt,fingers,fx_mm,fy_mm,cx,cy\n"
    var body = ""; for i in 0..<600 { body += String(format: "%.4f,1,%d,0,%d,500\n", Double(i) * 0.008, i * 4, 100 + i) }
    if let r = try? parseRecording(head + body) {
        check(r.rows.count == 600 && r.display.w == 1920, "file: rows and screen read")
        check(windows(r).count == 60 && abs(windows(r)[0].gain - 0.25) < 1e-9 && abs(windows(r)[0].speed - 500) < 1e-6, "file: slow moves make longer windows; 500 counts/s and 0.25 px per count")
        check(abs(reportRate(r) - 125) < 1e-6, "file: report rate 125 Hz")
    } else { check(false, "file: a good file is read") }
    do { _ = try parseRecording(head + "0.0,1,1,0,5,5\n"); check(false, "file: too few moves refused") } catch { check((error as? RecordingError) == .tooFewMoves(1), "file: too few moves refused") }
    head = head.replacingOccurrences(of: "units=counts", with: "units=mm")
    do { _ = try parseRecording(head + body); check(false, "file: a touchpad recording refused") } catch { check((error as? RecordingError) == .notAMouse, "file: a touchpad recording refused") }
    do { _ = try curveFromRecording(try parseRecording("# trackfeel=1\n# units=counts\n# display=0,0,1920,1080,0\nt,f\n" + body)); check(false, "file: one speed gives no curve") } catch { check((error as? RecordingError) == .tooFewSpeeds(1), "file: one speed gives no curve") }
}
