#!/usr/bin/env bash
# Package smoke — the gate that runs against what gets PUBLISHED, not against src/.
#
# Packs sl4n, sl4n.AspNetCore and sl4n.Testing into a fresh local feed, installs them into
# samples/sl4n.PackageTest (no ProjectReference; sl4n* can only come from that feed, into an
# isolated packages folder), publishes it with Native AOT and EXECUTES the binary.
# tests/sl4n.AotSmoke proves the source runs under AOT; this proves the .nupkg does.
#
# Usage: scripts/package-smoke.sh [rid]     (rid defaults to this machine's)
# Run by the CI job package-smoke (ci.yml). Exit 0 = green.
set -euo pipefail

ROOT="$(git rev-parse --show-toplevel)"
cd "$ROOT"

step() { printf '\033[1;34m▸ %s\033[0m\n' "$1"; }
die()  { printf '\033[1;31m✗ %s\033[0m\n' "$1" >&2; exit 1; }
ok()   { printf '\033[1;32m✓ %s\033[0m\n' "$1"; }

CONSUMER="samples/sl4n.PackageTest"
FEED="$ROOT/$CONSUMER/local-feed"
PACKAGES="$ROOT/$CONSUMER/obj/smoke-packages"
PROJECTS=(sl4n sl4n.AspNetCore sl4n.Testing)

rid="${1:-}"
if [ -z "$rid" ]; then
  case "$(uname -s)/$(uname -m)" in
    Darwin/arm64)  rid=osx-arm64   ;;
    Darwin/x86_64) rid=osx-x64     ;;
    Linux/aarch64) rid=linux-arm64 ;;
    Linux/x86_64)  rid=linux-x64   ;;
    *) die "unknown platform $(uname -s)/$(uname -m) — pass the rid explicitly" ;;
  esac
fi

# The three ship together (chasis §4): one version for all, or nothing is tested.
step "version of the three packages"
version=""
for p in "${PROJECTS[@]}"; do
  v="$(dotnet msbuild "src/$p/$p.csproj" -getProperty:Version -nologo)"
  [ -n "$v" ] || die "could not read <Version> from src/$p/$p.csproj"
  if [ -z "$version" ]; then version="$v"; fi
  [ "$v" = "$version" ] || die "src/$p/$p.csproj is at $v, sl4n at $version — the three ship in the same version"
done
ok "all three at $version"

# A clean consumer every run: no feed, restore or build output left from a previous one.
rm -rf "$FEED" "$ROOT/$CONSUMER/obj" "$ROOT/$CONSUMER/bin"
out="$(mktemp -d)"
trap 'rm -rf "$out"' EXIT

step "pack (Release) into $CONSUMER/local-feed"
for p in "${PROJECTS[@]}"; do
  dotnet pack "src/$p/$p.csproj" -c Release -o "$FEED" --nologo -v quiet >/dev/null \
    || die "dotnet pack failed for $p"
  [ -f "$FEED/$p.$version.nupkg" ] || die "$p.$version.nupkg is not in the feed after packing"
done
ok "packed: $(cd "$FEED" && ls ./*.nupkg | xargs -n1 basename | tr '\n' ' ')"

# The SL4N001 analyzer is not a package of its own: it rides inside sl4n's .nupkg.
# (listed into a variable: grep -q on a pipe exits early and pipefail reads unzip's SIGPIPE.)
listing="$(unzip -l "$FEED/sl4n.$version.nupkg")"
grep -q "analyzers/dotnet/cs/sl4n.Analyzers.dll" <<<"$listing" \
  || die "sl4n.$version.nupkg does not carry analyzers/dotnet/cs/sl4n.Analyzers.dll"
ok "the SL4N001 analyzer is in sl4n.$version.nupkg"

step "publish the consumer with Native AOT ($rid), packages from the feed only"
dotnet publish "$CONSUMER/sl4n.PackageTest.csproj" -c Release -r "$rid" -o "$out" \
  -p:Sl4nVersion="$version" --nologo -v quiet \
  || die "AOT publish of the package consumer failed for $rid"

# Where each package was restored from, as NuGet recorded it. Source mapping already forbids any
# other origin; this makes a broken mapping visible instead of trusting it.
for p in "${PROJECTS[@]}"; do
  id="$(printf '%s' "$p" | tr '[:upper:]' '[:lower:]')"
  metadata="$PACKAGES/$id/$version/.nupkg.metadata"
  [ -f "$metadata" ] || die "$p $version was not restored into the isolated packages folder ($metadata)"
  grep -q "local-feed" "$metadata" || die "$p $version was restored from somewhere other than the local feed: $(cat "$metadata")"
done
ok "the three restored from local-feed into an isolated packages folder"

# The analyzer has to fire in a consumer, not just be in the package: a template with {level}
# must fail the build with SL4N001.
step "the SL4N001 analyzer fails a consumer that logs under a reserved name"
if canary="$(dotnet build "$CONSUMER/sl4n.PackageTest.csproj" -c Release \
      -p:Sl4nVersion="$version" -p:Sl4nReservedCanary=true --nologo 2>&1)"; then
  die "the consumer built with a {level} placeholder: SL4N001 did not fire"
fi
grep -q "error SL4N001" <<<"$canary" \
  || die "the canary build failed, but not with SL4N001: $(grep -m3 ' error ' <<<"$canary" || true)"
ok "SL4N001 fired in the consumer"

step "execute the AOT binary"
"$out/sl4n.PackageTest" "$version" || die "the packaged consumer ran and FAILED its own assertions"
ok "package smoke passed ($rid, $version)"
