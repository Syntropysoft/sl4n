# Publish a release

How a version of the three packages (`sl4n`, `sl4n.AspNetCore`, `sl4n.Testing`) reaches nuget.org.
Written after 1.5.0 (2026-12-12), whose release took several detours; each gotcha below happened then.
Who does what follows P10 of the profile: the agent prepares; merges, tags and publishing are
Gabriel's.

## Steps

1. **Prepare the release on a work branch** (agent) → PR to `develop`.
   - The same `<Version>` and `<PackageReleaseNotes>` in the three `src/*.csproj`.
   - `CHANGELOG.md`: a `## [X.Y.Z] — <date>` section, with *Migrating* for any behavior change, and
     its `[X.Y.Z]:` link. The README keeps only the latest *What's new*; `llms.txt` if the contract
     changed.
   - Gates: P2's, plus `scripts/package-smoke.sh <rid>` by hand (it is not in the `pre-push`).
2. **Merge to `develop`** (Gabriel). CI on `develop` green.
3. **PR `develop` → `main` and merge** (Gabriel). CI on the merge commit in `main` green. Nothing is
   published yet: merging to `main` does not publish.
4. **Tag and push the tag** (Gabriel). The tag is what publishes: `publish.yml` runs on `v*` and
   builds, tests, packs and pushes to nuget.org.

   ```bash
   git fetch origin && git tag -a vX.Y.Z <merge-commit-in-main> -m "vX.Y.Z" && git push origin vX.Y.Z
   ```

   The `pre-push` hook builds and tests **the working tree**, not the tag: push it from a clean
   checkout that builds (e.g. `develop` with nothing pending). On 2026-12-12 the push was refused
   because the working tree held the next step's baseline move, which cannot build yet.
5. **Wait for nuget.org to index the three packages.** About 5–6 minutes after `publish.yml` ends
   (1.4.0 and 1.5.0). `https://api.nuget.org/v3-flatcontainer/<id>/index.json` lists the version.
6. **Move the package-validation baseline** (agent) → PR to `develop`.
   `PackageValidationBaselineVersion` → X.Y.Z in the three `src/*.csproj`, the version in the
   canary's comment (`scripts/package-validation-canary.sh`), and an `[Unreleased]` entry.
   Verify: the three packs and the canary against the baseline from nuget.org.
   - **Not before step 5.** The baseline is resolved at restore, so with an unpublished baseline even
     `dotnet build` fails (`NU1102`), and the hooks refuse the commit. Prepare it as a stash if
     needed, never a commit.
   - **`NU1102` right after the publish**, with the version already on nuget.org: NuGet's HTTP cache
     keeps the version list it read before (30 min). `dotnet nuget locals http-cache --clear`, or
     restore with `--no-http-cache`.

## What verifies what

- What `publish.yml` packs is a separate pack: it does not run `package-smoke.sh`. The net is the CI
  of the commit the tag marks (step 3), which does. A conscious gap (P2 of the profile).
- After step 6, a change that breaks what X.Y.Z published fails the pack, in CI and locally.
