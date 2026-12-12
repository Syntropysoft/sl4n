# sl4n documentation

Every document in the vault is linked from here or from its folder's README: a document nobody links
ages until it describes a system that no longer exists, and `scripts/docs-linkcheck.mjs` flags it as an
orphan. The scheme comes from `chasis/perfil.md` (P7 and P12); the names, from P13 — the same as
SyntropyLog, the parity reference. `docs/` is versioned since 2026-12-12; before that it was in the
`.gitignore`, and nothing written here existed for anyone else.

## Any use

- [Processes](PROCESSES/README.md) — how each recurring task is done, who does each step and what
  verifies it. The first run is written concrete; the second generalises it.

## Maintaining the library

- **Work items** — [PARITY-ROADMAP.md](../PARITY-ROADMAP.md) (phased plan, parity backlog against the
  Node reference, .NET salvedades) → [CHANGELOG.md](../CHANGELOG.md) under `## [Unreleased]` → the
  versions in the `src/*.csproj`. This is the state source (P3).
- **Decisions** — accepted structural decisions only, one per `DESIGN-<topic>.md` in this folder; an
  accepted one is never rewritten, a new note links it. None yet: the first one is linked here.
- **Incidents** — `BUG-<topic>.md` in this folder. None yet: the first one is linked here.
- **Unknowns** — the «Unknowns register» at the end of [PARITY-ROADMAP.md](../PARITY-ROADMAP.md): what
  is not known yet, with provenance (`hipótesis`, `TODO: validar`).
- **Requests from consumers** — `pedidos/`:
  [stockflow — masking and correlation](../pedidos/PEDIDO-STOCKFLOW-enmascarado-y-correlacion.md) ·
  [stockflow — log state](../pedidos/PEDIDO-STOCKFLOW-estado-del-log.md).

## Reference

- [README](../README.md) and [llms.txt](../llms.txt) — the public contract, published with the packages.
- [CHANGELOG](../CHANGELOG.md) · [LICENSE](../LICENSE).
- **Analyzer release tracking** — [shipped](../src/sl4n.Analyzers/AnalyzerReleases.Shipped.md) ·
  [unshipped](../src/sl4n.Analyzers/AnalyzerReleases.Unshipped.md): the rules of the analyzer that ships
  inside the `sl4n` package (SL4N001), in the format Roslyn's release tracking reads (RS2008). A new
  rule goes in *unshipped*; on release, its row moves to *shipped* under the version.
