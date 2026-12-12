# Changelog

All notable changes to **sl4n** are documented here. This project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html) and
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Changed — internal

- **Package validation compares against 1.5.0.** `PackageValidationBaselineVersion` moves from
  1.4.0 to 1.5.0 in `sl4n`, `sl4n.AspNetCore` and `sl4n.Testing`, now that 1.5.0 is on nuget.org:
  a change that breaks what 1.5.0 published fails the pack.

## [1.5.0] — 2026-12-12

Minor: nothing public is removed or changes signature. Added: `Sl4nReservedFields`,
`Sl4nReservedFieldException`, `Sl4nStatsSnapshot.ReservedFieldDrops`, and the analyzer `SL4N001`,
shipped inside the `sl4n` package (no new dependency: the package depends on what 1.4.0 did). A code
review of the whole pipeline found sixteen bugs, all fixed here (`PARITY-ROADMAP.md`, *Code review —
2026-12-12*). **Behavior changes, all in *Migrating*:** a build can fail with `SL4N001`; scope
values are masked; three configurations that did not do what they said now stop the host; a
template scope no longer adds `{OriginalFormat}`; and non-finite numbers are written as strings.

### Added

- **sl4n's own field names are reserved, and the build says so.** `timestamp`, `level`, `category`,
  `message`, `exception`, `retention`, `retentionClass`, `retentionDays` and `retentionUntil` are
  written by the framework (`Sl4nReservedFields.Names`, compared exactly). Until 1.4.0 a user field
  of the same name overwrote it: `LogInformation("charged {level}", "gold")` emitted `level = gold`
  on an Information entry. Now the framework wins, at two levels:
  - **At compile time, analyzer `SL4N001` (severity Error)** flags a reserved name in a constant
    template passed to the `Log*` extensions, `BeginScope`, `LoggerMessage.Define*` or a
    `[LoggerMessage]` method. It ships inside the `sl4n` package (`analyzers/dotnet/cs`), so
    referencing the package is enough. CI checks that it is in the `.nupkg` and that it fails a
    consumer's build.
  - **At run time** (a name the analyzer cannot see: a dictionary state, a template built at run
    time), the user's field is dropped on the logging thread, counted in
    `Sl4nStatsSnapshot.ReservedFieldDrops`, and reported once per name through `OnLogFailure` as a
    `Sl4nReservedFieldException` that names the field. Logging still never throws.

### Changed

- **`BeginScope` values are masked like the call's own state.** Up to 1.4.0 the worker wrote scope
  fields without masking: `BeginScope("Checkout for {Email}", email)` and a scope dictionary with a
  `password` key went out in clear, whitelisted by the matrix or not. The README already said the
  log pipeline masks; `llms.txt` said scope fields were never masked. SyntropyLog masks the whole
  entry, context included, and now so does sl4n. A sink registered under
  `Sl4nTransportKeys.Unmasked` still gets the values as written.
- **A scope opened with a template no longer adds `{OriginalFormat}`** to every line inside it.
- **Three configurations that did not do what they said now stop the host**, naming the entry:
  - a masking rule with no usable `pattern` (missing, empty, blank, or an array or object, which
    bind as no pattern): it was skipped, so the field it was written for went out in clear;
  - a retention policy whose window ends past 9999-12-31 (`{ "years": 9999 }`): every entry tagged
    with it failed to build and was dropped, counted only in `FailedEntries`;
  - an outbound context map that sends two fields to the same header name (compared ignoring case):
    every outgoing call threw `ArgumentException` from `HttpClient.SendAsync`.

  The first two throw `Sl4nConfigurationException`; the third fails options validation. Each
  applies to configuration and to options built in code.
- **`double` and `float` `NaN`, `Infinity` and `-Infinity` are written as the strings `"NaN"`,
  `"Infinity"` and `"-Infinity"`** by `ConsoleTransport` and the `DurableFileTransport` spool, which
  now share one JSON value writer. Before, `Utf8JsonWriter` threw and the whole line was lost; during
  an outage, the entry that started it was neither delivered nor spooled. SyntropyLog writes `null`;
  sl4n keeps the value (a *.NET salvedad* in `PARITY-ROADMAP.md`).
- **`RetentionRegistry` keeps its own copies of the policies.** It copied the dictionary but not
  the `RetentionPolicy` objects, whose setters are public: changing
  `IOptions<Sl4nConfig>.Value.RetentionPolicies["SOX"]` changed the live registry, and could build a
  two-unit policy that skipped the startup check. Now the policies are copied in, and the copy is
  what gets validated; `Resolve`, `TryResolve` and `Policies` hand out copies. Observable change:
  `Resolve` returns a new object on each call.
- **`MaskingEngine` keeps its own copy of the rules.** Built from a list, it kept the caller's: a
  rule added to that list after a field's decision was cached never applied to that field.

### Fixed

- **Nothing logged at shutdown is lost in silence.** In a generic host, a hosted service registered
  before `AddSl4n` stops after the worker: its stop log, and any line after `RunAsync()` returned,
  sat in a channel nobody read, with no counter moving. Once the worker's loop has ended, `StopAsync`
  writes what was queued, and later entries are written synchronously on the caller's thread,
  through the same pipeline (masking included). After `DisposeAsync`, an entry is counted in
  `DroppedEntries`. The hot path stays lock-free; the lock is taken only after the loop ends.
- **Dispose no longer waits again for a sink the host already gave up on.** `DisposeAsync` awaited
  the drain loop with no bound, so a transport stuck in `Log` held it long after `StopAsync` had
  given up. After `StopAsync`, dispose does not wait again; with no stop before it, it waits up to
  30 s, the default of `HostOptions.ShutdownTimeout`.
- **A 500 keeps its correlation header.** `Sl4nMiddleware` wrote the response headers before
  `next()`, and `UseExceptionHandler`'s `Response.Clear()` stripped them. They are now computed
  before `next()` and written when the response starts, in either middleware order; a header the
  app set itself still wins. The error log keeps its `correlationId` only with `UseSl4n` before
  `UseExceptionHandler`, as the README and the middleware's XML doc now say.
- **A `null` context value no longer breaks the outgoing call.** `Sl4nContext.Push(("tenantId",
  null))` with `tenantId` in an outbound map made `HttpClient.SendAsync` throw
  `NullReferenceException` through `Sl4nDelegatingHandler`. A field with no value is left out, as in
  SyntropyLog.
- **The durable spool recovers even when the disk does not.** With a backlog, a spool that could not
  be written (directory not creatable, no permission, disk full) stopped `DurableFileTransport` from
  ever retrying the sink. The backlog is now drained anyway, and an entry that could not be spooled
  goes to the sink live once the backlog is gone, order kept; if the sink is still down, the entry
  is lost and counted.
- **A regex timeout is evaluated and reported once per field**, not twice: `OnMaskingError` fired
  twice, `MaskingFailures` counted 2, and the field cost twice the timeout.
- **Docs:** `Sl4nContext.Push` reaches outgoing calls, not log lines — `llms.txt` and the
  `Sl4nContext` XML doc said otherwise; the README's *Manual context* now shows the `BeginScope`
  that puts a field on the logs. And the `Sl4nDelegatingHandler` XML doc showed
  `.AddHttpMessageHandler<Sl4nDelegatingHandler>()`, which throws because `AddSl4n` does not
  register the handler; it now shows the README's lambda form.

### Changed — internal

- **Package validation compares against 1.4.0.** `PackageValidationBaselineVersion` moves from
  1.3.0 to 1.4.0 in `sl4n`, `sl4n.AspNetCore` and `sl4n.Testing`, now that 1.4.0 is on nuget.org:
  a change that breaks what 1.4.0 published fails the pack.
- **The analyzer is built against the .NET 8 SDK's compiler.** `src/sl4n.Analyzers` targets
  `netstandard2.0` with `Microsoft.CodeAnalysis.CSharp` 4.8.0, so it loads in every SDK the package
  supports (a newer Roslyn fails to load in an older compiler, CS9057), and
  `Microsoft.CodeAnalysis.Analyzers` 3.11.0. Both are build-time only.
- **Test and benchmark dependencies updated.** Tests: xunit 2.9.3, xunit.runner.visualstudio
  4.0.2, Microsoft.NET.Test.Sdk 18.13.0, coverlet.collector 10.1.1, Microsoft.AspNetCore.Mvc.Testing
  8.0.34, FluentAssertions 7.2.2 (8 is under a commercial licence). Benchmarks: BenchmarkDotNet
  0.15.8, NLog 6.2.2, NLog.Extensions.Logging 6.3.0, Serilog 4.4.2; Microsoft.Extensions.* stay on 8,
  the floor sl4n declares. The transitive pins added in 1.4.0 (`System.Text.Json`,
  `System.Net.Http`, `System.Text.RegularExpressions`) are gone: the parents now bring fixed
  versions, and `dotnet list package --vulnerable` reports none. The published packages'
  dependencies do not change.
- **No test redirects `Console.Out`.** It is process-wide, and two tests that did raced with the rest
  of the suite; they now call the transports' pure render functions.
- **CI's AOT jobs remove the Microsoft apt source before installing `clang`**, which failed with a
  403 on the runner images.

### Migrating

- **If your build fails with `SL4N001`**, a template names a reserved field (the list above): rename
  the placeholder, e.g. `{level}` → `{tier}`. Before 1.5.0 that value overwrote the framework's.
- **If a dashboard or test reads a sensitive value from a scope field**, it now comes out masked. To
  keep a raw copy, register that sink under `Sl4nTransportKeys.Unmasked`.
- **If a query reads `{OriginalFormat}`** from a line inside a template scope, it is no longer there.
- **If the host now fails at start** with one of these, fix the entry it names:
  - `Masking rule N has no pattern, so it would mask nothing`: write `"pattern"` as one regular
    expression (`"^(cvv|cvc)$"`), not an array, an object or an empty string;
  - `Retention policy '…' (…) ends past 9999-12-31`: declare a shorter window — a «keep forever»
    policy is not expressible; a long one is (1000 years passes);
  - `Context.Outbound["…"] maps … to the same name '…'`: give each field its own header.
- **If something parses the JSON output**, a non-finite `double` or `float` now arrives as the string
  `"NaN"`, `"Infinity"` or `"-Infinity"` where a number is expected.
- **If you change a `RetentionPolicy` after the host starts**, it no longer changes what is stamped;
  and `RetentionRegistry.Resolve` returns a new object on each call, so compare policies by value.

[1.5.0]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.5.0

## [1.4.0] — 2026-12-04

Minor: nothing public is removed or changes signature. An overload becomes usable under Native
AOT (attributes removed), `MaskSpec` and its members are added, and `sl4n` gains a dependency floor
(`Microsoft.Extensions.Configuration.Binder` ≥ 8.0.2). **Two kinds of behavior change, both in
*Migrating*:** a configuration, or a rule built in code, that was already wrong and was being
ignored, misread or let through in clear now fails at start; and the `Email` and `LastFour`
strategies now emit the family's presets — what a masked value looks like changes, as the default
rules' output did in 1.3.0.

### Added

- **`MaskSpec`: a rule describes its own mask, as data — SyntropyLog's primitive.** From
  configuration, `{ "pattern": "^cuit$", "spec": { "scope": "digits", "unmaskStart": 2,
  "unmaskEnd": 1 } }` turns `20-12345678-9` into `20-********-9`; in code,
  `new MaskingRule(regex, new MaskSpec { … })`. Fields: `Redact`, `UnmaskStart`, `UnmaskEnd`,
  `Scope` (`MaskScope.All`/`Digits`), `KeepAfter`, `MaskChar`, `PreserveLength`. It is
  interpreted as SyntropyLog's `applyMask`, characters counted by code point, and the family's
  fixture (`mask-parity-cases.json`, the 17 cases its TS, Rust, Python and Java ports assert) runs
  here byte for byte. As in SyntropyLog, a `spec` wins over the rule's `strategy`, a name inside
  it that is not a field is ignored, and `"spec": {}` masks every character. Its values are read
  as written, as `strategy` is: a `scope` that is not one name (`"1"` and `"All, Digits"` would
  bind as `Digits`), a negative count, an empty `maskChar`, a list where a value goes
  (`"redact": [true]` bound as `false`) or a spec written as a single value stops the host at start
  with `OptionsValidationException`. Native AOT: bound by the source generator, checked by the AOT
  smoke.

### Changed

- **The `Email` and `LastFour` strategies are the family's presets.** Each strategy is now a
  `MaskSpec` (SyntropyLog's `strategyToSpec`), so sl4n masks as every other port: `Email` keeps the
  first character and the domain (`j***@example.com`; it kept the last character of the local part
  too), and `LastFour` masks only the digits, keeping separators and letters
  (`****-****-****-1234`; it masked every character but the last four). `FullMask` and `Redact` are
  unchanged. This applies to the default rules too. See *Migrating* for what comes out differently.
- **`AddSl4n(IConfiguration)` is Native AOT safe.** `Sl4nConfig` is bound by the configuration
  binding source generator (`EnableConfigurationBindingGenerator`), so the overload no longer
  carries `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`, and a project with trim warnings as
  errors builds with it (it failed with IL2026/IL3050 — reported by stockflow against 1.1.0). A
  well-formed configuration binds as before: nested dictionaries, the `AutoGenerate` set, the rules
  with their strategy, the matrix arrays, the retention policies (`AddSl4nConfigurationBindingTests`,
  written against the reflection binder first; and bound, published and executed in the AOT smoke).
  A malformed one is where the two binders differ — the next two entries. `sl4n`
  now depends on `Microsoft.Extensions.Configuration.Binder` 8.0.2 directly: the generator in 8.0.0
  emits a `SYSLIB1100` per reflection type reachable from the `OnLogFailure`/`OnMaskingError`
  delegates.
- **A value that does not convert inside a rule or a retention policy fails at startup.** Up to
  1.3.0 the reflection binder dropped that element with no error — a custom masking rule with a
  misspelled `strategy` simply did not exist, and its field went to the default rules or out in
  clear; a policy with `"years": "seven"` vanished and `BeginRetentionScope` failed later, on a log
  call. Now reading the options throws `InvalidOperationException` naming the key, at host start —
  where an invalid scalar (`"regexTimeoutMs": "abc"`) already failed.
- **A `loggingMatrix` level that is not a non-empty array fails at startup.** `"error": "*"`,
  `"error": []`, or `sl4n__loggingMatrix__error=*` in the environment: the generated binder makes
  that level an empty list — no context field on any line at that level, silently — where the
  reflection binder skipped the key and the level fell back to `default`. Neither is what was
  written, so reading the options now throws `OptionsValidationException` naming the key
  (`sl4n:loggingMatrix:error must be an array of field names, e.g. ["*"]`). The same happens when a
  single value is laid over an array (an environment variable over `appsettings.json`), which the
  binder ignored. Only configuration is checked: an empty level set in code is still accepted.

### Fixed

- **A masking strategy outside the enum no longer lets the value through in clear.** An enum takes
  any number, and both configuration binders produce one: `"strategy": "99"` binds as
  `(MaskingStrategy)99`, `"strategy": "Redact, LastFour"` as `(MaskingStrategy)6`. `MaskingRule`
  had no arm for it and returned the value as it came — and since 1.3.0 custom rules run before the
  defaults, so `{ "pattern": "^password$", "strategy": "99" }` beat the default `[REDACTED]` and
  `password` went out in clear. Now such a rule stops the host from starting:
  `MaskingEngine.Create` throws `Sl4nConfigurationException` naming the rule's index, pattern and
  strategy, and the `MaskingRule` constructor throws `ArgumentOutOfRangeException` for a cast built
  in code. Raised where the services are built, never from the logging path.
- **A masking strategy in configuration means exactly what is written.** Both binders parse it as
  `Enum.Parse` does, so a number or a comma list became some other strategy with no word:
  `"FullMask, Email"` bound as `Email` (a password came out as `h*****2@example.com`), `"4"` as
  `Redact`; an array (`["Redact"]`) or `sl4n__masking__rules__0__strategy__0` laid over a name
  bound as no strategy and ran `FullMask`. `AddSl4n(IConfiguration)` now accepts exactly one
  strategy name, in any case, as the Node reference does (`oneOf(Object.values(MaskingStrategy))`);
  anything else stops the host with `OptionsValidationException` naming the key and the value as
  written. A rule with no strategy keeps the default, `FullMask`.

### Changed — internal

- **CI fails on a High or Critical package advisory.** A new step in `ci.yml` runs
  `dotnet list package --vulnerable --include-transitive` over the whole solution — the published
  packages, the tests and the benchmarks — and fails on any High or Critical, transitive included.
  The command exits 0 whatever it finds, so the verdict comes from its JSON; a report with
  `problems` (a source it could not reach) fails too, since it proves nothing. Seen red on its own
  commit in PR #17 before the bump below.
- **The dev projects no longer pull vulnerable packages.** Pinned in `sl4n.Tests`:
  `System.Text.Json` 8.0.0 → 8.0.6 (GHSA-hh2w-p6rv-4g7w, GHSA-8g4q-xg66-9fp4), `System.Net.Http`
  4.3.0 → 4.3.4 (GHSA-7jgj-8wvc-jh57) and `System.Text.RegularExpressions` 4.3.0 → 4.3.1
  (GHSA-cmhx-cq75-c4mj); in `sl4n.Benchmarks`, `System.Text.Json` → 8.0.6. All High, all
  transitive. The three published packages had none and are unchanged.
- **CI installs the packed `.nupkg` and runs it under Native AOT.** A new job, `package-smoke`
  (`scripts/package-smoke.sh`), packs `sl4n`, `sl4n.AspNetCore` and `sl4n.Testing` into a local
  feed, installs them into `samples/sl4n.PackageTest` — no `ProjectReference`, `sl4n*` mapped to
  that feed only, restored into an isolated packages folder — publishes it with `PublishAot` and
  executes it: one HTTP request through Kestrel and `UseSl4n()`, the correlation id in and back out,
  PII masked in what `SpyTransport` captured, and the three assemblies at the packed version. Until
  now the AOT smoke ran `src/` by `ProjectReference`, and nothing installed what NuGet gets.
  `samples/sl4n.PackageTest` was pinned to 1.0.0 and run by nothing; it is now that consumer.
- **A breaking change to the public API fails the pack.** `sl4n`, `sl4n.AspNetCore` and
  `sl4n.Testing` enable package validation against 1.3.0 (`EnablePackageValidation`,
  `PackageValidationBaselineVersion`): `dotnet pack` compares the new package with the published
  one and fails on a removed type or member, a changed signature and the like (the `CP`
  diagnostics of API Compat). CI packs the three on every PR, and
  `scripts/package-validation-canary.sh` plants a known break — `MaskingPatterns.CredentialField()`
  made internal, in a temp copy — and requires the pack to fail with `CP0002`, so the check is seen
  red, not only green. Until now the bump was decided by reading the diff. The baseline moves by
  hand to each version once it is on nuget.org; a deliberate break is recorded in
  `CompatibilitySuppressions.xml` along with the major bump.

### Migrating

- **`Email` and `LastFour` emit differently** (the default rules for emails, cards, SSNs and phones
  use them). A dashboard, alert or test matching the old shape needs the new one:

  | Strategy | Value | Until 1.3.0 | Since 1.4.0 |
  | :--- | :--- | :--- | :--- |
  | `Email` | `john@example.com` | `j**n@example.com` | `j***@example.com` |
  | `Email` | `ab@x.com` | `**@x.com` | `a*@x.com` |
  | `Email` | `not-an-email` | `************` | `n***********` |
  | `Email` | `a@x.com` | `*******` | `a@x.com` |
  | `LastFour` | `4111-1111-1111-1234` | `***************1234` | `****-****-****-1234` |
  | `LastFour` | `ABCD-1234-5678` | `**********5678` | `ABCD-****-5678` |
  | `LastFour` | `12` | `**` | `12` |

  Both now show more of some values, as the rest of the family does: `Email` an address whose
  local part is one character (`a@x.com`, whole), `LastFour` letters and separators, and a value
  with four digits or fewer. Where that is too much, give the rule `Redact`, `FullMask` or a
  `spec` of your own.
- **`new MaskingRule(regex, MaskingStrategy.Custom)` with no function** masks every character, as
  SyntropyLog does. It used to return `[REDACTED]` through `OnMaskingError`
  (a `NullReferenceException`); pass the function, or a `MaskSpec`.
- If the host now fails at start with `Failed to convert configuration value at 'sl4n:…'`, that
  entry of your configuration was being ignored: fix the value the message names.
- If it fails with `sl4n:loggingMatrix:<level> must be an array of field names`, write that level
  as an array: `"error": ["*"]`, or `sl4n__loggingMatrix__error__0=*` in the environment.
- If it fails with `sl4n:masking:rules:N:strategy is '…', which is not one MaskingStrategy name`,
  write exactly one name: `FullMask`, `Email`, `LastFour`, `Custom` or `Redact`. A number (`"4"`),
  a comma list (`"FullMask, Email"`) or an array used to run a different strategy from the one
  written; the numbers were `0` FullMask, `1` Email, `2` LastFour, `3` Custom, `4` Redact.
- If it fails with `Masking rule N (pattern '…') has strategy '…', which is not a MaskingStrategy`,
  a `MaskingConfig` built in code carries a cast outside the enum: use one of the names above.
- With `IOptionsMonitor<Sl4nConfig>` and a configuration that reloads, a bad value now makes the
  reload throw where the bad entry used to be dropped; it already did for a bad scalar.

## [1.3.0] — 2026-12-04

Reported by stockflow against 1.2.0 (`pedidos/PEDIDO-STOCKFLOW-enmascarado-y-correlacion.md`). Minor: one
strategy and one option enter, no signature changes — **but more fields are masked, and credentials
come out as `[REDACTED]` instead of asterisks.** If a test of yours asserts on the old output, see
*Migrating* below.

### Fixed

- **The default masking rules are SyntropyLog's.** Until 1.2.0 they matched the exact name only
  (`^(token|key|auth|jwt|bearer)$`), so `RefreshToken`, `refresh_token`, `AccessToken`,
  `access_token` and `ClientSecret` went out **in clear**. Each term now matches anywhere in the
  name, with SyntropyLog's terms (credentials, connection strings, session ids, …) and its order.
  This over-masks on purpose, as SyntropyLog does: `Monkey`, `author`, `passport`, `className` are
  masked too. Exceptions: `mail`, `mobile` and `tel` still match the exact name only, so nothing
  1.2.0 masked goes out in clear and `mailbox` or `hotel` stay readable. Parity is checked against a
  fixture generated by running SyntropyLog's engine (`MaskingParityTests`).
- **Credentials no longer show their length.** The built-in password, token and credential rules
  redact to `[REDACTED]`, as SyntropyLog does; until 1.2.0 they wrote one `*` per character, and a
  credential's length says what kind it is.
- **A custom masking rule decides its field.** Custom rules are now evaluated before the built-in
  ones (first match wins). Until 1.2.0 a built-in rule always won: a custom `phone` rule in
  `FullMask` still produced `******4444`, and the only way out was `EnableDefaultRules = false`.
- **An inbound context header can no longer inflate every log line.** A value longer than
  `ContextConfig.MaxInboundLength` (128) is discarded — not cut, since a cut id would not match the
  caller's — and generated anew if the field is in `AutoGenerate`. Until 1.2.0, 8,000 characters in
  `X-Correlation-Id` went into every line of the request.

### Added

- `MaskingStrategy.Redact` — the whole value becomes `[REDACTED]`, whatever its length. Usable in
  custom rules; `FullMask` is unchanged.
- `MaskingPatterns.CredentialField()` — the pattern behind the new catch-all credential rule.
- `ContextConfig.MaxInboundLength` (default 128; non-positive disables the cap).

### Migrating

- Assertions on a credential's masked value: `"*******"` → `"[REDACTED]"`.
- A custom rule that only existed to be overridden by a default one now wins: check its strategy.
- Fields whose names merely contain a term (`author`, `Monkey`) are now masked; if one must stay
  readable, there is no allow-list yet — rename the field or disable the defaults and declare yours.
- An inbound id over 128 characters is no longer taken: raise `MaxInboundLength` if yours are longer.

## [1.2.0] — 2026-12-04

### Fixed

- **A log whose state reads live data no longer kills the worker** (reported by stockflow against
  1.1.0). MEL's state can be a view over live objects: ASP.NET's "Request finished" log
  (`HostingRequestFinishedLog`) reads the request's `HttpContext` when enumerated. The worker read it
  later, on its own thread — after Kestrel had recycled that context — and a
  `NullReferenceException` from `FeatureReferences.UpdateCached` ended it: not one more line was
  written for the life of the process, nothing counted it, and the exception surfaced at host
  shutdown. `Sl4nLogger.Log` now copies the state's pairs on the logging thread, while the request is
  alive, and the worker only reads the copy. Reproduced with a real `TestServer` request in
  `RequestFinishedLogTests`.
- **No entry kills the worker.** One that still throws while built (e.g. an exception whose
  `ToString()` throws) is skipped, counted and reported through `OnLogFailure`; the worker keeps
  draining. Until 1.1.0 only `ObjectDisposedException` was caught.
- **Logging never throws to the caller, now also when the message formatter or the state throws.**
  The line is written with what could be read: without the state's fields, or with the template as
  the message when the formatter throws.
- **A throwing `OnLogFailure` hook can no longer take the worker down** (or reach the caller).

### Added

- `Sl4nStatsSnapshot.ChannelDrops` — entries the bounded channel discarded under pressure. Closes
  the known gap where `DropOldest` dropped silently while `DroppedEntries` read 0 (stockflow: 20,000
  lines in a burst, 5,141 written, `DroppedEntries` 0).
- `Sl4nStatsSnapshot.FailedEntries` — entries that failed while read or built. Both are init
  properties, not positional parameters: the snapshot's constructor and `Deconstruct` are unchanged.

### Changed

- `DroppedEntries` is no longer incremented: its only cause — the worker reading a disposed lazy
  state — is gone. It stays in the snapshot for compatibility.
- One allocation more per log call that carries state: the copy of its pairs, paid by the caller.
  Measured on Apple M2 / .NET 11 with the repo's benchmarks, 1.1.0 → 1.2.0: `ComparativeBenchmark`
  `sl4n` row 601 B / 285 ns → 827 B / 333 ns; `Sl4nLoggerBenchmark` 579 B / 211 ns → 688 B / 252 ns.

## [1.1.0] — 2026-08-23

Additive throughout — nothing existing changes shape, no migration needed. Three features that
close long-standing parity gaps with the Node reference, plus the tooling that keeps the build
honest.

### Added

- **Masking exemption per sink — the audit trail gets the truth (1.1.0).** Masking runs once before
  the transport loop, so until now every sink received the same redacted entry. That is right for
  consoles and APMs and wrong for exactly one: the audit ledger, where `j**n@example.com` proves
  nothing. A sink registered under `Sl4nTransportKeys.Unmasked` now receives the values as they
  arrived, plus MEL's own message instead of the re-rendered one.

  The exemption is **keyed DI**, not an sl4n API: `AddKeyedSingleton<ITransport>(Sl4nTransportKeys.Unmasked, sink)`.
  The JS reference matches exempt sinks by name and therefore needs an `UnknownExemptTransportError`
  to catch a typo that would silently mask the one sink holding the evidence. Here the framework
  keeps the two groups apart on its own — keyed services do not come back from `GetServices<T>()` —
  so that failure cannot be expressed. Forgetting the key masks the sink, which errs safe.

  It skips masking and **nothing else**: the logging matrix still filters context fields and the
  sanitizer still strips control characters. Both are pinned by test.

  Cost when unused is zero: the second projection is allocated only if a sink is registered under
  the key. The state is enumerated **exactly once** either way — it is a lazy reference that can
  hang off a disposed request scope, so a re-enumeration would drop the entry for every sink, not
  just the exempt one. Pinned by `LazyState_IsEnumeratedExactlyOnce_WithExemptSink`.

  Verified under Native AOT by publishing and **executing** the smoke binary, which now asserts both
  sides: no cleartext on the console, cleartext in the keyed sink.

  **Measured, not assumed.** The change unified the masking loop (per-key `MaskOne` instead of the
  lazy `Apply` projection) so the state is read once. On an Apple M2 that made the masked path
  **8% faster and 88 B lighter per entry** — the LINQ iterator and its capturing closure are gone.
  The exempt sink costs 65 ns and **zero extra allocation** on top. Numbers come from the new
  `WorkerBuildBenchmark`; the pre-existing benchmarks could not see any of this (see below).

- **`retentionUntil` — the compliance window materialised at write time (1.1.0).** An entry tagged
  with a retention policy now also carries the date its window ends, so a purge is an indexable
  range scan (`WHERE retention_until < CURRENT_DATE`) instead of a computed expression, and records
  filed under an older revision of a policy keep the window that was in force when they were
  written. `retentionDays` stays; nothing that reads it breaks.

  `RetentionPolicy` gained **`Months`** and **`Years`** alongside `Days`. Declare exactly one:
  declaring two throws the new `Sl4nConfigurationException` **at startup**, never from the logging
  path. An ambiguous compliance window has no safe default, and a host that refuses to boot is
  better than records swept on a date nobody chose. This is the library's first `throw` anywhere,
  and it is deliberately confined to service construction.

  **The arithmetic rounds long, on purpose.** .NET's `AddMonths`/`AddYears` clamp to the last day of
  a short target month — 31-Jan + 1 month gives 28-Feb — which ends a window up to three days early,
  the exact failure retention exists to prevent. sl4n rolls forward (31-Jan + 1 month → 3-Mar),
  matching the JS sibling. Pinned by test across every short month and both leap-day cases.

  Prefer the calendar unit: `days` is exact but drifts. `2555` — the value this README used to
  show for SOX — is 7 × 365 and misses two leap days, ending two days before seven actual years.

  Anchored to the **event's own timestamp**, not to the clock the worker reads: the worker can be
  seconds behind under backlog, and a window that moved with queue depth would not be reproducible
  from the entry. No timestamp and no declared unit both mean the field is omitted, never guessed.

  Emitted as an ISO `yyyy-MM-dd` string rather than a `DateOnly`, because the JSON transport would
  have formatted a bare `DateOnly` with the server's culture — `8/23/2033` in `en-US`, `23/8/2033`
  in `es-AR`. Pinned by test under three cultures.

  Cost, measured with `WorkerBuildBenchmark`: +93 ns and +72 B on entries whose policy resolves;
  every other path is unchanged within noise.

- **Resolve a retention policy without going through a logger (1.1.0).** A domain write path that
  persists the retention class in its own column now gets the same answer the logger stamps, from
  the same registry and the same arithmetic. `RetentionRegistry` — already public and already
  registered in DI — gained:

  - `Policies` — the frozen registry, enumerable.
  - `Resolve(name)` — throws `RetentionPolicyNotFoundException` (carrying the name and the sorted
    available ones) instead of returning null. The caller is deciding how long to keep a record; a
    null there persists it with no retention at all, discovered at audit time rather than deploy
    time. `TryResolve` stays for callers where a miss is a branch, not a bug.
  - `Until(name, at)` — the same `retentionUntil` the logging path stamps.

  The registry is now genuinely immutable. `IReadOnlyDictionary` does not make a map read-only: a
  downcast to `IDictionary` brings the mutators back, and a caller who kept the dictionary it passed
  in could edit it afterwards. Either route could redefine a compliance window for records already
  written under the old one. It copies on construction and exposes a real `ReadOnlyDictionary`;
  both routes have a test.

- **`llms.txt`** — the compact API contract for code-generating agents, mirroring the Node
  sibling's. Every fact in it was checked against the source or its test, including the two that
  are easy to get wrong from memory: a configured matrix with no `default` drops all context on an
  unlisted level, and the dictionary handed to `ITransport.Log` is reused across entries. Ships
  inside the `sl4n` package, so an agent resolving it from NuGet gets the contract without cloning.

### Changed — internal

- **The published projects build with zero warnings, and stay that way.** The 68 outstanding
  `CS1591` warnings (public members with no XML doc) are gone — documented, not suppressed. The
  three published projects now carry `TreatWarningsAsErrors`, so a missing doc on a public member or
  an AOT/trim warning fails the build instead of joining a pile nobody reads. That pile was already
  hiding things: a warning introduced earlier in this same release went unnoticed until the totals
  were compared by hand. Tests and benchmarks are deliberately not strict.

- **The gate ships as git hooks** (`.githooks/`, enabled with `git config core.hooksPath .githooks`).
  pre-commit builds and runs the suite; pre-push adds the NativeAOT smoke — publish and *execute*,
  because compiling only proves it links. Both were verified to fail on a broken tree, not just to
  pass on a clean one.

### Added — internal

- **`WorkerBuildBenchmark` — the pipeline is finally measurable.** Every existing benchmark timed
  `logger.LogInformation(...)`, which snapshots the scope and writes to the channel; the worker
  drains on another thread, so masking, matrix filtering, sanitization and the message re-render
  never entered a number — including under the `*ComparativeBenchmark*` filter CI runs on `main`.
  It also read backwards: a slower worker fills the channel sooner, `DropOldest` starts discarding,
  and the logger call gets *faster*, so a pipeline regression could show up as a benchmark win.
  The new benchmark times `Build()` over one event with no channel and no transports.

[1.4.0]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.4.0
[1.3.0]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.3.0
[1.2.0]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.2.0
[1.1.0]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.1.0

## [1.0.6] — 2026-08-08

Documentation only — **no API or behavior changes**. Ship the 1.0.5 fixes with a NuGet-safe README.

### Fixed

- **README no longer renders broken on NuGet.** A centered HTML header (`<p align="center">` + a
  `syntropysoft.com` logo `<img width>`) had crept back onto `develop` and shipped in 1.0.5 — NuGet
  blocks that image host and escapes `<img width>` to raw text (the exact breakage 1.0.3 removed the
  logo for). The header is now plain Markdown (heading + shields.io badges), rendering correctly on
  both NuGet and GitHub.

[1.0.6]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.6

## [1.0.5] — 2026-08-08

Phase 7 hardening: two security/correctness fixes (message masking + clean shutdown), durable-transport
observability, and masking performance. Backport from the SyntropyLog JS 1.4.0/1.4.1 family — all of it
landed after v1.0.4 was cut, so **v1.0.4 shipped without these fixes**.

### Fixed

- **PII leak inside the log message (7.5).** MEL pre-formats the message with RAW values, so
  `log.Info("Card charged {Amount} for {Email}", …)` emitted the cleartext email inside `message`
  right next to a masked `Email` field — it *looked* masked but wasn't. The worker now **re-renders
  the message from the masked values** whenever a state key has a masking rule (AOT-safe,
  culture-invariant token substitution: `{{ }}` escapes honored, unknown tokens verbatim,
  `null → "(null)"`). Entries with no maskable key keep MEL's formatting byte-for-byte. The .NET
  twin of JS 1.2.0's message-first routing fix.
- **Double-dispose crash on host shutdown (7.6).** `Sl4nTransportWorker` is registered as a singleton
  AND as its own `IHostedService` (two DI descriptors, one instance), so the provider disposed it
  twice and every clean host shutdown threw `ObjectDisposedException` on the CTS. `DisposeAsync` is
  now idempotent. Found by running the new AOT smoke.
- **Poison spool line wedged the durable drain (7.3).** A crash mid-append left a truncated JSON line
  that made `DurableFileTransport.Drain()` fail on every subsequent `Log()` (same parse error each
  time). Unparseable lines are now skipped and reported once per episode via `onCorruptLine`.

### Added

- **Durable-outage observability (7.2).** `DurableFileTransport` swallowed the inner transport failure
  invisibly. Optional constructor callbacks (default `null` = behavior identical): `onOutageStarted(ex)`
  once per outage transition, `onBacklogDrained(count)` on full drain.
- **AOT smoke in CI (7.4).** `ci.yml` now runs on `develop` and publishes `tests/sl4n.AotSmoke` with
  `PublishAot` on linux-x64, **executes the binary**, and asserts the emitted JSON (message included)
  is masked. Compiling proved it links; this proves it runs.

### Performance

- **Masking cost no longer scales with the number of custom rules.** Every key paid the full
  rule scan per log — cheap for the `[GeneratedRegex]` defaults (235 ns/op for a 3-field entry),
  but custom config rules are runtime-interpreted regexes and each one added linear cost
  (642 ns/op with 8 custom rules — the typical regulated-industry setup: cuit, dni, iban, …).
  The engine now caches the *decision* per key name (matched rule or "no rule"), never the
  value: **75 ns/op with defaults, 79 ns/op with defaults + 8 custom** — 3.1x and 8.1x.
  Safety properties: bounded at 4096 entries (hostile payloads generating unique key names
  cannot grow memory — past the cap, new keys still mask correctly, uncached); a
  `RegexMatchTimeoutException` during the scan is transient and is **never cached** (the
  fail-secure `[REDACTED]` behavior is unchanged); the rule set is immutable after
  construction, so the cache never needs invalidation. Masked output is byte-for-byte
  identical — 140 tests green. Family fix: found by the Java port's JMH suite
  (4,497→1,187 ns/op there), landed in SyntropyLog (JS, 442→183) and slpy (5,576→1,697)
  the same day.

[1.0.5]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.5

## [1.0.4] — 2026-07-09

Documentation only — **no API or behavior changes**.

### Changed

- README family line: sl4n is presented as the .NET member of the SyntropyLog family, sibling links
  now point at the published packages only (npm / PyPI — not the repos), and the Python member
  ([slpy](https://pypi.org/project/slpy-log/)) is referenced for the first time.

[1.0.4]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.4

## [1.0.3] — 2026-06-20

Documentation only — **no API or behavior changes**.

### Removed

- README logo. NuGet renders a markdown image at full resolution (oversized) and escapes an HTML
  `<img width="…">` to raw text, so there is no way to show it at a sensible size — the `sl4n` heading
  is enough. (Still fine on GitHub without it.)

[1.0.3]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.3

## [1.0.2] — 2026-06-20

Documentation only — **no API or behavior changes**.

### Fixed

- README logo is now sized (`<img width="150">`) instead of rendering at full resolution on NuGet —
  markdown image syntax can't constrain the size, so it shipped huge in 1.0.1.

[1.0.2]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.2

## [1.0.1] — 2026-06-20

Documentation and packaging only — **no API or behavior changes**. (NuGet packages are immutable, so
these README fixes ship as a patch rather than replacing 1.0.0.)

### Fixed

- README logo now renders on NuGet — uses the GitHub camo-proxied image URL; the raw
  `syntropysoft.com` URL is blocked by NuGet's image allowlist.
- Performance section reworked to be machine-independent: leads with allocations (identical across
  machines) and ratios, marks absolute nanoseconds as indicative (measured on x86/Windows), and notes
  that an Apple M2 posts materially lower absolute times.

[1.0.1]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.1

## [1.0.0] — 2026-06-20

First stable release. sl4n is the .NET counterpart of
[SyntropyLog](https://github.com/Syntropysoft/SyntropyLog) (Node.js / TypeScript) — a declarative log
pipeline on top of `Microsoft.Extensions.Logging`, NativeAOT-compatible. Supersedes `1.0.0-beta.1`.

### Added

- **Logging Matrix** — per-level whitelist of context fields (`Sl4nConfig.LoggingMatrix`) with a
  typed, LogLevel-keyed `MatrixBuilder`. A field not whitelisted for a level never reaches a transport.
- **Masking** — PII redaction **by field name**, before any transport:
  - default rules (email, password, token, credit card, ssn, phone);
  - custom rules via configuration (`MaskingConfig.Rules`) appended on top of the defaults;
  - `MaskKeys` sensitive-key aliases (Sonar-safe, no string literals);
  - a non-string value under a sensitive key is redacted whole to `[REDACTED]`;
  - never-throw pipeline with `OnMaskingError` and a `RegexTimeoutMs` ReDoS guard.
- **Context propagation** — conceptual↔wire header translation via `AsyncLocal` (`Sl4nContext`),
  inbound/outbound maps, UUID auto-generation, and response-header echo.
- **ASP.NET Core** (`sl4n.AspNetCore`) — `app.UseSl4n()` extracts inbound context and opens the
  propagation + MEL log scopes per request; `Sl4nDelegatingHandler` injects outbound wire headers.
- **Retention policies** — `logger.BeginRetentionScope("SOX_AUDIT_TRAIL")` stamps
  `retention` / `retentionClass` / `retentionDays` on every log in scope (bypassing the matrix);
  policies declared in `Sl4nConfig.RetentionPolicies`.
- **Transports** — JSON `ConsoleTransport` (default) and human-readable `ClassicConsoleTransport`;
  log-time ISO-8601 timestamps; `UseClassicConsole` / `UseTransport` / `AddTransport` helpers.
- **DurableFileTransport** — a self-emptying disk **buffer** in front of an inner transport: the happy
  path never touches disk, only the undelivered backlog is spooled during an outage, the file is
  deleted on drain, and a leftover spool is recovered on restart. No rotation or cleanup to maintain.
- **Reliability & observability** — control-character/ANSI sanitization, per-transport failure
  isolation with `OnLogFailure`, and `Sl4nStats.Snapshot()` runtime counters (logs processed,
  transport failures, dropped entries, masking failures).
- **Testing** (`sl4n.Testing`) — `SpyTransport` captures emitted entries for assertions
  (`AtLevel`, `WithField`, `AnyMessageContains`); `UseSpyTransport` DI helper.
- **NativeAOT** — the whole pipeline is reflection-free (`[GeneratedRegex]`, `Utf8JsonWriter`,
  `Action<Sl4nConfig>` configuration path).

### Notes

- Masking matches **field names, never free text**, and does **not** deep-walk nested object graphs —
  a deliberate performance and .NET/AOT salvedad. Structure sensitive data as keyed fields; a nested
  object under a sensitive key is still redacted whole.

[1.0.0]: https://github.com/Syntropysoft/sl4n/releases/tag/v1.0.0
