# sl4n → SyntropyLog parity roadmap

**Goal:** bring sl4n to conceptual parity with SyntropyLog (TS) as it stands today, respecting
.NET idioms (no 1:1 port). Working branch: **`develop`** (sl4n had only `main`; created `develop`
per the library convention — commits go to develop, not main).

Baseline before this work: 81 tests green, `dotnet 10.0.300`, target `net8.0`, AOT-compatible.

The rest of the repo's documentation is indexed in [docs/INDEX.md](docs/INDEX.md).

---

## Where sl4n already has parity (do NOT re-port)

- Context propagation — conceptual↔wire names, inbound/outbound maps, `AsyncLocal`, UUID auto-gen,
  response headers (`Sl4nContext`, `Sl4nMiddleware`, `Sl4nDelegatingHandler`).
- Masking **by field name** with default rules — and, since 1.3.0, the SAME default rules: until
  then this line claimed parity while the defaults were a rewrite (anchored to the exact name,
  credentials full-masked with their length). Parity is now asserted by a fixture generated from
  SyntropyLog, not by reading (see the 1.3.0 item below).
- Async transport pipeline (`Channel` + `Sl4nTransportWorker` + `ITransport` + JSON `ConsoleTransport`).
- MEL integration (`Sl4nLogger`, `Sl4nLoggerProvider`) + ASP.NET Core middleware.

## .NET salvedades (intentional differences — keep them)

- Rides on **MEL `ILogger`** instead of a bespoke metadata-first API.
- **DI (`AddSl4n`)** instead of `init()` / global singleton.
- `ITransport` **is** the "Universal Adapter".
- **No native addon** — .NET already compiles native; the TS native/JS masking-parity bug does not apply.
- **The masking exemption is keyed, not named.** JS matches `masking.exemptTransports` by transport
  NAME, so it must raise `UnknownExemptTransportError` at startup — a typo would silently mask the
  one sink that had to hold evidence. sl4n keys the registration instead, so that error has no twin
  here: the state it exists to catch cannot be expressed. Do not "port" it.
- **`RegexTimeoutMs` actually works here.** In JS the field is accepted and **inert** — V8 cannot
  interrupt a running regex, so the reference rejects explosive patterns statically at `init()` and
  says so rather than implying a guarantee it cannot keep. .NET's `Regex` honours a real timeout
  (`RegexMatchTimeoutException`, see `MaskingEngine.cs`), so sl4n has a runtime backstop the
  reference cannot have. A difference in our favour — keep it, and do not "align" it away.
- **A masking strategy name is accepted in any case; a rule may omit it.** JS checks the strategy
  with `oneOf` (exact) and requires it. sl4n accepts `"redact"` for `Redact`, since .NET
  configuration keys are case-insensitive and any case still names one strategy, and a rule
  with no `strategy` runs `FullMask` (over-masks; documented on `MaskingRuleConfig`). Everything
  else matches: one name or the host does not start (2026-12-04, PR #22).
- **Two context fields mapped to one outbound name stop the host.** JS builds the headers with
  `result[wireName] = …`, so the last field wins and nothing says so. sl4n rejects the map at
  startup (`Sl4nOptionsValidator`, names compared ignoring case): a map that sends two fields to
  one name does not do what it says (2026-12-12, Gabriel, R6).
- **A non-finite number is written as a string.** JS's `JSON.stringify` turns `NaN` and `±Infinity`
  into `null`, losing the value. sl4n writes `"NaN"`, `"Infinity"`, `"-Infinity"` (fixed names,
  never culture-rendered) on stdout and in the durable spool (2026-12-12, Gabriel, R8).
- **Reserved field names are caught by the compiler.** Node rejects a reserved name in `withMeta`
  by throwing at the call site; .NET cannot throw on the log path, so SL4N001 fails the build on a
  constant template, and at run time the framework's value wins and the user's is dropped, counted
  and reported once per name (2026-12-12, Gabriel, R11).

---

## Backport analysis — SyntropyLog 1.4.1 / 1.4.2 (native + masking fixes)

Four fixes that shipped in SyntropyLog (JS) 1.4.1/1.4.2 were analysed against sl4n (2026-08-08).
**All four are N/A** — sl4n's architecture avoids each bug class by design, so there is nothing to
port. Recorded here so the next person doesn't wonder whether they were missed.

| SyntropyLog (JS) fix | sl4n | Why |
| :-- | :-- | :-- |
| **UTF-8 panic** in the native `truncate` (a byte-index slice split a multi-byte char → process `SIGABRT`, not catchable from JS) | N/A | No Rust addon. C# does no byte-index truncation of values; no `SIGABRT` path exists. |
| **Masking mutated the caller's object** (the JS engine wrote redactions back in place, corrupting nested caller objects) | N/A | `MaskingEngine.Apply` is a non-mutating LINQ projection (`state.Select(...)` → a new sequence); masking is flat, with no deep-walk. |
| **Cross-tenant PII leak** from a process-global native config (`OnceCell`) | N/A | DI, not a global singleton; `MaskingEngine.Create` is a per-instance factory — no shared native config. |
| **Native path fed a serialized string to object-consuming transports** (durable audit / OTLP / adapters silently got a string they couldn't route or persist) | N/A | Object-based pipeline end to end: `ITransport.Log(IReadOnlyDictionary)` — the worker hands the dict to every transport, which serializes itself. There is no string fast-path to break. |

Note the irony of #4: it makes the JS **native path** deliver each transport the shape it needs
(string for console, object for adapters) — which is exactly what sl4n's worker already does. sl4n was
born with that seam in the right place.

---

## Phased plan

- [x] **Phase 1 — Logging Matrix** ✅ (engine + typed builder + worker filtering + DI + 11 tests + README) — 92 tests green, AOT-clean
- [x] **Phase 2 — Masking to parity** ✅ (custom rules via config, non-string redaction, `MaskKeys`
      = `maskEnum`, ReDoS timeout, `OnMaskingError` never-throw) — 99 tests green, AOT-clean.
      **Deferred:** deep **nested** walk of dictionary values — coupled to `ConsoleTransport`, which
      today serializes flat (a nested dict value would `ToString()` to garbage). Fold nested masking +
      nested JSON serialization together into **Phase 4**. Func-based custom masks are supported by
      constructing `MaskingRule` directly (config path is declarative pattern+strategy only).
- [x] **Phase 3 — Safety boundary** ✅ (sanitization of control chars/ANSI in the worker, per-transport
      failure isolation + `OnLogFailure`, `Sl4nStats`/`Snapshot` = `getStats()`, masking-failure counter
      wired through DI) — 110 tests green, AOT-clean.
- [x] **Phase 4 — Transports** ✅ log-time ISO-8601 `timestamp`, `ClassicConsoleTransport` +
      `UseClassicConsole()`, and `DurableFileTransport` — a self-emptying disk **buffer** (not an
      archive): happy path never touches disk, spools only the undelivered backlog during an outage,
      deletes the file on drain, recovers leftover spool on restart. No rotation/rename/cleanup
      (Gabriel's constraint). `UseTransport`/`AddTransport` helpers. 137 tests green, AOT-clean.
      DECIDED (Gabriel): nested/deep masking = **documented salvedad, not built**. Respect the JS
      spirit — mask by FIELD NAME, never free text — but do NOT deep-walk nested object graphs (would
      "move a mountain of data" and penalize latency). Non-string under a sensitive key already
      redacts whole. Documented in README masking "Scope" note.

- [x] **Phase 5 — Retention policies** ✅ `RetentionPolicy` + `RetentionRegistry` +
      `Sl4nRetention.BeginRetentionScope` (MEL scope carrying `__retention`); worker resolves the
      policy and stamps `retention`/`retentionClass`/`retentionDays`, bypassing the matrix; the raw
      `__retention` field is consumed, never emitted. Config `Sl4nConfig.RetentionPolicies` + DI +
      README section — 127 tests green, AOT-clean.
- [ ] **Phase 5 — Distributed** (Kafka/Redis instrumentation helpers — adapter package)
- [~] **Phase 6 — Testing package + docs parity** — DONE: `sl4n.Testing` project with `SpyTransport`
      (capture + `AtLevel`/`WithField`/`AnyMessageContains`) + `UseSpyTransport` DI helper; added to
      solution + test project; README "Testing your code" section — 132 tests, full solution builds.
      README rewritten in SyntropyLog's "AI-readable" structure (pitch → quick start with exact I/O →
      what-it-is + pillars → comparison table → declarative-shift → feature sections → what's-in-the-box →
      security). REMAINING: dedicated `docs/` pages mirroring SyntropyLog's `docs/` (optional).

All six phases delivered. Optional follow-ups: dedicated `docs/` pages mirroring SyntropyLog;
a `MaxBufferedEntries` cap on `DurableFileTransport` for very long outages (currently unbounded).

> ⚠️ **Before writing those `docs/` pages: `docs/` is in `.gitignore`** (under `# Internal docs`).
> Write them today and git ignores them silently — they build, they commit, and they are simply not
> there for anyone who clones. Either drop the ignore first or put the pages somewhere else. The
> item is not actionable as written until that is decided.

## JS-parity backlog (source audit 2026-07-10, done while planning the JVM port)

Verified against the JS README "What's in the box" inventory — these are real gaps in sl4n's code,
listed here so they live in the roadmap like everything else:

- [x] **Retention shape diverged from the reference — RESOLVED 2026-08-23, Option 2 (Gabriel's
      call).** `retentionUntil` is now materialised alongside `retentionDays`, and `RetentionPolicy`
      gained `Months`/`Years` with exactly-one-unit enforced at startup. The rounding is overridden
      to roll forward, pinned by test. `DateOnly` is used for the arithmetic but the emitted form is
      an ISO string — a bare `DateOnly` would have been formatted by `ConsoleTransport` with the
      server's culture. `TimeProvider` turned out to be unnecessary: the event already carries the
      timestamp the window must anchor to, which is more correct than any clock the worker could
      read. Original analysis kept below for the reasoning.

      **Original analysis.** Not an
      incomplete port: a different design, and it is not recorded under *.NET salvedades*, so it is
      either a divergence to close or a salvedad to declare. Three axes:

      | | SyntropyLog 2.1.0 | sl4n |
      |---|---|---|
      | unit | `years` XOR `months` | `Days` (int) |
      | emitted | `retention` + `retentionUntil` (materialised date) | `retention` + `retentionClass` + `retentionDays` (duration) |
      | field names | `retention`, `retentionUntil` | `retention`, `retentionClass`, `retentionDays` |

      The second axis is the one that carries weight. The reference materialises the date **at write
      time** so a sweep is a plain range scan — `WHERE retention_until < now()` — correct across
      records filed under different revisions of the same policy, without the sweeper knowing
      anything about policies. `retentionDays` is also stamped at write time, so it survives
      revisions equally, but the sweep becomes `written_at + retentionDays`, a computed expression
      rather than an indexable column. See `docs/compliance.md` § *Where this framework's job ends*
      in the JS repo for the full argument.

      **Platform trap — verified on .NET 10, and it inverts the invariant.** The reference rounds
      *long* on every edge case, on purpose: ending a window early is the failure an auditor
      punishes. .NET's built-in arithmetic rounds *short*.

      | | JS (`setUTCMonth` / `setUTCFullYear`) | .NET (`AddMonths` / `AddYears`) |
      |---|---|---|
      | 31-Jan + 1 month | **3-Mar** — longer | **28-Feb** — shorter |
      | 29-Feb + 7 years | **1-Mar** — longer | **28-Feb** — shorter |
      | 29-Feb + 12 months | **1-Mar** — longer | **28-Feb** — shorter |

      So materialising a date here is not "port the JS function". A naive `AddMonths` ends every
      edge-case window one to three days early — code that looks correct and quietly produces the
      exact failure the design exists to prevent. Whatever shape is chosen, the rounding has to be
      overridden explicitly and pinned by a test, the way the JS side pins the rollover.

      **What .NET brings that JS cannot**, and which may make the right answer here *better* than
      the reference rather than merely different:

      - `DateOnly` — a compliance window ends on a **date**, not an instant. JS has only `Date`.
      - The unit can be years-XOR-months **at compile time** (required-one-of), instead of a union
        the caller can still violate at runtime as in JS.
      - `TimeProvider` makes write-time computation deterministic in tests without injecting clocks
        by hand.

      Options, with their cost — **not decided, this is a maintainer call** because sl4n publishes
      three NuGet packages and the emitted shape is part of their contract:

      1. **Declare it a salvedad.** Move it to *.NET salvedades* and stop treating it as a gap. Free,
         and defensible if the consumers here sweep on a duration.
      2. **Add a materialised date alongside** `retentionDays`, keeping both. Additive, minor, nobody
         breaks, and consumers that want the range scan get it. Needs the rounding override.
      3. **Converge on the reference** — one unit, a materialised date, deprecate `retentionDays`.
         What a strict reading of the parity contract asks for, and **breaking** across all three
         packages.

      Option 2 or 3 should use `DateOnly` and compile-time unit exclusivity rather than mirroring the
      JS signature: parity is about the guarantee, not about the shape of the API.

- [x] **Masking exemption per sink — the audit trail needs the truth.** ✅ DONE 2026-08-22 — JS 1.5.0 added
      `masking.exemptTransports`: masking runs once before the transport loop, so every sink gets
      the same obfuscated entry, which is right for consoles and APMs and wrong for exactly one —
      the audit ledger, where `2*****9` proves nothing. sl4n has no equivalent: `MaskingConfig` is
      `EnableDefaultRules` / `Rules` / `RegexTimeoutMs`, and nothing can opt a sink out.

      **.NET can do this better than the reference.** JS matches exempt sinks by **name**, which is
      why it needs `UnknownExemptTransportError` — a typo would silently mask the one sink that had
      to hold evidence. Here `ITransport` is already the adapter and registration goes through DI, so
      the exemption can be a typed marker on the registration instead of a string list. The whole
      typo failure class disappears rather than being caught at startup.

      Keep the rest of the reference's rule: the exemption is declared by the **application**, never
      by a transport about itself — a dependency must not be able to ship a sink that exempts
      itself — and everything else still applies to the exempt output (truncation, depth caps).

      **Shipped as `Sl4nTransportKeys.Unmasked` + keyed DI**, which turned out better than the
      "typed marker" this entry imagined: there is no marker type at all. `GetServices<ITransport>()`
      does not return keyed registrations, so the framework hands the worker the two groups already
      separated — no reference matching, no orphan-marker state to guard against. Skips masking only;
      matrix and sanitizer still apply. Verified by publishing and EXECUTING the AOT smoke, which
      asserts the console has no cleartext and the keyed sink does.

- [ ] **Retention policy versioning — provenance, not computation.** JS 2.0.0 added
      `retention: { version, emitRules }`: with `emitRules` on, the full rules ride on the entry
      under `retentionRules`, stamped `policyVersion`. sl4n's `RetentionPolicy` is `{ Days, Class }`
      — no version anywhere, and no way to say which revision a record was filed under.

      Worth being precise about what this is *not* for. The non-linear purge already works here:
      because `retentionDays` is stamped at write time, records filed under a policy later revised
      from 36 to 42 to 12 months each keep the window in force when they were written, and no sweep
      has to reconstruct which revision applied. Versioning does not fix that — it is **provenance**,
      for the auditor asking under which revision a given record was filed. Registries get re-seeded;
      without the stamp a persisted rule cannot say which one it came from.

      Scope the emission the same way: off by default, because an in-process consumer resolves the
      class at write time (see the next item) and only an **out-of-process** reader — a shipper
      parsing JSON with no registry — needs the rules on the entry.

- [x] **Resolve a policy without a logger.** ✅ DONE 2026-08-23. JS 2.0.0 added `getRetentionPolicy(name)`,
      `getRetentionPolicies()` and `getRetentionUntil(name, at)` so a domain write path that
      persists the retention class in its own column gets the same answer the logger got, against
      the same frozen registry, at write time. sl4n has `RetentionRegistry` but nothing public that
      resolves against it outside the logging path.

      **DI made this cleaner here than in JS.** The reference bolted accessors onto a global facade;
      sl4n exposes the registry as an injectable read-only service — no singleton, no facade.

      **Correction to this entry as originally written** (it claimed nothing public resolved outside
      the logging path): `RetentionRegistry` was already `public`, `TryResolve` was already `public`,
      and it was already a registered singleton. What was actually missing, and is now there:
      `Policies` (the frozen registry, enumerable), `Resolve(name)` which throws
      `RetentionPolicyNotFoundException` carrying the name and the sorted available ones, and
      `Until(name, at)` which reuses the same `RetentionWindow` the worker uses — so a domain write
      path and the log line cannot disagree about when a record expires. `TryResolve` stays for
      callers where a miss is a branch rather than a bug.

      Writing the adversarial test paid for itself: `IReadOnlyDictionary` does **not** make a map
      read-only — a downcast to `IDictionary` brings the mutators back, and a caller who kept the
      dictionary it handed over could edit it afterwards. Both routes let a compliance window be
      redefined for records already written under the old one. The registry now copies on
      construction and exposes a real `ReadOnlyDictionary`; both routes have a test.

- [x] **No benchmark covered the worker — the place where the pipeline actually runs.** ✅ DONE
      2026-08-22 (`WorkerBuildBenchmark` + the internal `BuildOnly` hook).

      Found while trying to measure the exemption change. Every benchmark in `benchmarks/` timed
      `logger.LogInformation(...)`, which only snapshots the scope and does a `TryWrite` on the
      channel; the worker drains on another thread, so masking, matrix filtering, sanitization, the
      7.5 re-render and the dual projection were **never measured** — including by the
      `*ComparativeBenchmark*` filter CI runs on `main`. Worse than a blind spot, it read backwards:
      a slower worker fills the channel sooner, `DropOldest` starts discarding, and the logger call
      gets *faster*, so a pipeline regression could surface as a benchmark win.

      `WorkerBuildBenchmark` times `Build()` over one event with no channel and no transports, so
      the cost is attributable. **Baseline, Apple M2 / .NET 10 / 15 iterations:**

      | scenario | mean | allocated |
      |---|---:|---:|
      | bare entry (no state, no scope) | 52 ns | 88 B |
      | 3 fields, masking off | 119 ns | 120 B |
      | 3 fields, masking on (+ message re-render) | 353 ns | 896 B |
      | + scope filtered by the matrix | 419 ns | 896 B |
      | + retention scope | 355 ns | 896 B |
      | + exempt sink (dual projection) | 418 ns | 896 B |

      The dual projection costs ~65 ns and **no extra allocation** — the second dictionary is
      created once in the constructor, not per entry.

      Also settled the open question from the exemption cut: measured against `48e9dfa` (the commit
      before it) with the same benchmark ported into a worktree, unifying the masking loop
      **improved** the masked path by 8% and removed 88 B per entry — the LINQ `Select` iterator
      plus the closure that captured `this`. The masking-off path, where there was no `Select` to
      remove, did not move (118 → 119 ns, noise); that is what makes the other numbers trustworthy
      rather than flattering.

      Note the decision-cache figures recorded further up were measured against the engine
      directly, not through the worker — they are not comparable to this table.

- [x] **Channel drops are not counted — the audit trail can have a hole with no signal.** ✅ DONE
      2026-12-04 (1.2.0), pushed by stockflow's report (below): `Sl4nChannel.Create` passes an
      `itemDropped` callback and every discard bumps `Sl4nStatsSnapshot.ChannelDrops`, a new counter
      rather than a widened `DroppedEntries`, so "the worker fell behind" stays distinguishable from
      "an entry was broken". Tests build the production channel (`Sl4nChannel.Create`, capacity 4)
      and go through `AddSl4n` (capacity 4096): `FullChannel_CountsEveryEntryDropOldestDiscards`,
      `AddSl4n_WiresTheProductionChannelToTheResolvedStats`. Found by
      `/sl-analyze` on 2026-08-22 while mapping the exemption. `Sl4nChannel.Create` is a bounded
      channel (4096) with `BoundedChannelFullMode.DropOldest`, and `Sl4nLogger.Log` ignores the
      result of `TryWrite`. When the worker falls behind, the channel silently discards the oldest
      entries — and `IncrDroppedEntries` is invoked from exactly ONE place, the
      `ObjectDisposedException` catch in the worker (verified by grep: it is the only call site in
      `src/`). `Sl4nStatsSnapshot.DroppedEntries` even documents itself as *"entries skipped because
      their lazy state was already disposed"*, so it does not pretend to cover this.

      Fail-path: a logging burst enqueues more than 4096 before the worker drains, entries are lost,
      and `Snapshot()` reports `DroppedEntries: 0`. If one of them carried a SOX retention tag, the
      audit trail has a hole and nothing indicates it. Dropping under pressure is deliberate and
      correct — logging must not block the app. Dropping **without counting**, while publishing a
      drop counter, is the defect.

      No test covers it either: all six worker harnesses build the channel with
      `Channel.CreateUnbounded`, so the production bounded path is never exercised.

- [x] **The worker read MEL's state on its own thread, after the data behind it was gone.** ✅ DONE
      2026-12-04 (1.2.0). Reported by stockflow against 1.1.0 (its fichas 029 and 043,
      `pedidos/PEDIDO-STOCKFLOW-estado-del-log.md`):
      ASP.NET's `HostingRequestFinishedLog` reads the request's `HttpContext` when enumerated, the
      worker enumerated it after Kestrel recycled the context, and a `NullReferenceException` —
      the worker only caught `ObjectDisposedException` — ended `RunAsync` for the life of the
      process. Fixed by copying the state's pairs in `Sl4nLogger.Log` (`RawLogEvent.StructuredState`
      is now a `KeyValuePair[]`, so the worker cannot be handed a lazy state again) and by a catch-all
      around `Build` that skips, counts (`FailedEntries`) and reports. On the logging thread a state,
      formatter or scope that throws no longer reaches the caller: the line goes out with what could
      be read. Red first: `StateLifetimeTests` (7) and `RequestFinishedLogTests`, a real `TestServer`
      request whose log is read after the request ended.

- [x] **The default masking rules were a rewrite, not a port.** ✅ DONE 2026-12-04 (1.3.0).
      Reported by stockflow (its ficha 029, `pedidos/PEDIDO-STOCKFLOW-enmascarado-y-correlacion.md`): sl4n's
      defaults were anchored (`^(token|key|auth|jwt|bearer)$`), so `RefreshToken`, `access_token`
      and `ClientSecret` went out in clear, while SyntropyLog matches each term anywhere in the name;
      and credentials were `FullMask`, one `*` per character, while SyntropyLog redacts them to
      `[REDACTED]`. The "Phase 2 — Masking to parity ✅" mark below was declared by reading: every
      test checked sl4n against itself with names (`token`, `email`) that pass under both designs.
      Fixed by porting SyntropyLog's terms and order (`MaskingPatterns`, `DefaultRules`), a new
      `MaskingStrategy.Redact` for credentials, and a parity spec generated by running SyntropyLog's
      engine (`tests/sl4n.Tests/Masking/syntropylog-default-masking.json`, from
      `scripts/masking-parity-fixture.cjs`; SyntropyLog 2.1.0 @ `403f513`), asserted by
      `MaskingParityTests`. sl4n's divergences, each masking MORE: `mail`/`mobile`/`tel` kept as exact
      names (nothing 1.2.0 masked goes out in clear), and an optional underscore everywhere
      (`SocialSecurityNumber`, `MobileNumber`, `ConnectionString`, which SyntropyLog misses).
      Same release, two changes the family does not have yet: **custom rules are evaluated before the
      defaults** (a custom rule could never override a default one), and **inbound context values
      are capped** (`ContextConfig.MaxInboundLength`, 128; longer is discarded and regenerated if in
      `AutoGenerate`) — 8,000 characters in `X-Correlation-Id` used to land on every line.
      Not done, on purpose: skipping the 1.2.0 state copy for states known not to read live data —
      no reliable way to tell such a state apart, so the copy stays.

- [x] **The packed `.nupkg` is installed and run under Native AOT** (gap named in the chasis
      §5.1, 2026-12-04). The AOT smoke ran `src/` by `ProjectReference`, and
      `samples/sl4n.PackageTest` was pinned to 1.0.0 with no gate running it — so a package missing
      a dependency, a framework reference or a file could ship green. **Done (unreleased):**
      `scripts/package-smoke.sh`, CI job `package-smoke`. It packs the three, installs them into
      `samples/sl4n.PackageTest` from a local feed (source mapping: `sl4n*` from there only;
      isolated packages folder; the script checks `.nupkg.metadata` says so), publishes with
      `PublishAot` and executes. Verified by hand that it goes red when the mapping lets nuget.org
      serve 1.3.0 (NuGet took nuget.org's copy) and when the binary expects another version.
      Not covered: `publish.yml` packs again on the tag instead of reusing what was smoked.

- [x] **A breaking change to the public API is caught by a gate** (gap named in the chasis §5.1,
      2026-12-04: no API snapshot, no package validation — the bump was decided by reading).
      **Done (unreleased):** package validation in the three `src/*.csproj` against 1.3.0; CI packs
      them on every PR, so a break against the baseline fails `Build & Test`. Shown red by
      `scripts/package-validation-canary.sh` (CI step; plants `MaskingPatterns.CredentialField()`
      → internal in a temp copy, requires `CP0002`) and, by hand, with the same break in the tree
      (`dotnet pack src/sl4n` → `CP0002`, exit 1) and with validation switched off (the canary goes
      red: "let a breaking change through"). What it does not see: additive vs. internal (minor vs.
      patch) and changes in what is emitted — still decided by reading. The canary only plants in
      `sl4n`; the other two carry the same property and are packed by the same step. The baseline
      (`PackageValidationBaselineVersion`) is moved by hand after each release.

- [x] **Bug — a masking strategy outside the enum leaves the value in clear** (found 2026-12-04
      while validating the config binder). `MaskingRule.Apply` ends in `_ => value`, and both
      binders accept a number for the enum: `{ "pattern": "^password$", "strategy": "99" }` binds as
      `(MaskingStrategy)99`, and `MaskingEngine.Create` with that rule turns `password=hunter2` into
      `password=hunter2` (by hand, no test yet). A flags-style value binds out of the enum too:
      `"strategy": "Redact, LastFour"` → `(MaskingStrategy)6`, with both binders (found by the
      review of PR #20). Since 1.3.0 custom rules run before the defaults, so
      such a rule also overrides the default `[REDACTED]`. Also reachable from code with a cast.
      Likely fix, in line with `Custom` from config already falling back to `FullMask`: treat an
      undefined strategy as `FullMask` (or reject it at `Create`) — the test in red first.

      **Done (2026-12-04, unreleased): rejected, not guessed** — the user's decision («Fail at
      startup»), in line with the fail-fast of PR #20. `MaskingRule.IsKnown` (pure, listed by hand,
      no reflection) is checked by `MaskingEngine.Create` → `Sl4nConfigurationException` with the
      rule's index, pattern and strategy, at host start; and by the `MaskingRule` constructor →
      `ArgumentOutOfRangeException` for a cast in code. `Apply`'s default arm now redacts
      (unreachable, fail-secure). `MaskingStrategyOutsideEnumTests`: four tests seen red first (no
      exception was thrown), plus a guard that every defined strategy changes the value, so the
      next member added to the enum cannot fall through. The AOT smoke checks `"99"` too. A comma
      list that ORs into a defined value still gets in: next item.

- [x] **Bug — a comma-listed strategy that ORs into a defined value is accepted as that value**
      (found 2026-12-04 by the review of the fix above; empirical, by hand in a probe, no test
      yet). The binder ORs a comma list: `"FullMask, Email"` → `Email` (a password comes out as
      `h*****2@example.com`), `"FullMask, LastFour"` → `LastFour`, `"Email, LastFour"` → `Custom`
      (→ `FullMask` from config), `"FullMask, Redact"` → `Redact`. Numbers (`"4"`) and any case
      (`"redact"`) are accepted too. The Node reference rejects anything that is not exactly one
      enum value at init (`syntropylog/src/config/config.validator.ts:77`,
      `oneOf(Object.values(MaskingStrategy))`): an unregistered divergence. **Open boundary, the
      user's:** must a comma list fail even when it lands on a defined value, and are numbers part
      of the contract? If rejected, it can be caught on the raw text in `Sl4nConfigurationValidator`,
      which already gets the `IConfiguration`. The CHANGELOG no longer promises numbers.

      **Done (2026-12-04, unreleased): the declaration is what runs** — the user's decision: a
      configuration must do what it says. Aligned with Node: `Sl4nConfigurationValidator` checks
      each rule's `strategy` on the text as written (`MaskingRule.IsOneName`, names by `nameof`, no
      reflection) and rejects a number, a comma list, padding, or entries under the key (an array,
      an object, `…__strategy__0` over a name — the binder dropped the value and ran `FullMask`;
      found by the review) with `OptionsValidationException` naming the key and the value. One divergence kept on purpose: the name is accepted in any
      case (Node's `includes` is exact), since .NET configuration keys are case-insensitive and any
      case still names one strategy. A rule with no strategy keeps `FullMask` (Node requires it).
      `MaskingStrategyAsWrittenTests`: 10 seen red first, then 4 more for the entries under the
      key, plus a guard for PascalCase keys; the old test that pinned numbers
      (`A_strategy_name_binds_in_any_case_and_by_its_number`) was rewritten — it pinned the bug.
      The AOT smoke checks `"FullMask, Email"`.

- [ ] **Carry to SyntropyLog what 1.3.0 found** (family items, not sl4n's): custom masking rules
      evaluated before the defaults; a length cap on inbound context headers (`correlation.ts` only
      trims); and the camelCase twins its own comment promises but its patterns miss
      (`SocialSecurityNumber`, `MobileNumber`, `ConnectionString` — `social_security`,
      `mobile_number`, `connection_string` have a mandatory underscore). Regenerate sl4n's fixture
      afterwards and drop the matching entries from `MaskingParityTests.Divergences`.

- [x] **`AddSl4n(IConfiguration)` is not usable under Native AOT** (stockflow, 2026-12-04, against
      1.1.0): it carries `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`, so a project with trim
      warnings as errors fails to build (IL2026, IL3050). The configuration binding source generator
      (`EnableConfigurationBindingGenerator`) could make it AOT-safe — validated, `empírico`, below.
      The `Action<Sl4nConfig>` overload works meanwhile.

      **Done (2026-12-04, unreleased).** The generator binds all of `Sl4nConfig`: nested
      dictionaries, the `AutoGenerate` set, the list of rules with its enum, the matrix arrays, the
      policies — `AddSl4nConfigurationBindingTests` (written against the reflection binder, then
      green on the generated one) and `tests/sl4n.AotSmoke`, now with `TreatWarningsAsErrors`, which
      binds a full section, is published with `PublishAot` and executed. With the attributes back,
      the same smoke fails to build with stockflow's IL2026/IL3050 (by hand). Two things found on
      the way, each measured with a clean build per combination (an incremental one reuses the
      compile when only the generator property changes, and lies):
      - Binder **8.0.0**'s generator emits 42 `SYSLIB1100` for the reflection types reachable from
        the two `Action<…>` properties; **8.0.2** emits none. `sl4n` now references Binder 8.0.2.
      - The one behavioral difference: an element of a collection whose value does not convert (a
        rule with `"strategy": "Shred"`, a policy with `"years": "seven"`) was **dropped silently** by
        the reflection binder (8.0.0 and 8.0.2 alike) and **throws** `InvalidOperationException` with
        the generated one, when the options are read. Fail-fast accepted by the user
        (2026-12-04, «Sí, que falle»); pinned by tests named for it; CHANGELOG *Migrating*.
      - A second one, found by the independent review of PR #20 (23 malformed configurations run
        through both binders): a `loggingMatrix` level given as a single value or an empty array
        (`"error": "*"`, `"error": []`, `sl4n__loggingMatrix__error=*`) was skipped by reflection —
        the level fell back to `default` — and is bound as an EMPTY level by the generated binder,
        which drops every context field at that level, silently. Also fail-fast, by the user's
        decision: `Sl4nConfigurationValidator` (`IValidateOptions<Sl4nConfig>`, registered by the
        `IConfiguration` overload only) rejects a level that is not a non-empty array, and a single
        value laid over an array; runs in the AOT smoke too.
      - Everything else the review probed matched: `"redact"` and `"2"` converting, duplicates
        collapsing in the set, null sections, unknown keys, key casing, combining with an earlier
        `Configure`. Bump: minor (1.4.0).

- [ ] **Suggestion — skip the state copy when the state cannot read live data** (stockflow,
      2026-12-04, `pedidos/PEDIDO-STOCKFLOW-enmascarado-y-correlacion.md`, unmeasured idea). The 1.2.0
      copy costs one allocation per call with state (`ComparativeBenchmark` 601 B / 285 ns → 827 B /
      333 ns). A state generated by `[LoggerMessage]` might be safe to read later, so the copy could be
      skipped for it. Open question first: whether such a state can be told apart reliably; if it
      cannot, the copy stays — it is what keeps the worker alive.

- [x] **Two High advisories in the dev-only projects** (found at the 1.1.0 release pre-flight,
      2026-08-23). `dotnet list package --vulnerable --include-transitive`:
      `System.Text.Json 8.0.0` (High, GHSA-hh2w-p6rv-4g7w) pulled transitively into
      `sl4n.Benchmarks`, and `System.Net.Http 4.3.0` (High, GHSA-7jgj-8wvc-jh57) into `sl4n.Tests`.

      **The three published packages are clean** — verified per project — so nothing vulnerable ships
      to a consumer and this did not block the release. But they are High, they are in the repo, and
      nothing in CI would have told us: there is no vulnerability check in any workflow. Two things
      to do: bump the transitive pins, and add `dotnet list package --vulnerable` to CI so the next
      one is caught by the pipeline rather than by someone running a pre-flight by hand.

      **Done (2026-12-04, PR #17, unreleased).** There were more than two by then: the same command
      reported six findings — `System.Text.Json` 8.0.0 with a second High (GHSA-8g4q-xg66-9fp4) in
      both projects, and `System.Text.RegularExpressions` 4.3.0 (High, GHSA-cmhx-cq75-c4mj) in
      `sl4n.Tests`, through xunit → `NETStandard.Library` 1.6.1. All pinned to fixed versions in the
      two `.csproj` (`System.Text.Json` 8.0.6, `System.Net.Http` 4.3.4,
      `System.Text.RegularExpressions` 4.3.1), with a comment naming the parent that brings each, so
      the pin can go when the parent is bumped. `ci.yml` now has the check: High or Critical anywhere
      in the solution fails `Build & Test` — seen red on the commit that added it, green after the
      pins.

- [ ] **PackageTags honesty (priority)** — `sl4n.csproj` lists `opentelemetry` in `PackageTags`
      but no OTel integration exists anywhere in the code. Honest-positioning rule: remove the tag,
      or build the feature (an `ITransport` emitting to an OTLP logger, per the JS README's
      "OpenTelemetry" pattern). Do not ship a keyword without the capability.
- [ ] **W3C `traceparent`** — context middleware supports inbound/outbound maps + UUID autogen but
      does not parse `traceparent`; JS `correlationIdMiddleware` does. (The JVM port plans it in
      its Phase 6 — .NET shouldn't lag its younger sibling.)
- [ ] **Always-on `audit` level** — JS has an audit level that bypasses level thresholds; sl4n only
      has retention tagging. Evaluate an MEL-idiomatic equivalent (EventId- or scope-based).
- [ ] **Hot reconfiguration** — no `IOptionsMonitor` wiring; MEL supports it natively. Evaluate
      hot-changing level/matrix (JS has runtime reconfiguration; Logback gives the JVM port `scan`
      for free).

**Unregistered until 2026-12-05** — found comparing sl4n 1.4.0 with SyntropyLog 2.1.0 (its
`llms.txt`, and the source cited in each item). Searched for in sl4n's `src/`, this file and the
README: none of the four was there. Each is either a gap to close or a salvedad to declare — **open
boundary, the maintainer's call**; until decided, they are divergences, now registered.

- [ ] **`service` on every entry.** JS stamps `service` with the logger's name, which for the
      `default` route is `logger.serviceName` (`'unknown-service'` when unset) —
      `LoggerFactory.ts` (`serviceName`, `loggerName`), `Logger.ts` (`service: this.name`), and
      `service` is a reserved `withMeta` field. sl4n emits MEL's `category` (the logger category,
      usually a type name) and nothing names the service. Candidates: a `ServiceName` option
      stamped by the worker, or declare that the host's own enrichment (resource attributes, the
      environment) owns it.
- [ ] **Serialization caps: string length and depth.** JS defaults `maxStringLength: 300` and
      `maxDepth: 10` (`constants.ts`, `DEFAULT_VALUES`). The 300-character cut is applied by the
      native addon (`process_string` → `truncate`, `syntropylog-native/src/lib.rs`); in the pure-JS
      pipeline `maxStringLength` is passed into the sanitization context and no use of it was found
      in `src/` — a native/JS divergence in the reference itself, to report there. The depth cap is
      applied on both paths (`DataSanitizer.ts`). sl4n cuts nothing: `Sanitizer` only strips
      control characters and ANSI, so a 1 MB string goes out whole. Depth matters less here — values
      are not walked (nested masking is a salvedad, *Phase 4*) — but the string cap does: it bounds
      what one field can cost a sink.
- [ ] **Durable delivery with retries and a DLQ.** JS's `DurableAdapterTransport` buffers
      (`bufferSize` 1000), retries with exponential backoff (`maxRetries` 5, 100 ms → 30 s), hands
      what it gives up on to `onDrop(entry, reason)` — the DLQ — can persist to `persistPath`, and by
      default takes the durable path only for entries that carry a retention class
      (`durableOnlyForRetention: true`) — `DurableAdapterTransport.ts`. sl4n's
      `DurableFileTransport` is another design: a disk buffer that spools only during an outage and
      empties itself (*Phase 4*), with no retry budget, no backoff, no drop callback and no
      retention filter. Decide whether that design is the salvedad or the retries/DLQ are a gap.
- [ ] **Transport routing by logger and per call.** JS routes by logger name
      (`logger.transports` keys are routes; `getLogger('audit')` uses the `audit` route) and lets
      one call change its sinks: `override(...)`, `add(...)`, `remove(...)` (`Logger.ts`). sl4n
      sends every entry to every registered `ITransport` (the `Unmasked` keyed sink aside). MEL
      already routes by category with provider filters, which may be the .NET answer — if so, it
      is a salvedad to write down, not something to port.
- [x] **Masking fixture (stretch)** — sl4n's strategy-enum model predates the canonical `MaskSpec`;
      it does NOT run the shared 17-case `mask-parity-cases.json` that JS/Python/Rust/JVM assert.
      Migrating to `MaskSpec` would put the whole family on one correctness contract.

      **Done (2026-12-04, unreleased): sl4n speaks `MaskSpec`.** Asked by the user so that a rule
      from configuration can describe its own mask with no code (`Custom` from configuration only
      ran `FullMask`). `MaskSpec` + `MaskScope` (public, bindable, AOT-checked), interpreted by
      `MaskSpecs.Apply` — SyntropyLog's `applyMask`, code points counted; the family fixture runs
      here byte for byte, its SHA-256 pinned (`MaskSpecTests`). `MaskingRuleConfig.Spec` and
      `new MaskingRule(regex, spec)` (copied). The user's decisions, all SyntropyLog's behavior: a
      `spec` wins over the `strategy`; a name inside it that is not a field is ignored; `Custom`
      from configuration without a `spec` still runs `FullMask`; and **the strategies are the
      family's presets** (`Email` → `j***@`, `LastFour` digits only) — an emitted-output change,
      tabled in the CHANGELOG's *Migrating* and pinned by test. Instead of one function per
      strategy there is now one interpreter, as in the family.

- [x] **A `spec` from configuration is read as written** (follows the item above; waited for PR #22,
      whose validator it extends). The binder parses `"scope"` as `Enum.Parse` does: `"1"` and
      `"All, Digits"` bind as `Digits`. A negative `unmaskStart`/`unmaskEnd` is clamped to 0 and an
      empty `maskChar` drops the masked characters — neither shows more, but neither does what was
      written. And `"spec": {}` reaches the rule as no spec (an empty section does not bind), so the
      `strategy` runs, where in JS an empty spec masks every character (found by the review). Planned:
      `Sl4nConfigurationValidator` rejects them at start (`OptionsValidationException`), as #22 does
      for `strategy`. Unknown names inside the spec stay ignored (the user's decision, as in
      SyntropyLog).

      **Done (2026-12-04, unreleased, same PR as the item above, after #22 merged).**
      `Sl4nConfigurationValidator.SpecFieldsNotAsWritten` rejects, on the text as written, a
      `scope` that is not one name (or has entries under it), a negative count and an empty
      `maskChar`. `"spec": {}` follows SyntropyLog instead of being rejected — the user chose JS's
      behavior at every other spec boundary: `RulesWithAnEmptySpec` (pure) finds those rules and a
      `PostConfigure` in `AddSl4n(IConfiguration)` gives them an empty `MaskSpec`.
      `MaskSpecAsWrittenTests`: 9 seen red first. The AOT smoke checks `"scope": "1"`.
      The second review found two more, fixed here with their tests seen red: the empty spec landed
      on the wrong rule when rules had been added in code first (the binder APPENDS the configured
      ones) — `AddSl4n(IConfiguration)` now binds in its own `Configure` step, counting the rules
      already there, and registers the reload token itself (pinned by a reload test, checked by
      mutation); and a known field written as a list (`"redact": [true]` bound as `false`) or a spec
      written as a single value were dropped with no word — rejected at start.

- [x] **Perf: per-key-name decision cache in masking** — DONE 2026-07-11 (family fix, found by
      the Java port's JMH suite; Java 4,497→1,187 ns/op, JS 442→183, Python 5,576→1,697, all
      same-day). sl4n was the least affected — `[GeneratedRegex]` defaults and no wide catch-all —
      but custom config rules are runtime-interpreted regexes and their cost scaled linearly:
      measured 235 ns/op (defaults) vs 642 ns/op (defaults + 8 custom). With the bounded
      `ConcurrentDictionary` cache (cap 4096; `RegexMatchTimeoutException` is transient and NEVER
      cached; rule set is immutable post-construction so no invalidation is needed): **75 / 79
      ns/op** — masking cost no longer scales with the number of custom rules, which is exactly
      the regulated-industry configuration (cuit/dni/iban/… stacked on top of the defaults).
      140 tests green.

---

## Phase 7 — hardening backport (from SyntropyLog JS 1.4.0/1.4.1, 2026-07-14)

The JS sibling shipped a hardening wave; these are the pieces that apply to .NET
(ReDoS does NOT — sl4n already enforces a REAL 100 ms regex timeout by default,
something V8 cannot do; and there is no native-addon fallback to observe).

- [x] **7.1 Masking decision cache** — RESOLVED IN MERGE: the same family fix was implemented
      independently upstream (2026-07-11, benchmarked 642→79 ns/op — see the backlog entry
      above) while this branch built its own. The merge kept the upstream implementation
      (`FindMatchingRule`/`ScanRules`, internal `DecisionCacheMax`, its test suite) and
      grafted this branch's unique addition on top: public **`HasRuleFor(key)`** — a cached
      decision lookup the worker needs for 7.5's message re-render (timeout ⇒ `true`,
      fail-secure).
- [x] **7.2 Durable outage observability** — `DurableFileTransport.TryForward` swallows the
      inner failure (`catch { return false; }`): buffering IS the handling, but the operator
      never learns an outage started, why, or that it recovered — and the worker can't see it
      either (the durable eats the exception before per-transport isolation). Add optional
      ctor callbacks, default null ⇒ behavior byte-identical: `onOutageStarted(Exception)`
      fired ONCE per false→true backlog transition (JS 1.4.1 "report once, cached" lesson),
      `onBacklogDrained(int delivered)` on full drain.
- [x] **7.3 Poison spool line** — a crash mid-`Append` leaves a truncated JSON line;
      `Deserialize` then throws inside `Drain()` on every subsequent `Log()` → the spool is
      wedged forever. Skip unparseable lines (they were never a complete entry), report via
      an optional `onCorruptLine(Exception, string)` callback.
- [x] **7.4 CI executes the AOT claim** — ci.yml only builds+tests JIT, and only on `main`
      (develop never runs CI!). Add develop to triggers, and an `aot-smoke` job: publish a
      tiny console app with `PublishAot=true`, RUN the binary, assert masked output
      (password `[REDACTED]`, no cleartext PII). Compiling proves it links; this proves it
      runs. Mirrors the JS `alpine-smoke` job.
- [x] **7.5 ★ PII LEAK: template-interpolated values land in `message` unmasked** — found
      while building 7.4. `Sl4nLogger` stores `formatter(state, exception)` (MEL's
      pre-formatted message, RAW values); the worker masks only `StructuredState`. So the
      README's own quick start (`"Card charged {Amount} for {Email}"`) emits the cleartext
      email inside `message` next to a masked `Email` field — looks masked, isn't. The .NET
      twin of JS 1.2.0's message-first routing fix. The README output IS the contract; fix
      the code to match it: when any state key has a masking rule (a cached decision — 7.1
      synergy), re-render `message` from `{OriginalFormat}` using the MASKED values
      (AOT-safe token substitution; `{{`/`}}` literals honored; format specifiers lose
      fidelity only on re-rendered = masked entries). No state key with a rule ⇒ message is
      byte-identical to MEL's (common case, zero cost beyond the cached lookups).
- [x] **7.6 ★ Double-dispose crash on clean shutdown** — found by RUNNING the 7.4 smoke
      (before AOT even entered the picture): the worker is registered both as a singleton
      and as its own IHostedService — two DI descriptors, one instance — so the
      ServiceProvider disposes it twice, and the second `DisposeAsync()` hit the disposed
      CTS → `ObjectDisposedException` on every clean host shutdown. `DisposeAsync` is now
      idempotent. Exactly why the smoke exists: executed, not claimed.

All of Phase 7 delivered — AOT smoke passes (JIT-verified locally; the CI `aot-smoke`
job publishes with PublishAot on linux-x64 and executes the binary).

Minor cleanups:
- [x] License — set to **Apache-2.0** (Gabriel's call) across `sl4n.csproj` + `sl4n.Testing.csproj`.
- [x] Repo URL fixed to `github.com/Syntropysoft/sl4n`.

---

## Phase 1 — Logging Matrix (design)

**Semantics (from SyntropyLog `docs/logging-matrix.md`):** a declarative per-level whitelist of
**context/scope fields**. Fields not whitelisted for a level never reach a transport. Per-call
structured state (MEL message-template args) is **always** emitted (and masked) — the matrix filters
only the auto-propagating context. `"*"` = allow every context field. `default` = fallback for any
level not listed explicitly.

**.NET mapping:** matrix keys are **MEL level names** (`Trace|Debug|Information|Warning|Error|Critical`)
plus `default`, matched case-insensitively. (SyntropyLog's `info/warn/fatal` aliases are intentionally
NOT supported — sl4n emits MEL names; documenting the mapping instead.)

**Config surface** (`Sl4nConfig.LoggingMatrix : Dictionary<string,string[]>`), binds flat from appsettings:
```json
"loggingMatrix": {
  "default":     ["correlationId"],
  "information": ["correlationId", "userId", "operation"],
  "error":       ["*"]
}
```
AOT path uses a typed builder (LogLevel-keyed → catches "not-a-level" typos):
```csharp
cfg.LoggingMatrix = new MatrixBuilder()
    .Default("correlationId")
    .Level(LogLevel.Information, "correlationId", "userId", "operation")
    .All(LogLevel.Error)
    .Build();
```

**Resolution** (`LoggingMatrix.AllowedFields(levelName)`):
- not configured (empty) → `null` ⇒ allow all (backward compatible).
- level found (or `default`) & contains `"*"` → `null` ⇒ allow all.
- level found (or `default`) → that set.
- configured but level unlisted AND no `default` → empty set ⇒ **drop all context** (strict whitelist;
  docs tell users to always define `default`).

**Files:**
- `src/sl4n/Config/Sl4nConfig.cs` — add `LoggingMatrix` dict.
- `src/sl4n/Matrix/LoggingMatrix.cs` — engine (`Create`, `AllowedFields`, `Empty`).
- `src/sl4n/Matrix/MatrixBuilder.cs` — typed builder.
- `src/sl4n/Transport/Sl4nTransportWorker.cs` — filter scope fields by matrix in `Build()`.
- `src/sl4n/Sl4nServiceCollectionExtensions.cs` — register `LoggingMatrix`, inject into worker.
- `tests/sl4n.Tests/Matrix/LoggingMatrixTests.cs` + worker filtering tests.
- `README.md` — Logging Matrix section.

**Invariant:** `level`/`category`/`message`/`exception` and per-call structured state are never
filtered by the matrix — only scope/context fields are.

## Code review — 2026-12-12 (bugs fixed, unreleased; suggestions open)

All sixteen items below were fixed on 2026-12-12 on `docs/review-2026-12-12`, each with its test seen
red first (or said why not); none is released yet. The *Suggestions* at the end are still open.

A review of `develop` at `3fe2fec` by three independent agents (pipeline, masking, wiring/ASP.NET/
retention), run right after the chasis converged to kit v43. Every **Bug** below was reproduced with a
probe in a scratch copy of the repo, **outside the repo: no test yet** — the fix starts by turning the
probe into a test seen red. What a probe did not reproduce is marked `hipótesis` with its row in the
*Unknowns register*. None of these is covered by a *.NET salvedad*. Ordered by severity.

**Open boundary first — the maintainer's call, blocks item R1:**

- [x] **R1 · MEL scope values are emitted unmasked.** `Sl4nTransportWorker.cs` (scope loop, «Scope
      (context) fields are unmasked») writes every `BeginScope` key/value without `MaskOne`.
      `BeginScope("Checkout for {Email}", "john@example.com")` emits `Email = john@example.com`;
      `BeginScope(new Dictionary<string, object?> { ["password"] = "hunter2" })` emits
      `password = hunter2`. With a matrix, a whitelisted sensitive field still goes out in clear.
      The three sources disagree: `llms.txt` (*Emitted entry*) says scope fields are «never masked»;
      `README.md` (*Two pipelines*) says the log pipeline «mask[s] sensitive values»; Node masks the
      whole entry, context included (`Logger.ts`, `maskingEngine.process` over context + bindings +
      metadata). An unregistered divergence. `Worker_IncludesScopeFields_Unmasked` pins only
      `correlationId`, which is not sensitive, so no test can go red on this. **Boundary:** mask
      scope values like call state (parity, and the README holds), or declare it a salvedad (scopes
      are context, not user data) and fix the README. Until decided, the code is not touched.

      **Decided (2026-12-12, Gabriel): mask the scope.** **Done (unreleased):** the worker masks
      each scope field with `MaskOne`, exactly as a state field, after the matrix filter; a sink
      under `Sl4nTransportKeys.Unmasked` still gets the value as written. `llms.txt` now says scope
      fields are masked; the README already did. Output change for anyone who put a sensitive key in
      a scope: it now comes out masked — the point of the fix. `Worker_IncludesScopeFields_Unmasked`
      pinned only `correlationId` and is renamed to what it checks; four tests seen red first
      (password, Email, a card number, and the exempt sink).

**Bugs:**

- [x] **R2 · A `null` context value breaks every outbound HTTP call.** `Sl4nContext.cs`
      (`GetPropagationHeaders`, `ctx[e.Key]!.ToString()!`), reached from `Sl4nDelegatingHandler`.
      `Push(("tenantId", user?.TenantId))` on an anonymous request, with `tenantId` in an outbound
      map → `NullReferenceException` out of `HttpClient.SendAsync`. `Push`/`Set` take `object?`, so
      this is the API's own shape; propagation must never break the app's call. Found by two of the
      three reviewers independently. No test pushes a null value.

      **Done (2026-12-12, unreleased):** a field with no value is left out, as in Node
      (`ContextManager.getPropagationHeaders`: `value !== undefined && value !== null`); a value
      whose `ToString()` is null too. Three tests seen red first (`NullReferenceException`): two on
      `GetPropagationHeaders`, one through `Sl4nDelegatingHandler`, where the call now goes out.
- [x] **R3 · A masking rule with no usable `pattern` is dropped and the host starts.**
      `MaskingEngine.cs` (`if (string.IsNullOrWhiteSpace(rc.Pattern)) continue;`);
      `Sl4nConfigurationValidator` never looks at `pattern`. `"patterns"` (typo), `"pattern": [...]`,
      `""` and a rule with no pattern all start the host, and `cvv=123` stays `123`. Node rejects a
      missing or non-string pattern at init (`config.validator.ts`, `validateMaskingRule`). Same class
      as the strategy/spec items fixed «as written» in 1.3.0/1.4.0. No test.

      **Done (2026-12-12, unreleased): rejected, not skipped** — the decision of 2026-12-04 (the
      declaration is what runs, or the host does not start) applied to the pattern.
      `MaskingEngine.Create` throws `Sl4nConfigurationException` naming the rule's index for a
      missing, empty or blank pattern; an array or an object under the key binds as no pattern, so it
      lands there too. One place covers configuration and code. An empty string is rejected rather
      than read as Node's match-every-key `new RegExp('')`: a rule that masks every field is never
      what was meant. `MaskingRulePatternTests`: nine seen red first, plus a control that a rule with
      a pattern still masks.
- [x] **R4 · Logs written after the worker stops vanish with no counter.** Nothing in `src/` calls
      `Writer.Complete()`; `StopAsync` only cancels. In a generic host, a hosted service registered
      before `AddSl4n` stops after the worker, and its stop log, or any line after `RunAsync()`
      returns, sits in a channel nobody reads: `IsEnabled` is still true, `ChannelDrops` and
      `FailedEntries` stay 0. ASP.NET is not affected (Kestrel registers after user services).
      `Sl4nLoggerTests.Log_AfterChannelClosed_IsNotEmitted` completes the writer itself, which
      production never does: a test that passes while lying.
      **Decided (2026-12-12, Gabriel):** after the worker stops, an entry is written synchronously
      on the caller's thread through the same pipeline (masking included) until dispose; after
      dispose it is counted as dropped.
      **Done (unreleased):** once its drain loop has really ended, `StopAsync` closes the channel
      and writes what was queued in between; from then on the logger, whose `TryWrite` now fails,
      hands each entry to `Sl4nTransportWorker.WriteAfterStop`, which builds and delivers it on the
      caller's thread under a lock (taken only after the loop ends: the hot path stays lock-free). If
      the loop is still running past the host's timeout, nothing changes: it keeps reading. After
      `DisposeAsync`, an entry is counted in `DroppedEntries` — a counter idle since 1.2.0, now
      documented for this. The provider resolves the worker lazily, so a transport that takes an
      `ILogger` cannot create a cycle. `ShutdownLoggingTests` (a real generic host): three seen red
      first. The lying test is renamed to what it checks: a provider built with no path after close.
- [x] **R5 · A long retention policy silently drops the very logs it tags.** `RetentionWindow.Until`
      (`AddYears`/`AddMonths`) overflows for `{ "years": 9999 }` — the natural way to write «keep
      forever» — which passes startup validation. Every entry in that scope throws in `Build`, is
      skipped by the worker and counts only as `FailedEntries`. `RetentionRegistry.Until` throws the
      same way. The registry's own design says an unusable window fails at startup. No test.

      **Done (2026-12-12, unreleased): rejected at startup**, as the ambiguous-unit check already
      was. `RetentionRegistry.Create` computes each window from the day the host starts and throws
      `Sl4nConfigurationException` naming the policy when it ends past `DateOnly.MaxValue`
      (9999-12-31). A «keep forever» policy is still not expressible: a long, computable window is
      (1000 years passes). Four tests seen red first (years 9999, and `int.MaxValue` in each unit).
      Residual, by construction: a window accepted today that overflows for an entry stamped
      thousands of years later still drops that entry, counted — only windows of ~7,900 years reach it.
- [x] **R6 · Two context fields mapped to the same outbound header make every call throw.**
      `GetPropagationHeaders` → `ToImmutableDictionary` keyed by header name:
      `{ correlationId: "X-Request-Id", requestId: "X-Request-Id" }` → `ArgumentException` from
      `SendAsync`. Nothing validates the map at startup. No test.
      *Since R2's fix it no longer throws:* the headers are built field by field and the last field
      enumerated wins, which is what Node does (`result[wireName] = …`). What is left is the
      boundary: reject the duplicate at startup (Node does not), or keep last-wins and document it.
      **Decided (2026-12-12, Gabriel): reject at startup** — a map that sends two fields to one
      header does not do what it says. Registered under *.NET salvedades*.
      **Done (unreleased):** `Sl4nOptionsValidator` (new, registered by every `AddSl4n`, so it covers
      configuration and code alike) fails the options with the target, the name and both fields;
      names compared ignoring case. Three tests seen red first.
- [x] **R7 · `DurableFileTransport` never retries the sink once the spool cannot be written.**
      With a backlog, `Log` runs `Append` before `Drain`; if `Append` throws (spool directory not
      creatable, no permission, disk full) it never reaches `Drain`/`TryForward`, so a recovered sink
      is never retried and every later entry is lost, each counted only as a transport failure. Every
      `DurableFileTransportTests` case uses a writable path.
      **Done (2026-12-12, unreleased):** a failed append no longer stops the probe: the backlog is
      drained anyway, and the entry that could not be spooled goes to the sink live once the backlog
      is gone (order kept); if the sink is still down it is lost and the append's exception reaches
      the worker, which counts it. `DurableSpoolUnwritableTests`: a spool directory that cannot be
      created, and a spool turned read-only (Unix only); both seen red first.
- [x] **R8 · A `double`/`float` NaN or ±Infinity drops the whole line** from `ConsoleTransport` and
      from the durable spool: `Utf8JsonWriter.WriteNumberValue` throws `ArgumentException`. During
      an outage, the entry that starts it is neither delivered nor spooled although
      `onOutageStarted` already fired. No test.
      **Decided (2026-12-12, Gabriel):** written as the strings `"NaN"`, `"Infinity"`, `"-Infinity"`
      (Node's `JSON.stringify` gives `null`: the value is kept here). Registered under *.NET
      salvedades*. **Done (unreleased):** one `JsonValueWriter` now serves `ConsoleTransport` and
      `DurableFileTransport` (each had its own copy), so stdout and the spool cannot drift apart.
      `NonFiniteNumberTests`: seven seen red first (six values on stdout, and the outage entry that
      was neither delivered nor spooled), plus a control that a finite number stays a number.
- [x] **R9 · A 500 response never carries the correlation header.** `Sl4nMiddleware` writes response
      headers before `next()`; with `UseSl4n` first (as documented), `UseExceptionHandler`'s
      `Response.Clear()` strips them; with the exception handler first, the error log also loses
      `correlationId`. Pattern for the fix: `Response.OnStarting`. Only the happy path is tested.
      **Done (2026-12-12, unreleased):** the headers are computed before `next()` (while the context
      is current) and written in `Response.OnStarting`, which survives `Response.Clear()`, in either
      order; a header the app set itself is still kept. The error log keeps its `correlationId` only
      with `UseSl4n` first — now said in the README and the middleware's XML doc.
      `ErrorResponseCorrelationTests`: the two 500 cases seen red first; the error-log and app-header
      cases pin what already held.
- [x] **R10 · `llms.txt` promises that `Sl4nContext.Push` reaches the logs.** Its snippet says «every
      log in here carries it»; only MEL `BeginScope` reaches a log line, and the README says
      `Sl4nLogger` knows nothing of `Sl4nContext`. `llms.txt` ships with the package: a contract bug.
      **Done (2026-12-12, unreleased): the docs follow the design**, which keeps the two pipelines
      apart on purpose (README, *Two pipelines*). `llms.txt` and the XML doc of `Sl4nContext` (which
      said the same) now say it reaches outgoing calls, not log lines; the README's *Manual context*
      shows the `BeginScope` that puts the field on the logs. Docs only, no test.
- [x] **R11 · User fields can overwrite `level`, `message`, `timestamp`, `category`; a template scope
      leaks `{OriginalFormat}`.** No reserved-key guard in the worker's state and scope loops.
      `LogInformation("charged {level}", "gold")` emits `level = gold` on an Information entry;
      `BeginScope("Order {OrderId}", 42)` adds `{OriginalFormat} = Order {OrderId}` to every line.
      **Decided (2026-12-12, Gabriel):** the framework wins, the user's value is dropped, and the user
      has to know these names are reserved and cannot be overlapped — without breaking «logging
      never throws». `{OriginalFormat}` leaves the scope. **Done (unreleased):** the reserved names
      are every field the framework writes (`Sl4nReservedFields.Names`: the four above, `exception`
      and the four retention fields), compared exactly. At compile time, analyzer **SL4N001**
      (`src/sl4n.Analyzers`, shipped inside the `sl4n` package under `analyzers/dotnet/cs`, severity
      Error) flags constant templates in `Log*`, `BeginScope`, `LoggerMessage.Define*` and
      `[LoggerMessage]`. At run time, on the logging thread, a reserved field is dropped, counted in
      `ReservedFieldDrops` and reported once per name through `OnLogFailure` as
      `Sl4nReservedFieldException`. `ReservedFieldTests` (12 of 14 seen red first; the two that
      passed pin exact names and the runtime/analyzer list), `ReservedFieldAnalyzerTests` (seen red
      with the analyzer broken on purpose), and `package-smoke.sh` now checks the analyzer is in the
      `.nupkg` and fails a consumer's build with `{level}`. Registered under *.NET salvedades*.
- [x] **R12 · A regex timeout is evaluated and reported twice per field.** The worker calls
      `MaskOne` and then `HasRuleFor` on the same key, and timeouts are (rightly) not cached:
      `OnMaskingError` fires twice, `MaskingFailures` counts 2 for one field, and the worker spends
      twice the timeout on it (`^(a+)+$`, 50 ms → 99 ms).
      **Done (2026-12-12, unreleased):** `MaskingEngine.MaskOne(key, value, out hasRule)` answers both
      from one evaluation, and the worker uses it. Seen red first (two errors for one field).
- [x] **R13 · `DisposeAsync` ignores the host's shutdown timeout.** It awaits the drain loop with no
      bound: a transport stuck in `Log` held dispose for the sink's whole 5 s after `StopAsync` gave up
      at 200 ms. That a permanently hung sink keeps the host from ever exiting was `hipótesis`.
      **Done (2026-12-12, unreleased):** after `StopAsync`, dispose does not wait again (the host
      already spent its shutdown timeout); with no stop before it, it waits up to 30 s, the default
      of `HostOptions.ShutdownTimeout` since .NET 6 (`oficial`: the `HostOptions` API docs). A loop
      still stuck keeps its token and buffers: leftovers are not written, and what arrives after
      dispose is counted as dropped. `HungSinkDisposeTests` (a sink stuck 30 s, a 100 ms stop):
      seen red first at the 10 s guard; now `empírico`, and its row left the Unknowns register.
- [x] **R14 · `RetentionRegistry`'s «cannot change after construction» is false.** It copies the
      dictionary, not the `RetentionPolicy` objects (public setters): mutating
      `IOptions<Sl4nConfig>.Value.RetentionPolicies["SOX"]` changes the live registry, and can make a
      two-unit policy that skips the startup ambiguity check.
      `Policies_AreCopied_SoTheCallersDictionaryCannotChangeThemLater` only replaces entries.
      **Done (2026-12-12, unreleased): copied in and copied out.** The constructor copies each
      policy, `Create` validates the copy (what is validated is what is kept), and `Resolve`,
      `TryResolve` and `Policies` hand out copies; the logging path reads the kept policy through an
      internal lookup, with no allocation. Observable change: `Resolve` returns a new object each
      call. Seen red first (`Policies_AreCopied_SoEditingAPolicyObjectCannotChangeThemLater`).
- [x] **R15 · `MaskingEngine(IReadOnlyList<MaskingRule>)` keeps the caller's list.** A rule added to
      it after a key's decision was cached never applies to that key. Node clears the cache on
      `addRule`. Copy the list in the constructor.
      **Done (2026-12-12, unreleased):** the constructor copies the list; the rule set is fixed, as
      the decision cache assumes (sl4n has no `addRule`). Seen red first.
- [x] **R16 · The XML doc of `Sl4nDelegatingHandler` shows a registration that throws.**
      `.AddHttpMessageHandler<Sl4nDelegatingHandler>()` → `InvalidOperationException`, since
      `AddSl4n` does not register the handler. The README's lambda form works.
      **Done (2026-12-12, unreleased):** the XML doc shows the README's lambda form, and says why the
      generic one throws and how to make it work. Docs only, no test.

**Suggestions** (not bugs; each is a decision or a hardening):

- [ ] `RegexTimeoutMs <= 0` switches off the only ReDoS defence: `^(a+)+$` took 5.3 s on a 27-char key.
      Node requires a positive timeout and rejects explosive patterns at init. Reject `<= 0`, or use
      `RegexOptions.NonBacktracking` for custom rules (AOT-safe: `hipótesis`, `TODO: validar`).
- [ ] `UseSpyTransport` leaves keyed sinks (`Sl4nTransportKeys.Unmasked`) registered, though its doc
      says it replaces every `ITransport`: a consumer's test with a keyed durable sink still writes to disk.
- [ ] The outbound handler appends its header next to one the caller already set
      (`X-Correlation-Id: explicit-id, ctx-id`).
- [ ] `AddSl4n` registers a configuration change-token source but everything reads `IOptions` once: a
      reload changes nothing. Ties to *Hot reconfiguration* above.
- [ ] The timestamp comes from `DateTimeOffset.UtcNow`, not `TimeProvider`, so retention cannot be
      tested end to end with a fake clock.
- [ ] `Sanitizer` strips C0 and DEL but not C1 CSI (`U+009B`), which Node strips. Unregistered. Its
      impact on terminals that honour C1 in UTF-8 is `hipótesis` (`TODO: validar`).
- [ ] Node's global `masking.maskChar` / `masking.preserveLength` do not exist in `MaskingConfig` and
      are ignored when written. Unregistered divergence (not probed).
- [ ] `DurableFileTransport`: the partial-drain rewrite is not atomic (write a temp file and rename),
      and an IO error in `Recover()` escapes DI construction and stops the host from starting.
- [ ] `Sl4nStats` is documented as a «consistent point-in-time snapshot», but its counters are read
      one by one.
- [ ] Neither AOT smoke executes `Sl4nDelegatingHandler` or retention stamping.

## Unknowns register

Every claim about MEL, ASP.NET, the runtime or NuGet that could not be validated is a `hipótesis`:
it carries a `TODO: validar` next to the claim and a row here, in the same commit (chasis §4). The
TODO is the anchor; this table is the index. A row leaves when the claim becomes `oficial` (doc or
source, cited) or `empírico` (a test in this repo) — say which, in the commit that removes it.

| Claim | Where the `TODO: validar` lives | How it would be validated |
| :--- | :--- | :--- |
| `RegexOptions.NonBacktracking` is supported under Native AOT | *Code review — 2026-12-12*, suggestion on `RegexTimeoutMs` | runtime docs, or a custom rule with it in `tests/sl4n.AotSmoke` |
| Terminals that honour C1 controls in UTF-8 act on a bare `U+009B` CSI that `Sanitizer` lets through | *Code review — 2026-12-12*, suggestion on C1 CSI | terminal docs (xterm, VT220 8-bit controls), or a reproduction |
