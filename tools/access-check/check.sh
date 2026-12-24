#!/usr/bin/env bash
# Flags direct use of game members that were not public in the original game. GameLibs is
# publicized, so such code compiles and then throws at runtime (MethodAccessException or
# FieldAccessException). Covers methods and property accessors; private FIELD reads are not
# caught: read those through AccessTools.FieldRefAccess.
#
# Usage: BLAS_DECOMPILED=/path/to/Assemblies-Unity-Games/Blasphemous tools/access-check/check.sh path/to/BlasClient.dll
# Needs: python3 with dnfile (pip install dnfile).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
dll="${1:?usage: check.sh BlasClient.dll}"
: "${BLAS_DECOMPILED:?set BLAS_DECOMPILED to the decompiled Blasphemous folder}"
export BLAS_DECOMPILED
tmp="$(mktemp -d)"
python3 -I "$here/memberrefs.py" "$dll" > "$tmp/refs.txt"
python3 -I "$here/access.py" "$tmp/refs.txt" | sort -u > "$tmp/access.out"
grep -v -x -F -f "$here/access.baseline" "$tmp/access.out" | sed 's/^/ACCESS: /' || true
python3 -I "$here/typerefs.py" "$dll" | sort -u | sed 's/^/TYPES: /' || true
rm -rf "$tmp"
echo "access check done"
