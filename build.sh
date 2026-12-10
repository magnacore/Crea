#!/usr/bin/env bash
# Crea build driver. Run from anywhere; it works relative to the repository root.
#
#   ./build.sh build          Restore and build the solution (Debug).
#   ./build.sh test           Build and run every test project.
#   ./build.sh publish        Publish a Release build of `crea` for this machine to publish/<rid>/.
#   ./build.sh release [--dry-run]
#                             Package and publish a release. Not available until the packaging
#                             phase (see TODO.md); it refuses rather than doing half a release.
#
# Every command stops at the first failure (set -euo pipefail).
set -euo pipefail

readonly ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly SOLUTION="$ROOT/Crea.slnx"
readonly APP_PROJECT="$ROOT/src/Crea.App/Crea.App.csproj"

die() {
    echo "build.sh: $*" >&2
    exit 1
}

# The portable runtime identifier of this machine, for example linux-x64 or osx-arm64.
host_rid() {
    dotnet msbuild "$APP_PROJECT" -getProperty:NETCoreSdkPortableRuntimeIdentifier
}

cmd_build() {
    dotnet build "$SOLUTION" --configuration Debug
}

cmd_test() {
    dotnet test "$SOLUTION" --configuration Debug
}

cmd_publish() {
    local rid
    rid="$(host_rid)"
    local out="$ROOT/publish/$rid"
    # Publish into a fresh staging folder, then swap it in, so a failed publish never leaves a
    # half-written binary where the previous good one was.
    local staging="$out.staging"
    rm -rf -- "$staging"
    dotnet publish "$APP_PROJECT" --configuration Release --runtime "$rid" --self-contained true --output "$staging"
    [[ -x "$staging/crea" || -f "$staging/crea.exe" ]] || die "publish produced no crea executable in $staging"
    rm -rf -- "$out"
    mv -- "$staging" "$out"
    echo "Published crea for $rid to $out"
}

cmd_release() {
    die "release is not available yet: packaging (AppImage, man page, checks) arrives in the packaging phase. See TODO.md."
}

main() {
    [[ $# -ge 1 ]] || die "usage: ./build.sh build|test|publish|release [--dry-run]"
    local command="$1"
    shift
    case "$command" in
        build) cmd_build "$@" ;;
        test) cmd_test "$@" ;;
        publish) cmd_publish "$@" ;;
        release) cmd_release "$@" ;;
        *) die "unknown command '$command' (expected build, test, publish or release)" ;;
    esac
}

main "$@"
