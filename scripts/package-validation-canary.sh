#!/usr/bin/env bash
# Package validation canary — proves the API check can go RED, not just that it is green.
#
# The three src/*.csproj pack with EnablePackageValidation against PackageValidationBaselineVersion
# (the last version on nuget.org): a breaking change fails `dotnet pack`. A check that is only ever
# seen green proves nothing — if the property were dropped or the baseline stopped resolving, every
# pack would still pass. So: copy sl4n into a temp dir (the working tree is never touched), plant a
# known break — a public member of the baseline made internal — and require the pack to fail with
# CP0002 on that member.
#
# Usage: scripts/package-validation-canary.sh      Run by CI (ci.yml, Build & Test). Exit 0 = the
# check caught the break. Needs nuget.org (the baseline package is downloaded at pack time).
set -euo pipefail

ROOT="$(git rev-parse --show-toplevel)"
cd "$ROOT"

die() { printf '\033[1;31m✗ %s\033[0m\n' "$1" >&2; exit 1; }
ok()  { printf '\033[1;32m✓ %s\033[0m\n' "$1"; }

# The planted break. A member that is public in the baseline (1.5.0) and that nothing else in
# src/sl4n needs to be public. If it is ever renamed or removed on purpose, pick another one.
FILE="src/sl4n/Masking/MaskingPatterns.cs"
PUBLIC_DECL="    public static partial Regex CredentialField();"
BROKEN_DECL="    internal static partial Regex CredentialField();"
MEMBER="Sl4n.MaskingPatterns.CredentialField()"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# sl4n.csproj packs ../../README.md and ../../llms.txt, and the SL4N001 analyzer built from
# ../sl4n.Analyzers, so the copy keeps that layout.
mkdir -p "$work/src"
cp -R src/sl4n src/sl4n.Analyzers "$work/src/"
rm -rf "$work/src/sl4n/bin" "$work/src/sl4n/obj" "$work/src/sl4n.Analyzers/bin" "$work/src/sl4n.Analyzers/obj"
cp README.md llms.txt "$work/"

grep -qxF "$PUBLIC_DECL" "$work/$FILE" \
  || die "canary not planted: '$PUBLIC_DECL' is no longer in $FILE — choose another public member of the baseline"
sed -i.bak "s/^${PUBLIC_DECL}\$/${BROKEN_DECL}/" "$work/$FILE"
grep -qxF "$BROKEN_DECL" "$work/$FILE" || die "canary not planted: the sed did not change $FILE"

log="$work/pack.log"
if dotnet pack "$work/src/sl4n/sl4n.csproj" -c Release -o "$work/out" --nologo >"$log" 2>&1; then
  cat "$log"
  die "package validation let a breaking change through: $MEMBER made internal and the pack passed"
fi
grep -F "CP0002" "$log" | grep -qF "$MEMBER" || { cat "$log"; die "the pack failed, but not with CP0002 on $MEMBER — see above"; }
ok "package validation caught the planted break (CP0002 on $MEMBER)"
