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
#   ./build.sh release [--dry-run]
#                               Package and publish a release. Refuses until the packaging
#                               phase exists (TODO.md), rather than doing half a release.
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

cmd_release() {
    die "release is not available yet: packaging (AppImage, man page, release checks) arrives in the packaging phase. See TODO.md."
}

target="${1:-Debug}"
shift || true

case "$target" in
    build) exec "$DOTNET" build "$SOLUTION" --configuration Debug "$@" ;;
    Debug | Release) exec "$DOTNET" build "$SOLUTION" --configuration "$target" "$@" ;;
    test) cmd_test "$@" ;;
    publish) cmd_publish "$@" ;;
    translations) cmd_translations "$@" ;;
    release) cmd_release "$@" ;;
    *) exec "$DOTNET" build "$SOLUTION" "$target" "$@" ;;
esac
