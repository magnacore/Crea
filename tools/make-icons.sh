#!/usr/bin/env bash
# Crea's icon in every size the packages and the app use, from one master image.
#
#   tools/make-icons.sh [master.png]
#
# The master (default packaging/icons/crea.png, 1024x1024 RGBA) is normalised in place when it is
# given as an argument: alpha below 2% (invisible noise left by the drawing tool) becomes fully
# transparent, and fully transparent pixels lose their colour, so the PNG compresses well.
# Writes packaging/icons/crea-<size>.png (the freedesktop sizes the AppImage installs; 64 is the
# tray icon, 256 the window icon) and packaging/icons/crea.ico (Windows: crea.exe's icon).
# The outputs are committed; run this only when the master changes. Needs ImageMagick 7
# (`magick`) and, if present, optipng.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
dir="$root/packaging/icons"
master="$dir/crea.png"
sizes=(16 24 32 48 64 128 256 512)

die() { echo "make-icons: $*" >&2; exit 1; }
command -v magick >/dev/null 2>&1 || die "ImageMagick 7 (magick) is required"

if [[ $# -gt 0 ]]; then
    [[ -f "$1" ]] || die "no such file: $1"
    mkdir -p "$dir"
    staged="$(mktemp "$dir/.crea-XXXXXX.png")"
    trap 'rm -f -- "$staged"' EXIT
    magick "$1" -channel A -fx 'u<0.02?0:u' +channel -background none -alpha background "PNG32:$staged"
    chmod 644 "$staged" # mktemp makes it private; the master is a repository file
    mv -- "$staged" "$master"
    trap - EXIT
fi

[[ -f "$master" ]] || die "no master icon at $master"
read -r width height < <(magick identify -format '%w %h\n' "$master")
[[ "$width" == "$height" && "$width" -ge 512 ]] || die "the master must be square and at least 512 pixels (it is ${width}x${height})"

for size in "${sizes[@]}"; do
    magick "$master" -filter Lanczos -resize "${size}x${size}" -strip "PNG32:$dir/crea-$size.png"
done

# Each size drawn from the master, not from one another; 256 is stored as PNG inside the icon.
magick "$master" -strip -define icon:auto-resize=256,128,64,48,32,24,16 "$dir/crea.ico"

if command -v optipng >/dev/null 2>&1; then
    optipng -quiet -o2 -strip all "$master" "$dir"/crea-*.png
fi

echo "Icons written to $dir"
