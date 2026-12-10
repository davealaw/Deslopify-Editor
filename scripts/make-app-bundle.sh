#!/usr/bin/env bash
#
# Assembles a double-clickable Deslopify.app for local use.
#
# Used two ways: locally, so you can stop starting the app from a terminal, and by
# .github/workflows/release.yml, which runs it once per RID for the downloads.
# There is no Developer ID signing, no notarization and no universal binary: the
# bundle is ad-hoc signed, and a downloaded copy needs the one-time "Open Anyway"
# step in the README. Defaults to the architecture of this machine.
#
#   scripts/make-app-bundle.sh [--rid osx-arm64] [--configuration Release] [--output dist]
#
# The finished bundle is ad-hoc signed with `codesign --force --deep --sign -`.
# Signing the BUNDLE matters: .NET signs its own inner binaries during publish,
# but an unsigned enclosing bundle is what Gatekeeper refuses to launch on
# Apple Silicon.

set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# Defaults to the host architecture: an Intel Mac gets osx-x64, everything else
# osx-arm64. Cross-arch output is a release concern, not a local one.
case "$(uname -m)" in
  x86_64) HOST_RID="osx-x64" ;;
  *)      HOST_RID="osx-arm64" ;;
esac

RID="$HOST_RID"
CONFIGURATION="Release"
OUTPUT_DIR="$REPO_ROOT/dist"

# CFBundleName is the MENU BAR name, so it stays short — macOS truncates the app menu
# title past about 15 characters. It must match `AppInfo.MenuBarName`, which sets
# Application.Name; the menu bar reads that, not this, and both have to say the same thing.
# The long name goes in CFBundleDisplayName, which is what Finder and the About box use.
BUNDLE_NAME="Deslopify"
BUNDLE_DISPLAY_NAME="Deslopify Editor"
BUNDLE_ID="com.davealaw.deslopify"
EXECUTABLE="Deslopify.App"
MIN_MACOS="13.0"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --rid)           RID="$2"; shift 2 ;;
    --configuration) CONFIGURATION="$2"; shift 2 ;;
    --output)        OUTPUT_DIR="$2"; shift 2 ;;
    -h|--help)       sed -n '2,20p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "This script builds a macOS .app bundle and only runs on macOS." >&2
  exit 1
fi

# The version comes from the PROJECT — <Version> in Directory.Build.props — so the plist,
# the assembly and the About box cannot disagree. It used to come from `git describe`,
# which with no tags in the repo turned a commit hash into a version: the last bundle
# built this way claimed to be version "2".
VERSION="$(dotnet msbuild "$REPO_ROOT/src/Deslopify.App/Deslopify.App.csproj" \
  -getProperty:Version -nologo 2>/dev/null | tr -d '[:space:]')"

# CFBundleShortVersionString must be one to three integers separated by periods, and
# notarization rejects a bundle without it. Refuse to build rather than substitute a
# placeholder that would then ship as the app's version.
if [[ ! "$VERSION" =~ ^[0-9]+(\.[0-9]+){0,2}$ ]]; then
  echo "Could not read a usable <Version> from the project (got: '${VERSION:-<empty>}')." >&2
  echo "Set <Version> in Directory.Build.props to N, N.N or N.N.N." >&2
  exit 1
fi

# The commit, threaded through publish: .NET appends SourceRevisionId to
# AssemblyInformationalVersion, which is where AppInfo picks it up for the About box.
# A build from a dirty tree says so — "which build is this?" is the first question a bug
# report has to answer.
REVISION="$(git -C "$REPO_ROOT" rev-parse --short HEAD 2>/dev/null || true)"
if [[ -n "$REVISION" ]] && ! git -C "$REPO_ROOT" diff --quiet HEAD 2>/dev/null; then
  REVISION="$REVISION-dirty"
fi

APP="$OUTPUT_DIR/$BUNDLE_NAME.app"
PUBLISH_DIR="$REPO_ROOT/artifacts/publish/$RID"

echo "==> Publishing $EXECUTABLE ($CONFIGURATION, $RID)"
rm -rf "$PUBLISH_DIR"
dotnet publish "$REPO_ROOT/src/Deslopify.App/Deslopify.App.csproj" \
  --configuration "$CONFIGURATION" \
  --runtime "$RID" \
  --self-contained true \
  --output "$PUBLISH_DIR" \
  -p:SourceRevisionId="$REVISION" \
  --nologo

if [[ ! -x "$PUBLISH_DIR/$EXECUTABLE" ]]; then
  echo "Publish did not produce an executable at $PUBLISH_DIR/$EXECUTABLE" >&2
  exit 1
fi

echo "==> Assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUBLISH_DIR/." "$APP/Contents/MacOS/"

ICON_SOURCE="$REPO_ROOT/packaging/$BUNDLE_NAME.icns"
if [[ -f "$ICON_SOURCE" ]]; then
  cp "$ICON_SOURCE" "$APP/Contents/Resources/$BUNDLE_NAME.icns"
else
  # Not fatal — the app runs with a generic icon — but say so rather than
  # leaving it to be noticed in the Dock.
  echo "    warning: $ICON_SOURCE missing; run scripts/make-icon.py. Using the generic icon." >&2
fi

# The licence and attributions travel inside the bundle, so a downloaded copy carries them.
# This has to happen before signing: anything added afterwards invalidates the signature.
cp "$REPO_ROOT/LICENSE" "$REPO_ROOT/NOTICE" "$APP/Contents/Resources/"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>              <string>$BUNDLE_NAME</string>
    <key>CFBundleDisplayName</key>       <string>$BUNDLE_DISPLAY_NAME</string>
    <key>CFBundleIdentifier</key>        <string>$BUNDLE_ID</string>
    <key>CFBundleExecutable</key>        <string>$EXECUTABLE</string>
    <key>CFBundleIconFile</key>          <string>$BUNDLE_NAME</string>
    <key>CFBundlePackageType</key>       <string>APPL</string>
    <!-- Both from the project's <Version>. They are equal on purpose: CFBundleVersion is
         a build number only the App Store requires to increment, and inventing a second
         number here would put a version in the bundle that nothing else in the repo
         states. A release pipeline that needs distinct builds should override it. -->
    <key>CFBundleShortVersionString</key><string>$VERSION</string>
    <key>CFBundleVersion</key>           <string>$VERSION</string>
    <key>LSMinimumSystemVersion</key>    <string>$MIN_MACOS</string>
    <key>NSHighResolutionCapable</key>   <true/>
    <key>CFBundleDocumentTypes</key>
    <array>
        <dict>
            <key>CFBundleTypeName</key>  <string>Manuscript</string>
            <key>CFBundleTypeRole</key>  <string>Editor</string>
            <key>LSItemContentTypes</key>
            <array>
                <string>public.plain-text</string>
                <string>net.daringfireball.markdown</string>
            </array>
        </dict>
        <dict>
            <!-- Viewer, not Editor: .docx import is read-only (SPEC §10). -->
            <key>CFBundleTypeName</key>  <string>Word document</string>
            <key>CFBundleTypeRole</key>  <string>Viewer</string>
            <key>LSItemContentTypes</key>
            <array>
                <string>org.openxmlformats.wordprocessingml.document</string>
            </array>
        </dict>
    </array>
</dict>
</plist>
PLIST

echo "==> Ad-hoc signing the bundle"
codesign --force --deep --sign - "$APP"

echo "==> Verifying the signature"
if ! codesign --verify --strict --verbose=2 "$APP"; then
  echo "Signature verification FAILED — the bundle would bounce in the Dock." >&2
  exit 1
fi
codesign --display --verbose=2 "$APP" 2>&1 | sed 's/^/    /'

echo
echo "Built $APP ($RID, $CONFIGURATION, version $VERSION${REVISION:+, $REVISION})"
echo "Ad-hoc signed: runs here as-is. A copy downloaded on another Mac needs the"
echo "one-time Open Anyway step in the README (no Developer ID, no notarization)."
echo "    open \"$APP\""
