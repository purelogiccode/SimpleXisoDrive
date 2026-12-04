#!/usr/bin/env bash
# Builds the Linux release packages for one runtime identifier.
#
# Usage: package-linux.sh <version> <linux-x64|linux-arm64> <binary> <output-dir>
#
# Produces:
#   release_<version>_<rid>.tar.gz
#   release_<version>_<rid>.deb
#   release_<version>_<rid>.rpm
#   release_<version>_<rid>.AppImage

set -euo pipefail

if [[ $# -ne 4 ]]; then
    echo "usage: $0 <version> <linux-x64|linux-arm64> <binary> <output-dir>" >&2
    exit 2
fi

version=$1
rid=$2
binary=$3
output_dir=$4

case "$rid" in
    linux-x64)
        deb_arch=amd64
        rpm_arch=x86_64
        appimage_arch=x86_64
        host_arch=x64
        ;;
    linux-arm64)
        deb_arch=arm64
        rpm_arch=aarch64
        appimage_arch=aarch64
        host_arch=arm64
        ;;
    *)
        echo "unsupported runtime identifier: $rid" >&2
        exit 2
        ;;
esac

case "$(uname -m)" in
    x86_64 | amd64) actual_arch=x64 ;;
    aarch64 | arm64) actual_arch=arm64 ;;
    *)
        echo "unsupported host architecture: $(uname -m)" >&2
        exit 2
        ;;
esac

if [[ "$actual_arch" != "$host_arch" ]]; then
    echo "error: $rid must be packaged on a $host_arch runner (host is $actual_arch)" >&2
    exit 1
fi

if [[ ! -f "$binary" ]]; then
    echo "error: binary not found: $binary" >&2
    exit 1
fi

script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
repo_root=$(cd -- "$script_dir/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

flat="$work/flat"
stage="$work/stage"
deb_root="$work/deb"
appdir="$work/AppDir"

mkdir -p "$flat" "$stage/usr/bin" "$stage/usr/share/doc/simplexisodrive" \
    "$stage/usr/share/applications" "$stage/usr/share/icons/hicolor/512x512/apps" \
    "$deb_root" "$appdir" "$output_dir"

install -m 0755 "$binary" "$flat/SimpleXisoDrive"
install -m 0644 "$repo_root/ReadMe.md" "$flat/ReadMe.md"
install -m 0644 "$repo_root/WhatsNew.md" "$flat/WhatsNew.md"
install -m 0644 "$repo_root/LICENSE.txt" "$flat/LICENSE.txt"

install -m 0755 "$binary" "$stage/usr/bin/SimpleXisoDrive"
install -m 0644 "$repo_root/ReadMe.md" "$stage/usr/share/doc/simplexisodrive/ReadMe.md"
install -m 0644 "$repo_root/WhatsNew.md" "$stage/usr/share/doc/simplexisodrive/WhatsNew.md"
install -m 0644 "$repo_root/LICENSE.txt" "$stage/usr/share/doc/simplexisodrive/LICENSE.txt"
install -m 0644 "$repo_root/SimpleXisoDrive/icon/xiso.png" \
    "$stage/usr/share/icons/hicolor/512x512/apps/simplexisodrive.png"

# tar.gz: portable archive with the executable and documentation.
tar -C "$flat" -czf "$output_dir/release_${version}_${rid}.tar.gz" \
    SimpleXisoDrive ReadMe.md WhatsNew.md LICENSE.txt

# .deb
cp -a "$stage/." "$deb_root/"
mkdir -p "$deb_root/DEBIAN"
install -m 0644 "$repo_root/LICENSE.txt" "$deb_root/usr/share/doc/simplexisodrive/copyright"
installed_size=$(du -sk "$deb_root" | cut -f1)
cat > "$deb_root/DEBIAN/control" <<EOF
Package: simplexisodrive
Version: $version
Section: utils
Priority: optional
Architecture: $deb_arch
Installed-Size: $installed_size
Maintainer: PureLogicCode <purelogiccode@users.noreply.github.com>
Homepage: https://github.com/purelogiccode/SimpleXisoDrive
Depends: libfuse3-3
Recommends: dotnet-runtime-11.0, fuse3
Description: Read-only mount utility for Xbox disc images
 SimpleXisoDrive mounts Xbox ISO/XISO, CISO/CCI, CHD, ZArchive and
 Xbox 360 GOD/SVOD containers as read-only virtual file systems.
 .
 This package contains a framework-dependent build and requires the
 .NET 11.0 Runtime and FUSE 3.
EOF
dpkg-deb --build --root-owner-group "$deb_root" "$output_dir/release_${version}_${rid}.deb"

# .rpm
rpm_root="$work/rpmbuild"
mkdir -p "$rpm_root"
spec="$work/simplexisodrive.spec"
cat > "$spec" <<EOF
# The .NET single-file apphost embeds the application after the ELF image;
# rpmbuild's default brp-strip would truncate that payload. Keep the binary intact.
%global debug_package %{nil}
%global __os_install_post %{nil}

Name: simplexisodrive
Version: $version
Release: 1
Summary: Read-only mount utility for Xbox disc images
License: GPL-3.0-only
URL: https://github.com/purelogiccode/SimpleXisoDrive
BuildArch: $rpm_arch
Requires: fuse3-libs
Recommends: dotnet-runtime-11.0
%description
SimpleXisoDrive mounts Xbox ISO/XISO, CISO/CCI, CHD, ZArchive and
Xbox 360 GOD/SVOD containers as read-only virtual file systems.

This package contains a framework-dependent build and requires the
.NET 11.0 Runtime and FUSE 3.
%install
install -d %{buildroot}%{_bindir}
install -m 0755 %{_sourcedir}/SimpleXisoDrive %{buildroot}%{_bindir}/SimpleXisoDrive
install -d %{buildroot}%{_docdir}/simplexisodrive
install -m 0644 %{_sourcedir}/ReadMe.md %{buildroot}%{_docdir}/simplexisodrive/ReadMe.md
install -m 0644 %{_sourcedir}/WhatsNew.md %{buildroot}%{_docdir}/simplexisodrive/WhatsNew.md
install -m 0644 %{_sourcedir}/LICENSE.txt %{buildroot}%{_docdir}/simplexisodrive/LICENSE.txt
%files
%{_bindir}/SimpleXisoDrive
%{_docdir}/simplexisodrive/ReadMe.md
%{_docdir}/simplexisodrive/WhatsNew.md
%{_docdir}/simplexisodrive/LICENSE.txt
%changelog
* $(date "+%a %b %d %Y") PureLogicCode <purelogiccode@users.noreply.github.com> - $version-1
- Release $version
EOF
rpmbuild -bb --define "_topdir $rpm_root" --define "_sourcedir $flat" "$spec"
rpm_path=$(find "$rpm_root/RPMS" -type f -name '*.rpm' -print -quit)
if [[ -z "$rpm_path" ]]; then
    echo "error: rpmbuild did not produce an RPM" >&2
    exit 1
fi
cp "$rpm_path" "$output_dir/release_${version}_${rid}.rpm"

# .AppImage
cp -a "$stage/." "$appdir/"
install -m 0644 "$repo_root/SimpleXisoDrive/icon/xiso.png" "$appdir/simplexisodrive.png"
install -m 0644 "$repo_root/SimpleXisoDrive/icon/xiso.png" "$appdir/.DirIcon"
cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
HERE=$(dirname "$(readlink -f "$0")")
exec "$HERE/usr/bin/SimpleXisoDrive" "$@"
EOF
chmod 0755 "$appdir/AppRun"
cat > "$appdir/simplexisodrive.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=SimpleXisoDrive
Comment=Mount Xbox disc images read-only
Exec=SimpleXisoDrive
Icon=simplexisodrive
Terminal=true
Categories=Utility;FileTools;
EOF

appimagetool="$work/appimagetool"
curl --fail --silent --show-error --location \
    "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-${appimage_arch}.AppImage" \
    --output "$appimagetool"
chmod 0755 "$appimagetool"
ARCH="$appimage_arch" APPIMAGE_EXTRACT_AND_RUN=1 "$appimagetool" \
    --no-appstream "$appdir" "$output_dir/release_${version}_${rid}.AppImage"

echo "Created:"
ls -l "$output_dir/release_${version}_${rid}.tar.gz" \
    "$output_dir/release_${version}_${rid}.deb" \
    "$output_dir/release_${version}_${rid}.rpm" \
    "$output_dir/release_${version}_${rid}.AppImage"
