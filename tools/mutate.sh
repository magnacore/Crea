#!/usr/bin/env bash
# Mutation control (AGENT.md "End every fix with a control"): put one defect back, confirm it
# compiled, run the tests, report which fail, and always restore the file.
#
#   tools/mutate.sh <test-project-dir> <file> <old-text> <new-text>
#
# <old-text> must occur exactly once in <file>. Exit codes: 0 ran (read the counts: "failed: 0"
# means the tests pin nothing), 2 mutation not applied, 3 mutation did not compile (it measured
# the old binary, so it proves nothing; choose a mutation that keeps every using and avoids
# constant conditions, which warnings-as-errors rejects).
set -uo pipefail

[[ $# -eq 4 ]] || { echo "usage: tools/mutate.sh <test-project-dir> <file> <old-text> <new-text>" >&2; exit 64; }
readonly ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
readonly tests="$1" file="$2" old="$3" new="$4"

[[ -f "$file" ]] || { echo "no such file: $file" >&2; exit 64; }
backup="$(mktemp)"
cp -- "$file" "$backup"
trap 'cp -- "$backup" "$file"; rm -f -- "$backup"' EXIT
# A killed run (a driver's timeout) still restores the file: exiting runs the EXIT trap.
trap 'exit 143' TERM INT

if ! python3 - "$file" "$old" "$new" <<'EOF'
import sys
path, old, new = sys.argv[1], sys.argv[2], sys.argv[3]
text = open(path, encoding="utf-8").read()
count = text.count(old)
if count != 1:
    print(f"MUTATION NOT APPLIED: the old text occurs {count} times")
    sys.exit(1)
open(path, "w", encoding="utf-8").write(text.replace(old, new))
EOF
then
    exit 2
fi

if ! build="$(dotnet build "$tests" -v:q 2>&1)" || ! grep -q "Build succeeded" <<<"$build"; then
    echo "MUTATION DID NOT COMPILE"
    grep -E " error " <<<"$build" | sort -u | head -5
    exit 3
fi

dotnet test --project "$tests" --no-build 2>&1 | grep -E "^failed |failed:|succeeded:" | sed 's/^ *//'
exit 0
