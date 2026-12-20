#!/usr/bin/env bash
# Builds, tests and publishes Crea. Run from anywhere; it works from the repository root.
#
#   ./build.sh                  Debug build, for development and for `./build.sh test`
#   ./build.sh build            Same as above
#   ./build.sh Release          Release build
#   ./build.sh test             Debug build, then every test project
#   ./build.sh publish          Self-contained ReadyToRun build of `crea` in publish/<rid>/
#   ./build.sh translations [<liferea-po-dir>] [--check]
#                               Import liferea's translations into the <Name>.<culture>.resx
#                               files (tools/import-translations.py); --check only reports.
#   ./build.sh appimage         `publish`, then dist/Crea-<version>-<arch>.AppImage (needs
#                               appimagetool; running the image needs fuse3)
#   CREA_RID=win-x64 ./build.sh zip
#                               `publish` for Windows, then dist/Crea-<version>-win-x64.zip
#                               (works from Linux; only Windows can start the binary)
#   ./build.sh release [--dry-run]
#                               Check, build the AppImage and the Windows zip, and publish them
#                               (with SHA256SUMS) as the GitHub release of the tag on HEAD.
#                               --dry-run does everything but publish. A published release
#                               then runs `clean`.
#   ./build.sh clean            Reclaim disk space: remove what any build recreates (artifacts/,
#                               every project's bin/ and obj/, test results, other runtimes'
#                               publish folders, the Windows zip and SHA256SUMS in dist/). Keeps
#                               publish/<rid> (`crea` runs from it) and dist/'s AppImage.
#
# Anything else is passed to `dotnet build`, so `./build.sh --no-restore` works.
#
# Environment:
#   CREA_DOTNET_ROOT   the .NET SDK directory, when `dotnet` on the PATH is not the one to use
#   CREA_LIFEREA_PO    liferea's po/ folder for `translations` (default: ../liferea/po)
#   CREA_RID           the runtime identifier to publish for; defaults to this machine's
#                      (linux-x64, win-x64, osx-arm64, ...), because Crea is multi-platform
set -euo pipefail

# Where the SDK is. CREA_DOTNET_ROOT wins; otherwise the `dotnet` on the PATH, resolved through
# its symlink (Debian's dotnet-host puts it under /usr/share/dotnet). The apphost of a
# framework-dependent build needs DOTNET_ROOT to find the runtime, and the error it gives
# without one does not say so.
if [[ -n "${CREA_DOTNET_ROOT:-}" ]]; then
    DOTNET_ROOT="$CREA_DOTNET_ROOT"
elif command -v dotnet >/dev/null 2>&1; then
    DOTNET_ROOT="$(dirname "$(readlink -f "$(command -v dotnet)")")"
else
    echo "build.sh: no .NET SDK found. Install .NET 10, or set CREA_DOTNET_ROOT to its directory." >&2
    exit 1
fi
export DOTNET_ROOT
readonly DOTNET="$DOTNET_ROOT/dotnet"

readonly ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"
readonly SOLUTION="Crea.slnx"
readonly APP_PROJECT="src/Crea.App/Crea.App.csproj"

die() {
    echo "build.sh: $*" >&2
    exit 1
}

# <Version> from Directory.Build.props: the single source of the release version.
product_version() {
    local version
    version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)"
    [[ -n "$version" ]] || die "no <Version> in Directory.Build.props"
    echo "$version"
}

# The runtime identifier to publish for: CREA_RID, else this machine's portable RID.
target_rid() {
    if [[ -n "${CREA_RID:-}" ]]; then
        echo "$CREA_RID"
    else
        "$DOTNET" msbuild "$APP_PROJECT" -getProperty:NETCoreSdkPortableRuntimeIdentifier
    fi
}

cmd_test() {
    "$DOTNET" test "$SOLUTION" --configuration Debug "$@"
}

cmd_publish() {
    local version rid out staging
    version="$(product_version)"
    rid="$(target_rid)"
    # Absolute paths: MSBuild resolves a relative PublishDir against the project folder.
    out="$ROOT/publish/$rid"
    staging="$out.staging"

    # Self-contained because the packages built from this (AppImage first) must run on machines
    # with no .NET runtime installed; ReadyToRun because a desktop app
    # pays JIT time on every start otherwise (it applies only at publish). Symbols, API docs and
    # Roslyn's satellite languages are dropped: nothing reads them at runtime. The docs are still
    # generated, because the build's code-style checks (IDE0005) require them; they are only left
    # out of the published folder.
    local -a lean=(
        -p:PublishReadyToRun=true
        -p:SatelliteResourceLanguages=en
        -p:DebugType=none
        -p:PublishDocumentationFile=false
        -p:PublishReferencesDocumentationFiles=false
    )

    # Publish gets its own intermediates. A self-contained ReadyToRun publish sharing obj/ with a
    # framework-dependent Release build can produce assemblies compiled against the wrong runtime,
    # which abort at startup with no message and look perfectly normal on disk.
    #
    # Publish into a staging folder and swap it in only after it passes the checks below, so a
    # failed publish never replaces the previous good one.
    rm -rf -- "$staging"
    "$DOTNET" publish "$APP_PROJECT" --configuration Release --runtime "$rid" --self-contained true \
        --artifacts-path "$ROOT/artifacts/publish/$rid" --output "$staging" "${lean[@]}" "$@"

    local exe="$staging/crea"
    [[ "$rid" == win-* ]] && exe="$staging/crea.exe"
    [[ -f "$exe" ]] || die "publish produced no crea executable in $staging"
    [[ ! -e "$staging/plugin.json" ]] || die "a plugin manifest landed beside crea; plugin files belong in plugins/<id>"
    # A copy step that joins the folder and a file name without a separator writes beside the
    # folder ("win-x64.staginglibcef.dll"): hundreds of MB of Chromium nobody packages.
    local -a beside=()
    mapfile -t beside < <(compgen -G "$staging?*" || true)
    [[ ${#beside[@]} -eq 0 ]] \
        || die "publish wrote beside $staging (e.g. $(basename "${beside[0]}")): a copy step lost its path separator; ./build.sh clean removes them"

    # The licence travels with the binary: Crea is GPL-2.0-or-later as a port of liferea.
    cp COPYING "$staging/"

    # The bundled plugins (liferea's: tray icon, notifications, keyring, download manager, ...) go
    # to plugins/<id>/ beside the binary, where Crea looks for them. The sample is not shipped.
    local plugin id
    for plugin in "$ROOT"/plugins/Crea.Plugins.*/; do
        [[ "$(basename "$plugin")" == "Crea.Plugins.Sample" ]] && continue
        id="$(sed -n 's/^ *"id": *"\([^"]*\)".*/\1/p' "$plugin/plugin.json" | head -n 1)"
        [[ -n "$id" ]] || die "no id in $plugin/plugin.json"
        "$DOTNET" publish "$plugin" --configuration Release \
            --artifacts-path "$ROOT/artifacts/publish/plugins" --output "$staging/plugins/$id" \
            -p:DebugType=none -p:PublishDocumentationFile=false -p:PublishReferencesDocumentationFiles=false
        [[ -f "$staging/plugins/$id/plugin.json" ]] || die "the $id plugin was not published"
        # Crea shares its own assemblies with plugins, so a plugin's copy is dead weight at best.
        local dll
        for dll in "$staging/plugins/$id"/*.dll; do
            if [[ -e "$staging/$(basename "$dll")" ]]; then
                die "the $id plugin carries $(basename "$dll"), which Crea provides"
            fi
        done
    done

    # Run what is about to be used. A publish that emits a broken assembly still reports success,
    # so starting it is the only proof. --version exercises the host, the runtime and managed
    # startup, and must report the version this tree declares. Skipped when cross-publishing.
    if [[ "$rid" == "$("$DOTNET" msbuild "$APP_PROJECT" -getProperty:NETCoreSdkPortableRuntimeIdentifier)" ]]; then
        local reported
        # Time-limited: a binary that ignored --version would open the main window and never return.
        local -a limit=()
        command -v timeout >/dev/null 2>&1 && limit=(timeout 60)
        reported="$("${limit[@]}" "$exe" --version 2>/dev/null)" || die "the published crea does not start; keeping the previous publish"
        [[ "$reported" == "Crea $version" ]] \
            || die "the published crea reports '$reported', expected 'Crea $version'; keeping the previous publish"
    else
        echo "build.sh: cross-publish for $rid; the binary was not started"
    fi

    rm -rf -- "$out"
    mv -- "$staging" "$out"
    echo "Published Crea $version for $rid to $out"
}

cmd_translations() {
    local po="${CREA_LIFEREA_PO:-$ROOT/../liferea/po}"
    if [[ $# -gt 0 && "$1" != --* ]]; then
        po="$1"
        shift
    fi
    [[ -d "$po" ]] || die "no liferea po folder at $po; pass it or set CREA_LIFEREA_PO"
    python3 -I tools/import-translations.py "$po" "$@"
}

# The AppImage: one file to hand to anybody, the published folder (runtime and Chromium
# included) under usr/lib/crea with AppRun, the desktop entry, the icon and the manual. It needs
# fusermount3 (the fuse3 package) to run, not libfuse2: appimagetool's type2 runtime bundles
# libfuse itself. Chromium's sandbox is off (CefGlue), so the nosuid mount does not matter.
cmd_appimage() {
    local version rid arch appdir image lib size
    version="$(product_version)"
    rid="$(target_rid)"
    case "$rid" in
        linux-x64) arch=x86_64 ;;
        linux-arm64) arch=aarch64 ;;
        *) die "no AppImage architecture for $rid; AppImages are for Linux" ;;
    esac
    command -v appimagetool >/dev/null 2>&1 \
        || die "appimagetool is not on the PATH; Debian does not package it: https://github.com/AppImage/appimagetool/releases"

    cmd_publish
    appdir="$ROOT/dist/Crea.AppDir"
    image="$ROOT/dist/Crea-$version-$arch.AppImage"
    lib="$appdir/usr/lib/crea"
    rm -rf -- "$appdir"
    mkdir -p "$lib" "$appdir/usr/share/applications" "$appdir/usr/share/man/man1"
    cp -a "$ROOT/publish/$rid/." "$lib/"

    # The manual from the binary being packaged, never a copy; --clean so it names the default
    # folders, not this machine's (release compares it with what the binary prints).
    "$lib/crea" --clean --man | gzip -9n > "$appdir/usr/share/man/man1/crea.1.gz"

    # AppRun is started under whatever name the image was given: resolve where it really is.
    cat > "$appdir/AppRun" <<'APPRUN'
#!/bin/sh
here="$(dirname "$(readlink -f "$0")")"
exec "$here/usr/lib/crea/crea" "$@"
APPRUN
    chmod +x "$appdir/AppRun"
    cp packaging/linux/crea.desktop "$appdir/crea.desktop"
    cp packaging/linux/crea.desktop "$appdir/usr/share/applications/crea.desktop"
    # The icon (packaging/icons, made by tools/make-icons.sh) in every freedesktop size, and at
    # 256 pixels as the image's own icon (crea.png, named by the desktop entry's Icon=crea).
    for size in 16 24 32 48 64 128 256 512; do
        mkdir -p "$appdir/usr/share/icons/hicolor/${size}x${size}/apps"
        cp packaging/icons/crea-$size.png "$appdir/usr/share/icons/hicolor/${size}x${size}/apps/crea.png"
    done
    cp packaging/icons/crea-256.png "$appdir/crea.png"
    ln -s crea.png "$appdir/.DirIcon"
    if command -v desktop-file-validate >/dev/null 2>&1; then
        desktop-file-validate "$appdir/crea.desktop" || die "the desktop entry is not valid"
    fi

    [[ "$("$appdir/AppRun" --version 2>/dev/null)" == "Crea $version" ]] || die "the packaged crea does not start or reports another version"
    # dist/ holds only the current build: AppImages of earlier versions (build output, kept on their
    # release pages) go, so no stale package is mistaken for this one.
    rm -f -- "$ROOT"/dist/Crea-*-"$arch".AppImage
    ARCH="$arch" appimagetool --no-appstream "$appdir" "$image" >/dev/null 2>&1 || die "appimagetool failed"
    rm -rf -- "$appdir"

    # Run the image itself: only that proves AppRun, the layout and the runtime agree.
    [[ "$("$image" --version 2>/dev/null)" == "Crea $version" ]] \
        || die "$image does not start or reports another version (running an AppImage needs fuse3)"
    echo "Built $image"
}

# The Windows package: the published folder in a zip, under one top folder named like the zip.
# Cross-published from Linux the binary cannot be started here; CI's Windows job starts it.
cmd_zip() {
    local version rid name stage archive python
    version="$(product_version)"
    rid="$(target_rid)"
    [[ "$rid" == win-* ]] || die "zip is the Windows package; set CREA_RID=win-x64 (this machine's runtime is $rid)"
    cmd_publish
    [[ -f "$ROOT/publish/$rid/crea.exe" && -f "$ROOT/publish/$rid/libcef.dll" ]] || die "publish/$rid lacks crea.exe or Chromium"
    name="Crea-$version-$rid"
    stage="$ROOT/dist/$name"
    archive="$ROOT/dist/$name.zip"
    # Only the current build: zips of earlier versions go (build output, kept on their release pages).
    rm -rf -- "$stage" "$ROOT"/dist/Crea-*-"$rid".zip
    mkdir -p "$ROOT/dist"
    cp -a "$ROOT/publish/$rid" "$stage"
    # Python's zipfile is on every CI machine (Windows has no zip command); -c keeps the top folder.
    python="$(command -v python3 || command -v python || true)"
    [[ -n "$python" ]] || die "python is needed to write the zip"
    ( cd "$ROOT/dist" && "$python" -m zipfile -c "$name.zip" "$name" ) || die "could not write $archive"
    rm -rf -- "$stage"
    echo "Built $archive"
}

# Publishing is not a build step: the value here is the refusals, each a mistake that ships
# otherwise (an untagged or dirty build, a tag that is not the version, a manual from another
# binary or machine, an image that does not start).
cmd_release() {
    local dry_run=false version tag rid arch image published expected packaged extract
    if [[ "${1:-}" == --dry-run ]]; then
        dry_run=true
        shift
    fi

    version="$(product_version)"
    [[ -z "$(git status --porcelain)" ]] || die "the working tree is dirty; commit or stash first"
    tag="$(git describe --exact-match --tags HEAD 2>/dev/null)" || die "HEAD is not tagged; tag the release commit v$version first"
    [[ "$tag" == "v$version" ]] || die "tag $tag does not match <Version> $version in Directory.Build.props"
    command -v gh >/dev/null 2>&1 || die "gh is not installed; see https://cli.github.com"
    gh auth status >/dev/null 2>&1 || die "gh is not logged in; run: gh auth login"
    if gh release view "$tag" >/dev/null 2>&1; then
        die "$tag is already released; delete it first if you mean to replace it"
    fi

    echo "Releasing $tag"
    cmd_appimage
    # The Windows zip is cross-published: this machine cannot start it, so its version is read
    # from what it carries (CI's Windows job starts the binary).
    ( CREA_RID=win-x64 cmd_zip )
    [[ -z "$(git status --porcelain)" ]] || die "building changed the working tree (lock files?); commit that and tag again"
    local zip="$ROOT/dist/Crea-$version-win-x64.zip"
    # grep without -q: it reads to the end, so unzip never hits a closed pipe (pipefail would fail the check).
    unzip -p "$zip" "Crea-$version-win-x64/crea.deps.json" | grep "\"crea/$version\"" >/dev/null \
        || die "the Windows zip does not carry crea $version"

    rid="$(target_rid)"
    arch="$( [[ "$rid" == linux-arm64 ]] && echo aarch64 || echo x86_64 )"
    image="$ROOT/dist/Crea-$version-$arch.AppImage"
    published="$ROOT/publish/$rid/crea"

    # Everything that carries a version agrees with the tag.
    [[ "$("$published" --version)" == "Crea $version" ]] || die "the published binary does not report $version"
    [[ "$("$image" --version 2>/dev/null)" == "Crea $version" ]] || die "the AppImage does not start or does not report $version"

    # The packaged manual is what a configuration-free run of the binary prints.
    extract="$(mktemp -d)"
    trap 'rm -rf -- "$extract"' RETURN
    expected="$extract/expected.1"
    packaged="$extract/packaged.1"
    "$published" --clean --man > "$expected"
    ( cd "$extract" && "$image" --appimage-extract usr/share/man/man1/crea.1.gz >/dev/null 2>&1 ) \
        || die "could not read the manual out of the AppImage"
    gzip -dc "$extract/squashfs-root/usr/share/man/man1/crea.1.gz" > "$packaged"
    cmp -s "$expected" "$packaged" || die "the packaged manual is not what crea --clean --man prints"

    ( cd "$ROOT/dist" && sha256sum "$(basename "$image")" "$(basename "$zip")" > SHA256SUMS )
    ls -lh "$image" "$zip" "$ROOT/dist/SHA256SUMS" | awk '{ printf "  %s  %s\n", $9, $5 }'
    if $dry_run; then
        echo "--dry-run: every check passed; nothing was published. To publish:"
        echo "  gh release create $tag \"$image\" \"$zip\" dist/SHA256SUMS --verify-tag --title \"Crea $version\" --notes-from-tag"
        return 0
    fi

    # --verify-tag: never let gh create the tag from the remote's default branch.
    gh release create "$tag" "$image" "$zip" "$ROOT/dist/SHA256SUMS" --verify-tag --title "Crea $version" --notes-from-tag

    # Released: the build output has done its job and the packages are on the release page.
    # Not after a failure or a dry run (set -e stops before this line), where it makes the retry
    # quicker.
    cmd_clean
}

# Removes one piece of build output, only if git ignores it and it holds no tracked file: the
# guard that keeps a mistake in a path list from deleting source or a personal file.
remove_build_output() {
    local path="$1"
    [[ -e "$path" || -L "$path" ]] || return 0
    case "$(realpath -m -- "$path")" in
        "$ROOT"/?*) ;;
        *) die "refusing to remove $path: it is outside the repository" ;;
    esac
    git -C "$ROOT" check-ignore -q -- "$path" || die "refusing to remove $path: git does not ignore it"
    [[ -z "$(git -C "$ROOT" ls-files -- "$path")" ]] || die "refusing to remove $path: it holds tracked files"
    rm -rf -- "$path"
}

# Reclaims disk space after a release (or whenever asked): everything here is recreated by the
# next build, test, publish or package. Kept: publish/<this machine's rid>, which `crea` runs
# from, and dist/'s AppImages, the builds the user tests (each `appimage` replaces them).
cmd_clean() {
    local before after rid path
    rid="$(target_rid)"
    before="$(du -sm "$ROOT" | cut -f1)"

    remove_build_output "$ROOT/artifacts"
    remove_build_output "$ROOT/TestResults"
    remove_build_output "$ROOT/coverage"
    # Every project's build output (src/, tests/, plugins/), found by its project file.
    while IFS= read -r -d '' path; do
        remove_build_output "$(dirname "$path")/bin"
        remove_build_output "$(dirname "$path")/obj"
    done < <(find "$ROOT/src" "$ROOT/tests" "$ROOT/plugins" -name '*.csproj' -print0)
    # Other runtimes' publish folders and leftovers (staging folders of an interrupted publish).
    for path in "$ROOT"/publish/* "$ROOT"/publish/.[!.]*; do
        [[ "$path" == "$ROOT/publish/$rid" ]] || remove_build_output "$path"
    done
    # dist/: everything but the AppImages (the zip and SHA256SUMS are on the release page).
    for path in "$ROOT"/dist/* "$ROOT"/dist/.[!.]*; do
        [[ "$path" == *.AppImage ]] || remove_build_output "$path"
    done

    after="$(du -sm "$ROOT" | cut -f1)"
    echo "Cleaned build output: ${before} MB -> ${after} MB (kept publish/$rid and dist/*.AppImage)"
}

target="${1:-Debug}"
shift || true

case "$target" in
    build) exec "$DOTNET" build "$SOLUTION" --configuration Debug "$@" ;;
    Debug | Release) exec "$DOTNET" build "$SOLUTION" --configuration "$target" "$@" ;;
    test) cmd_test "$@" ;;
    publish) cmd_publish "$@" ;;
    appimage) cmd_appimage "$@" ;;
    zip) cmd_zip "$@" ;;
    translations) cmd_translations "$@" ;;
    release) cmd_release "$@" ;;
    clean) cmd_clean "$@" ;;
    *) exec "$DOTNET" build "$SOLUTION" "$target" "$@" ;;
esac
