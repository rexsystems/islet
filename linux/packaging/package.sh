#!/usr/bin/env bash
# Builds Islet's Linux packages from a release binary: .tar.gz always, .deb with dpkg-deb,
# .rpm with rpmbuild and .AppImage with appimagetool, each when that tool is installed.
#
#   packaging/package.sh            # from linux/, after `cargo build --release`
#   APPIMAGETOOL=/path/to/appimagetool packaging/package.sh
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/.." && pwd)"
version="$(grep -m1 '^version' "$root/Cargo.toml" | cut -d'"' -f2)"
arch="$(uname -m)"
bin="$root/target/release/islet"
out="$root/target/packages"
[ -x "$bin" ] || { echo "Build first: cargo build --release" >&2; exit 1; }
rm -rf "$out" && mkdir -p "$out"

# One tree laid out like /usr, reused by every format.
stage="$out/stage/usr"
install -Dm755 "$bin" "$stage/bin/islet"
install -Dm644 "$here/me.rexsystems.Islet.desktop" "$stage/share/applications/me.rexsystems.Islet.desktop"
install -Dm644 "$here/me.rexsystems.Islet.svg" "$stage/share/icons/hicolor/scalable/apps/me.rexsystems.Islet.svg"
install -Dm644 "$here/me.rexsystems.Islet.metainfo.xml" "$stage/share/metainfo/me.rexsystems.Islet.metainfo.xml"
mkdir -p "$stage/share/plasma/plasmoids"
cp -r "$root/plasmoid/me.rexsystems.islet" "$stage/share/plasma/plasmoids/"
install -Dm644 "$root/README.md" "$stage/share/doc/islet/README.md"

tar -C "$out/stage" -czf "$out/islet-$version-linux-$arch.tar.gz" usr
echo "tar.gz: $out/islet-$version-linux-$arch.tar.gz"

if command -v dpkg-deb >/dev/null; then
  deb="$out/deb"
  mkdir -p "$deb/DEBIAN"
  cp -r "$out/stage/usr" "$deb/"
  darch="$(dpkg --print-architecture 2>/dev/null || echo amd64)"
  cat > "$deb/DEBIAN/control" <<CONTROL
Package: islet
Version: $version
Section: sound
Priority: optional
Architecture: $darch
Depends: libc6, libxkbcommon0, libxkbcommon-x11-0, libvulkan1, libfontconfig1, libfreetype6, libxcb1, libwayland-client0
Recommends: pipewire-pulse | pulseaudio, xdg-desktop-portal
Maintainer: Rex Systems <https://github.com/rexsystems>
Homepage: https://github.com/rexsystems/islet
Description: A small island for the top of your screen
 Now playing from any MPRIS player, synced lyrics, a timer, clipboard
 history, and shortcuts into Tarn and Azalea.
CONTROL
  dpkg-deb --root-owner-group --build "$deb" "$out/islet_${version}_${darch}.deb" >/dev/null
  echo "deb: $out/islet_${version}_${darch}.deb"
fi

if command -v rpmbuild >/dev/null; then
  top="$out/rpm"
  mkdir -p "$top"/{BUILD,RPMS,SOURCES,SPECS,SRPMS}
  sed "s/@VERSION@/$version/" "$here/islet.spec" > "$top/SPECS/islet.spec"
  rpmbuild --quiet -bb --define "_topdir $top" --define "stage $out/stage" "$top/SPECS/islet.spec"
  find "$top/RPMS" -name '*.rpm' -exec mv {} "$out/" \;
  ls "$out"/*.rpm | sed 's/^/rpm: /'
fi

tool="${APPIMAGETOOL:-$(command -v appimagetool || true)}"
if [ -n "$tool" ]; then
  app="$out/Islet.AppDir"
  cp -r "$out/stage" "$app"
  cp "$here/me.rexsystems.Islet.desktop" "$app/me.rexsystems.Islet.desktop"
  sed -i 's/^Exec=islet --toggle/Exec=islet --open/' "$app/me.rexsystems.Islet.desktop"
  cp "$here/me.rexsystems.Islet.svg" "$app/me.rexsystems.Islet.svg"
  # appimagetool wants a PNG thumbnail as .DirIcon.
  if command -v rsvg-convert >/dev/null; then
    rsvg-convert -w 256 -h 256 "$here/me.rexsystems.Islet.svg" -o "$app/.DirIcon"
  elif command -v magick >/dev/null; then
    magick -background none "$here/me.rexsystems.Islet.svg" -resize 256x256 "png:$app/.DirIcon"
  fi
  cat > "$app/AppRun" <<'RUN'
#!/bin/sh
here="$(dirname "$(readlink -f "$0")")"
exec "$here/usr/bin/islet" "$@"
RUN
  chmod +x "$app/AppRun"
  ARCH="$arch" "$tool" --no-appstream "$app" "$out/Islet-$version-$arch.AppImage" >/dev/null
  echo "AppImage: $out/Islet-$version-$arch.AppImage"
fi
