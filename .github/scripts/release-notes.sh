#!/usr/bin/env bash
set -euo pipefail

since="$1"
ref="$2"
base="${since:-$(git hash-object -t tree /dev/null)}"
ticked="$(git diff "${base}" "${ref}" -- EPICS.md | sed -n 's/^+\(- \[x\] .*\)$/\1/p')"

cat <<NOTES
## EPICS ticked

${ticked:-None}

## Requirements

Linux on glibc 2.38 or newer (Ubuntu 24.04+), with \`cc\`, \`ar\` and \`libicu\` installed. Unpack the archive and add its directory to PATH.

NOTES
