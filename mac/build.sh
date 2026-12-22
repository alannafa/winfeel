#!/bin/zsh
# Builds the public WinFeel zip. Always ad-hoc signed: the Apple Development certificate on this Mac
# contains a personal email address, so it must never sign a public build.
set -e
HERE="${0:A:h}"; V=1.1; W=$(mktemp -d "${TMPDIR:-/tmp}/winfeel-public.XXXXXX"); APP="$W/WinFeel/WinFeel.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" "$W/i.iconset"; cp "$HERE/WinFeel.swift" "$HERE/CurveFile.swift" "$HERE/CurveFileChecks.swift" "$HERE/icon.swift" "$W/"; cd "$W"
for a in arm64 x86_64; do swiftc -O -parse-as-library -file-prefix-map "$W=." WinFeel.swift CurveFile.swift CurveFileChecks.swift -target $a-apple-macos13.0 -o bin-$a; done
lipo -create bin-arm64 bin-x86_64 -output "$APP/Contents/MacOS/WinFeel"; strip -x "$APP/Contents/MacOS/WinFeel"
swiftc icon.swift -o mkicon && ./mkicon i.iconset && iconutil -c icns i.iconset -o "$APP/Contents/Resources/WinFeel.icns"
cat > "$APP/Contents/Info.plist" <<P
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.blendlogic.winfeel</string><key>CFBundleName</key><string>WinFeel</string>
<key>CFBundleExecutable</key><string>WinFeel</string><key>CFBundleIconFile</key><string>WinFeel</string>
<key>CFBundlePackageType</key><string>APPL</string><key>CFBundleShortVersionString</key><string>$V</string>
<key>CFBundleVersion</key><string>1</string><key>LSUIElement</key><true/><key>LSMinimumSystemVersion</key><string>13.0</string>
</dict></plist>
P
codesign --force --sign - "$APP"; codesign --verify --strict "$APP"
"$APP/Contents/MacOS/WinFeel" --selftest
cp "$HERE/../README.md" "$W/WinFeel/README.md"; xattr -cr "$W/WinFeel"
OUT="$HOME/Library/Caches/winfeel-public"; mkdir -p "$OUT"; rm -f "$OUT/WinFeel-$V.zip"
ditto -c -k --norsrc --noextattr --keepParent "$W/WinFeel" "$OUT/WinFeel-$V.zip"
# Leak gate: no home paths, build paths, email addresses or links in any file that ships.
if grep -raliE "/Users/|/private/|/var/folders|/Volumes/|[A-Za-z0-9._+-]+@[A-Za-z0-9.-]+\.[a-z]{2,}|https?://[^w]" "$W/WinFeel"; then echo "LEAK GATE FAILED"; rm "$OUT/WinFeel-$V.zip"; exit 1; fi
echo "leak gate clean"; shasum -a 256 "$OUT/WinFeel-$V.zip"; echo "$W"
