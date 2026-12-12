# sl4n — Syntropy Log for .NET

**The declarative observability framework for .NET — built on Microsoft.Extensions.Logging.**
Correlation IDs, PII masking, per-level field control and retention — declared **once** and enforced on
every log, before it reaches any transport. Fail-safe by design (logging can never crash your app) and
NativeAOT-compatible.

[![NuGet](https://img.shields.io/nuget/v/sl4n.svg)](https://www.nuget.org/packages/sl4n) ![License: Apache 2.0](https://img.shields.io/badge/license-Apache%202.0-blue.svg) ![.NET 8+](https://img.shields.io/badge/.NET-8%2B-blue.svg) ![NativeAOT compatible](https://img.shields.io/badge/NativeAOT-compatible-brightgreen.svg)

> **sl4n is the .NET member of the SyntropyLog family** — the reference implementation is
> [SyntropyLog](https://www.npmjs.com/package/syntropylog) for Node.js / TypeScript, and the same model
> exists for Python as [slpy](https://pypi.org/project/slpy-log/). Same concepts everywhere — Logging
> Matrix, masking by field name, retention, durable delivery — adapted idiomatically to .NET: it rides on
> `Microsoft.Extensions.Logging` (you keep `ILogger<T>`) instead of a bespoke logger, is configured
> through DI (`AddSl4n`) instead of a global `init()`, and needs **no native addon** — .NET already
> compiles to native, so the whole pipeline is NativeAOT-safe.

---

## What's new in 1.5.0

A code review of the whole pipeline, sixteen fixes, and one new guard: **sl4n's own field names are
reserved, and the build tells you.** Earlier releases are in [CHANGELOG.md](./CHANGELOG.md).

**Before you upgrade** — what can change for you:

- **Your build can fail with `SL4N001`.** A template that uses `{level}`, `{message}`,
  `{timestamp}`, `{category}`, `{exception}` or a retention field name would have overwritten the
  framework's field; the analyzer, shipped in the `sl4n` package, now flags it. Rename the
  placeholder. [→](#reliability--observability)
- **`BeginScope` values are masked.** `BeginScope("Checkout for {Email}", email)` used to go out in
  clear; scope fields now follow the same masking rules as the call's own state. A sink registered
  under `Sl4nTransportKeys.Unmasked` still gets them as written.
- **Some configurations now stop the start**, naming the key: a masking rule with no pattern, a
  retention window that ends past 9999-12-31, and an outbound context map that sends two fields to
  the same header.
- **A scope opened with a template no longer adds `{OriginalFormat}`** to every line.
- **`NaN` and `±Infinity` are written as `"NaN"`, `"Infinity"`, `"-Infinity"`**; before, the whole
  line was lost.

**Fixed:**

- **Nothing logged at shutdown is lost in silence.** What is logged after the worker stops — the
  stop log of a hosted service, the last line after `RunAsync` — is written synchronously, masked;
  after dispose it is counted in `DroppedEntries`. And dispose no longer waits again for a sink the
  host already gave up on.
- **A 500 keeps its correlation header.** It is written when the response starts, so the exception
  handler's `Response.Clear()` no longer strips it.
- **The durable spool recovers even when the disk does not.** A spool that cannot be written no
  longer stops the sink from being retried.
- **A context value that is `null` no longer breaks the outgoing call**; the header is left out.
- **A regex timeout is evaluated and reported once per field**, not twice.
- **What you configure stays what you configured:** the masking engine and the retention registry
  keep their own copies, so changing the objects you passed in changes nothing.
- **Docs:** `Sl4nContext.Push` reaches outgoing calls, not log lines (open a `BeginScope` for that),
  and the `Sl4nDelegatingHandler` registration shown in its XML doc now works.

New API: `Sl4nReservedFields`, `Sl4nReservedFieldException`, `Sl4nStatsSnapshot.ReservedFieldDrops`.

---

## Quick start

```bash
dotnet add package sl4n
dotnet add package sl4n.AspNetCore
```

```csharp
// Program.cs — one line wires the whole pipeline into Microsoft.Extensions.Logging
builder.Services.AddSl4n(builder.Configuration.GetSection("sl4n"));
builder.Services.AddSl4nAspNetCore();
app.UseSl4n();
```

```csharp
// Any service — you keep using the standard ILogger<T>. Nothing bespoke.
public class PaymentService(ILogger<PaymentService> logger)
{
    public void Charge(decimal amount, string email) =>
        logger.LogInformation("Card charged {Amount} for {Email}", amount, email);
}
```

What lands on the console (structured JSON, one line):

```json
{"timestamp":"2026-06-20T13:11:48.0600000+00:00","level":"information","category":"PaymentService","message":"Card charged 299.9 for j***@example.com","correlationId":"req-001","Amount":299.9,"Email":"j***@example.com"}
```

`correlationId` was propagated automatically from the inbound HTTP header; `Email` was masked automatically — **by configuration, not magic**. Your business code is unchanged. From here you shape it: which fields each level emits, masking rules, where logs go, retention — each declared once. The sections below are how.

> **Masking is by field name.** A field whose *key* matches a rule is masked; free text you concatenate into the message is not. Pass sensitive data as **keyed structured fields** (`"… {Email}", email`) — not baked into the message string.

---

## What sl4n is

> **Not a logger — a log pipeline on top of MEL.** With Serilog, NLog, or raw `Microsoft.Extensions.Logging` you wire correlation IDs, PII redaction, and per-level field control yourself, in every service. sl4n does it for you: declare it **once** in `AddSl4n(...)`, and it runs on every `ILogger` call, in every async chain, across every service — before the entry reaches the **console, a database, an HTTP sink, or wherever your `ITransport` sends it.**

Every .NET team writes the same boilerplate: thread `correlationId` through every method signature, scrub `password`/`email` before logging, repeat the same `using (_logger.BeginScope(...))` on every controller action. sl4n solves that **declaratively** — you declare the rules once at startup and the framework enforces them on every log call.

It is scoped on purpose: sl4n owns the **log pipeline up to the moment of persistence** — matrix filtering, context propagation, masking, sanitization, serialization, retention metadata. **It does not manage any backend** (no Redis/HTTP/DB clients in the core — its only dependencies are `Microsoft.Extensions.*`). Where the entry goes is an `ITransport` you write.

Five pillars:

- **Logging Matrix** — a declarative whitelist of context fields per log level. If a field isn't in the matrix for that level, it never reaches a transport. Field control by config, not code review.
- **Masking** — PII redacted **by field name**, before any transport, in a never-throwing pipeline with a ReDoS guard. Non-strings under a sensitive key are redacted whole.
- **Retention-aware tagging** — `BeginRetentionScope("SOX_AUDIT_TRAIL")` stamps compliance metadata onto every log in scope so a downstream store routes it by policy.
- **Silent-observer safety** — sanitization, per-transport failure isolation, never-throw masking. Logging cannot crash your app; failures surface through hooks and `Sl4nStats` counters.
- **Durable buffer** — `DurableFileTransport` is a self-emptying disk spool that keeps audit entries safe across a backend outage — no rotation, no maintenance.

Built on `Microsoft.Extensions.Logging` (you keep `ILogger<T>`), DI-native, and **NativeAOT-compatible** (reflection-free pipeline).

---

## How it compares

Serilog and NLog are excellent logging frameworks. sl4n is a different layer — a **pipeline** that does *in the framework* what a logger leaves to you, running on top of MEL so you keep the standard `ILogger`:

| | Serilog / NLog / raw MEL | sl4n |
|---|---|---|
| **Category** | logger | log pipeline (matrix → masking → sanitization → serialization → routing) |
| **PII masking** | DIY (enrichers / destructuring policies) | built in, **by field name**, before any sink, never-throws |
| **Correlation IDs** | you thread them / manual scopes | automatic via `AsyncLocal` + drop-in middleware, declared once |
| **Per-level field control** | manual | declarative **Logging Matrix** |
| **Retention / audit tagging** | DIY | first-class `BeginRetentionScope` — travels with the entry |
| **If logging throws** | can bubble into your code | **silent observer** — logging never throws |
| **Durability across outages** | sink-specific | `DurableFileTransport` — self-emptying disk buffer |
| **NativeAOT** | varies | AOT-compatible — `[GeneratedRegex]`, `Utf8JsonWriter`, no reflection |

---

## The declarative shift

With Serilog/NLog/MEL you **write logging**. With sl4n you **declare observability**.

| Instead of… | You declare… | sl4n does automatically |
|---|---|---|
| Threading `correlationId` through every method | `app.UseSl4n()` | Extracts inbound headers, pushes context to every log in the request via `AsyncLocal` |
| Scrubbing sensitive fields before logging | `"masking": { "enableDefaultRules": true }` | Masks email, phone, card, ssn and redacts credentials (`RefreshToken`, `ClientSecret`, …) on every log |
| Repeating `BeginScope(new { correlationId })` everywhere | Configured once | Scope opened by the middleware — available to every `ILogger` in the call chain |
| Deciding which fields each level logs | `loggingMatrix` | Whitelists context fields per level; the rest never reach a transport |
| Building outbound headers per downstream target | `context.outbound` | `Sl4nDelegatingHandler` injects the right wire names per destination |
| Routing compliance logs manually | `BeginRetentionScope('SOX…')` | Stamps `retention`/`retentionClass`/`retentionDays` on every log in scope |

---

## A fuller example

The same start, now with a logging matrix (field control per level) and masking — all declarative:

```json
// appsettings.json
{
  "sl4n": {
    "masking": { "enableDefaultRules": true },
    "loggingMatrix": {
      "default":     ["correlationId"],
      "information": ["correlationId", "userId", "operation"],
      "error":       ["*"]
    },
    "context": {
      "source": "frontend",
      "autoGenerate": ["correlationId"],
      "inbound":  { "frontend": { "correlationId": "X-Correlation-ID", "traceId": "X-Trace-ID" } },
      "outbound": { "http":     { "correlationId": "X-Correlation-ID", "traceId": "X-Trace-ID" } }
    }
  }
}
```

```csharp
builder.Services.AddSl4n(builder.Configuration.GetSection("sl4n"));
builder.Services.AddSl4nAspNetCore();
app.UseSl4n();
// No transport configured ⇒ structured JSON to the console by default.
```

---

## Two pipelines, never mixed

```
HTTP request ──► Sl4nMiddleware
                   ├─► Sl4nContext.Push()   ──► propagation pipeline (AsyncLocal)
                   └─► logger.BeginScope() ──► log pipeline (MEL scope)
```

| Pipeline | Carrier | Responsibility |
|----------|---------|----------------|
| **Propagation** | `Sl4nContext` (`AsyncLocal`) | Translate wire names between services |
| **Log** | MEL scope (`BeginScope`) | Attach context fields, mask sensitive values |

`Sl4nLogger` has no knowledge of `Sl4nContext`. `Sl4nDelegatingHandler` has no knowledge of `ILogger`. The middleware is the only component that touches both — in two explicit, separate lines.

---

## Logging Matrix — the differentiator

A declarative contract for **context fields**: a per-level whitelist deciding which of the auto-propagating context values surface at each level. A field not whitelisted for a level never reaches a transport — reviewable as one config object instead of by grepping every log call.

> **Matrix governs context, not per-call metadata.** The fields you pass to `logger.LogInformation("… {Amount}", amount)` are always emitted (and masked) — if you don't want a field logged, don't pass it. The matrix exists for the auto-propagating *context* you can't trim at each call site.

```json
"loggingMatrix": {
  "default":     ["correlationId"],
  "information": ["correlationId", "userId", "operation"],
  "error":       ["*"]
}
```

```csharp
// AOT path — the typed builder keys off LogLevel, so a "not-a-level" typo is a compile error
cfg.LoggingMatrix = new MatrixBuilder()
    .Default("correlationId")
    .Level(LogLevel.Information, "correlationId", "userId", "operation")
    .All(LogLevel.Error)
    .Build();
```

| Key | Meaning |
|-----|---------|
| `default` | Applied to any level not listed explicitly |
| `Trace` … `Critical` | Per-level whitelist — MEL level names, case-insensitive |
| `["*"]` | Allow every context field at that level |

Always define `default`. When no matrix is configured, every context field passes through (backward compatible).

---

## Masking

Masking runs automatically on every entry before it reaches any transport, matched **by field name**.
Each built-in term matches **anywhere in the name**, case-insensitive — the same rules as
SyntropyLog — so `RefreshToken`, `refresh_token`, `AccessToken` and `ClientSecret` are covered, not
only `token`.

| Field key (examples) | Strategy | Result |
|---|---|---|
| `credit_card`, `CardNumber`, `payment_number` | Last four digits | `****-****-****-1234` |
| `ssn`, `SocialSecurityNumber` | Last four digits | `***-**-6789` |
| `email`, `user_email`, `EmailAddress`, exactly `mail` | Email — first char + domain | `j***@example.com` |
| `phone`, `PhoneNumber`, `mobile_number`, exactly `mobile` or `tel` | Last four digits | `+*******1234` |
| `password`, `pass`, `pwd`, `secret` — and `ClientSecret`, `user_password` | Redact | `[REDACTED]` |
| `token`, `key`, `jwt`, `bearer` — and `RefreshToken`, `access_token`, `api_key`, `privateKey` | Redact | `[REDACTED]` |
| `auth`, `Authorization`, `credential`, `ConnectionString`, `session_id` | Redact | `[REDACTED]` |

The strategies are SyntropyLog's presets, the same in every port of the family: *last four digits*
masks only the digits and keeps separators and letters, so a value with four digits or fewer comes
out as it is.

The first matching rule wins, in that order. Credentials come out as `[REDACTED]` whatever their
length: a credential's length already says what kind it is (a JWT, a provider's opaque token).
Matching inside the name over-masks on purpose — `Monkey` contains `key`, `author` contains `auth`,
`passport` contains `pass`, and they are masked too, as in SyntropyLog. `mail`, `mobile` and `tel`
are the exception: only the exact name, or `mailbox` and `hotel` would be masked.

Add your own rules — matched by field name and **evaluated before the defaults**, so a rule of yours
decides its field even when a default one also matches it. Reference `MaskKeys` instead of string
literals to keep patterns out of secret scanners (Sonar S2068):

```json
"masking": {
  "enableDefaultRules": true,
  "regexTimeoutMs": 100,
  "rules": [
    { "pattern": "^(cvv|cvc|securityCode)$", "strategy": "Redact" },
    { "pattern": "(?i)phone", "strategy": "FullMask" }
  ]
}
```

The second rule overrides the default for phones: `1155554444` comes out `**********` instead of
`******4444`. `FullMask` writes one asterisk per character; use `Redact` when the length itself
must not show.

`strategy` is **exactly one name**, in any case: `FullMask`, `Email`, `LastFour`, `Custom` or
`Redact`. Anything else stops the host at start with an error naming the key and what was written:
a number (`"4"`), a comma list (`"FullMask, Email"`), an array, or an environment variable laid
over the name (`sl4n__masking__rules__0__strategy__0`). .NET would turn each of those into some
other strategy without a word, so the rule would not do what it says. A rule with no `strategy`
uses `FullMask`. `Custom` needs a function, which configuration cannot carry: from configuration
it runs `FullMask` — to describe a mask of your own there, use a `spec` (below).

```csharp
cfg.Masking.Rules.Add(new MaskingRuleConfig
{
    Pattern  = MaskKeys.Pattern(MaskKeys.Token),   // ^(token|key|auth|jwt|bearer)$ — exact names
    Strategy = MaskingStrategy.Redact,
});
```

A rule can also describe its own mask, with no code: a `spec`, SyntropyLog's `MaskSpec` — the same
in every port of the family, pinned by a shared fixture.

```json
{ "pattern": "^cuit$", "spec": { "scope": "digits", "unmaskStart": 2, "unmaskEnd": 1 } }
```

`20-12345678-9` comes out `20-********-9`. The fields:

| Field | Does | Default |
|---|---|---|
| `redact` | the whole value becomes `[REDACTED]`; wins over the rest | `false` |
| `unmaskStart` / `unmaskEnd` | keep the first / last N — characters, or digits under `"scope": "digits"` | `0` |
| `scope` | `all` masks every character; `digits` only the digits 0–9 and keeps the rest | `all` |
| `keepAfter` | keep everything from this text on — `"@"` keeps an email's domain | none |
| `maskChar` | the mask character | `*` |
| `preserveLength` | one mask character per masked one; `false` caps the run at 8 | `true` |

A `spec` wins over the rule's `strategy`, a name inside it that is not one of these is ignored, and
`"spec": {}` masks every character — all as in SyntropyLog. It does what it declares, also when
that shows the whole value: `unmaskEnd: 4` leaves `"12"` as `12`. Its values are read as written,
like `strategy`: a `scope` other than one name (`"1"`, `"All, Digits"`), a negative count or an
empty `maskChar` stops the host at start, naming the key. In code: `new MaskingRule(regex, new MaskSpec { Scope = MaskScope.Digits, UnmaskEnd = 4 })`.

Guarantees:

- **Non-string under a sensitive key → `[REDACTED]`.** An object, array, or number under a sensitive-named field is redacted whole, never stringified — nested PII can't leak through.
- **Masking never throws.** A custom-mask exception or a regex timeout redacts that one field fail-secure and fires `OnMaskingError`; logging keeps working.
- **ReDoS guard.** Custom-rule regexes run under `regexTimeoutMs` (default 100 ms). The built-in defaults are linear, source-generated `[GeneratedRegex]`.

> **Scope — by field name, never free text.** A value is masked because its *key* matches a rule, not because the string *looks* sensitive. Masking does **not** deep-walk nested object graphs — that would move a mountain of data on every log and penalize latency. Structure sensitive data as keyed fields; a nested object under a sensitive key is still redacted whole. This mirrors SyntropyLog's by-key spirit, kept allocation-light and AOT-safe for .NET.

### One sink that needs the truth

Masking is right for consoles, APMs and dashboards, and wrong for exactly one sink: the audit
ledger, where `j***@example.com` proves nothing. Register that sink with **keyed DI** — the
mechanism .NET already gives you — and it receives the values as they arrived:

```csharp
services.AddSl4n(cfg => cfg.Masking.EnableDefaultRules = true);
services.AddKeyedSingleton<ITransport>(Sl4nTransportKeys.Unmasked, new AuditLedgerTransport());
```

Same log call, two sinks, two truths:

```jsonc
// console (masked, as always)
{"level":"information","message":"Charged 299.9 for j***@example.com","Email":"j***@example.com"}

// audit ledger (keyed Unmasked)
{"level":"information","message":"Charged 299.9 for john@example.com","Email":"john@example.com"}
```

- **It skips masking and nothing else.** The logging matrix still filters context fields and the
  sanitizer still strips control characters — the matrix decides what is *noise*, the sanitizer
  protects the sink's *integrity*; neither is about privacy.
- **The application declares it, never the transport.** The key lives on the registration, so a
  dependency cannot ship a sink that exempts itself.
- **Forget the key and the sink is masked** — the failure lands on the safe side.
- **No sl4n API to learn.** It is `AddKeyedSingleton`, with any lifetime or factory .NET supports.
  There is no name matching involved, so there is no typo that could silently mask the one sink
  that had to hold the evidence.

> Send the unmasked entry somewhere that deserves it. A file or a console under this key defeats
> the point of masking everywhere else.

---

## Context propagation

Conceptual field names (`correlationId`, `traceId`, `tenantId`) are internal keys. The name that travels **on the wire** is declared by you per source/target; the framework translates at the moment of sending. Application code only ever works with conceptual names.

```
inbound['frontend']   internal context    outbound['http']       outbound['kafka']
──────────────────    ────────────────    ─────────────────      ─────────────────
X-Correlation-ID  ->  correlationId   ->  X-Correlation-ID   /   correlationId
X-Trace-ID        ->  traceId         ->  X-Trace-ID         /   traceId
```

**Inbound** is handled by the ASP.NET Core middleware (`app.UseSl4n()`): it extracts the configured headers for `context.source`, auto-generates any field listed in `context.autoGenerate` (UUID), opens the propagation + log scopes for the request, and echoes response headers when `context.responseTarget` is set — written when the response starts, so a 500 rewritten by the exception handler still carries them. Register `app.UseSl4n()` before `UseExceptionHandler`: outside its scope, the exception handler's error log has no context. An inbound value longer than `context.maxInboundLength` (default 128 characters; a UUID is 36) is discarded, not cut — a cut id would no longer match the caller's — and generated anew if the field is in `autoGenerate`. Without the cap, one header per request would let a caller inflate every line of your logs.

**Outbound** — inject the wire headers on an outgoing `HttpClient` via `Sl4nDelegatingHandler`:

```csharp
builder.Services.AddHttpClient("downstream")
    .AddHttpMessageHandler(sp =>
        new Sl4nDelegatingHandler(sp.GetRequiredService<IOptions<Sl4nConfig>>(), target: "http"));
```

**Manual context** — push fields outside a request (background jobs, workers):

```csharp
using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"), ("userId", "usr-42"));
Sl4nContext.Set("step", "payment");
```

That reaches outgoing calls only. For the log lines too, open a scope with the same fields — the
two pipelines are kept apart on purpose:

```csharp
using IDisposable? logScope = logger.BeginScope(new Dictionary<string, object?> { ["correlationId"] = "req-001" });
```

---

## Retention policies

Declare named retention policies (compliance metadata), then tag the logs that must obey them — the .NET analog of SyntropyLog's `withRetention('SOX_AUDIT_TRAIL')`. The emitted entry carries `retention` / `retentionClass` / `retentionDays` so a downstream store applies the right retention.

```json
"retentionPolicies": {
  "SOX_AUDIT_TRAIL": { "years": 7,   "class": "SOX" },
  "GDPR_STANDARD":   { "months": 12, "class": "GDPR" },
  "OPS_SHORT":       { "days": 30,   "class": "ops" }
}
```

```csharp
using (logger.BeginRetentionScope("SOX_AUDIT_TRAIL"))
{
    logger.LogInformation("Payment approved {Amount}", amount);
    // → { …, "retention": "SOX_AUDIT_TRAIL", "retentionClass": "SOX",
    //        "retentionDays": 0, "retentionUntil": "2033-08-23" }
}
```

The tag rides a MEL scope, so every log in the call chain inherits it. Retention metadata
**bypasses the logging matrix** — it's a structural compliance stamp, not user context.

### `retentionUntil` — the window, materialised

`retentionUntil` is the date the window ends, computed **when the entry is written** and anchored to
that entry's own timestamp. That makes a purge an indexable range scan:

```sql
DELETE FROM audit_log WHERE retention_until < CURRENT_DATE;
```

The sweeper needs to know nothing about policies, and records written under an older revision of a
policy keep the window that was in force when they were written — revise the policy from 7 years to
5 and yesterday's records are unaffected, because their date was already decided.

### Pick the unit the window is actually expressed in

Declare **exactly one** of `days`, `months`, `years`. Declaring two throws
`Sl4nConfigurationException` at startup: an ambiguous compliance window has no safe default, and
failing to boot is better than sweeping records on a date nobody chose.

Prefer the calendar unit when the window is a calendar period. `days` is exact but drifts:

| declared | from 2026-08-23 | |
|---|---|---|
| `"days": 2555` | 2033-08-21 | 7 × 365 — misses two leap days |
| `"years": 7` | 2033-08-23 | seven actual years |

And the arithmetic rounds **long, on purpose**. .NET's `AddMonths`/`AddYears` clamp to the last day
of a short target month — 31-Jan + 1 month gives 28-Feb — which ends the window up to three days
early. sl4n rolls forward instead (31-Jan + 1 month → 3-Mar). Keeping a record slightly too long is
a housekeeping matter; deleting it early is the finding an auditor writes up.

A policy that declares no unit still stamps `retention` and `retentionClass`, and simply omits
`retentionUntil` — as does an entry with no timestamp to anchor to. The field is left out rather
than guessed.

### Resolving a policy outside the logger

Your domain write path probably stores the retention class in its own column, and it should not have
to go through a logger to ask what that class means. `RetentionRegistry` is a registered service —
inject it:

```csharp
public sealed class InvoiceRepository(RetentionRegistry retention)
{
    public async Task SaveAsync(Invoice invoice)
    {
        DateOnly? until = retention.Until("SOX_AUDIT_TRAIL", DateTimeOffset.UtcNow);
        await _db.InsertAsync(invoice, retentionUntil: until);
    }
}
```

Same registry, same arithmetic, same answer the log line carries — so the record's own column and
its audit trail cannot disagree about when it expires.

| member | |
|---|---|
| `Resolve(name)` | the policy, or throws `RetentionPolicyNotFoundException` listing what *is* registered |
| `TryResolve(name, out policy)` | for callers where a miss is a branch, not a bug |
| `Until(name, at)` | the end of the window, as a `DateOnly?` |
| `Policies` | the whole frozen registry |

`Resolve` throws rather than returning null on purpose. The caller is deciding how long to keep a
record; a null there persists it with **no retention at all** — a gap found at audit time instead of
at deploy time. The registry is immutable once built: it copies what you hand it, so neither a
downcast nor an edit to your original dictionary can redefine a window for records already written.

---

## Transports

Default output is structured JSON (no transport needed). Every entry carries an ISO-8601 `timestamp` captured **at log time** (not at async-worker time). Transports run on a background `Channel` worker, so logging never blocks the request.

| Transport | Output | Use case |
|---|---|---|
| *(default)* `ConsoleTransport` | Structured JSON, one line | Production, log aggregators |
| `ClassicConsoleTransport` | `ts [INF] category: message key=value` | Local development |
| `DurableFileTransport` | Wraps any inner transport, **buffered** | Surviving backend outages |
| `SpyTransport` (`sl4n.Testing`) | In-memory capture | Tests |

```csharp
builder.Services.AddSl4n(/* … */);
builder.Services.UseClassicConsole();          // swap JSON console for the human-readable one
// or: services.UseTransport(myTransport);     // replace all transports with your own ITransport
```

Any `ITransport` you write receives the already-masked, matrix-filtered, sanitized entry — the Universal Adapter role: connect it to a DB, HTTP API, or queue.

### Durable buffering

Wrap any transport in a `DurableFileTransport` to survive backend outages. It's a **buffer, not an archive**: in the happy path entries go straight to the inner transport and disk is untouched. When the inner transport throws, entries spool to a file and retry on later logs and on restart; once the backlog drains, the file is **deleted**. The spool only ever holds the undelivered backlog — no rotation, no rename, no cleanup to maintain.

```csharp
ITransport sink = new MyHttpTransport(/* … */);        // your real sink; may fail transiently
services.UseTransport(new DurableFileTransport(sink, "buffer/spool.jsonl"));
```

A crash mid-outage is recovered on the next startup: the leftover spool is replayed when a fresh `DurableFileTransport` is constructed. Cost is O(1) per log while the sink is down, O(n) once on recovery.

---

## Reliability & observability

Three safety properties hold on every log:

- **Sanitization.** Control characters and ANSI escape sequences are stripped from the message and field values before any transport sees them — a value can't inject a fake log line. (The exception blob is left intact so stack-trace newlines survive.)
- **Transport isolation.** If one transport throws, the others still receive the entry and the worker keeps running. The failure is counted and surfaced via `OnLogFailure`.
- **No entry kills the worker.** The structured state is copied on the logging thread, while the data it reads is still alive — ASP.NET's "Request finished" state reads the request's `HttpContext`, which is recycled the moment the request ends. An entry that still fails to build is skipped, counted in `FailedEntries` and reported through `OnLogFailure`; the next one goes out.
- **Masking never throws.** A custom-mask error or a regex timeout redacts that field fail-secure and fires `OnMaskingError`.
- **The framework's fields are reserved.** sl4n writes `timestamp`, `level`, `category`, `message`, `exception` and the retention fields (`retention`, `retentionClass`, `retentionDays`, `retentionUntil`) itself (`Sl4nReservedFields.Names`). A placeholder or scope key with one of those names cannot overlap them: `LogInformation("charged {level}", "gold")` would otherwise turn an Information entry into a `gold` one. The build tells you first — the **SL4N001** analyzer ships in the `sl4n` package and fails the build on a constant template that uses one, in `Log*`, `BeginScope`, `LoggerMessage.Define*` and `[LoggerMessage]`. What the analyzer cannot see (a template built at run time, a `BeginScope` dictionary) is caught as the log is made: the framework's value wins, the user's is dropped, counted in `ReservedFieldDrops`, and reported once per name through `OnLogFailure` as a `Sl4nReservedFieldException`. Names are compared exactly: `Level` is yours. A template scope (`BeginScope("Order {OrderId}", 42)`) no longer adds MEL's `{OriginalFormat}` to every line.

Runtime counters are exposed via `Sl4nStats` — the `getStats()` equivalent — resolvable from DI:

```csharp
Sl4nStatsSnapshot s = provider.GetRequiredService<Sl4nStats>().Snapshot();
// s.LogsProcessed · s.TransportFailures · s.MaskingFailures
// s.ChannelDrops  — the bounded channel (4096) discarded the oldest entries: the worker fell behind
// s.FailedEntries — an entry failed while read or built (also reported through OnLogFailure)
// s.ReservedFieldDrops — a field logged under a name sl4n writes itself was dropped (see above)

services.AddSl4n(cfg =>
{
    cfg.OnLogFailure           = (ex, transport) => Console.Error.WriteLine($"{transport}: {ex.Message}");
    cfg.Masking.OnMaskingError = (ex, field)     => Console.Error.WriteLine($"mask {field}: {ex.Message}");
});
```

---

## Testing

`sl4n.Testing` ships a `SpyTransport` that captures emitted entries — so you assert on exactly what would have shipped: levels, messages, context fields, and **masked** values.

```csharp
var spy = new SpyTransport();
var services = new ServiceCollection();
services.AddSl4n(cfg => cfg.Masking.EnableDefaultRules = true);
services.UseSpyTransport(spy);           // capture entries instead of writing to the console

// … exercise the code under test, then assert on what was emitted:
spy.Entries[0]["Email"].Should().Be("j***@example.com");   // masking really ran
spy.AtLevel("error").Should().BeEmpty();
spy.AnyMessageContains("information", "Order created").Should().BeTrue();
```

`SpyTransport` surface: `Entries`, `Count`, `Clear()`, `AtLevel(level)`, `WithField(key, value)`, `AnyMessageContains(level, substring)`.

---

## AOT compatibility

sl4n is `IsAotCompatible=true`. Every code path is reflection-free:

- `[GeneratedRegex]` — compile-time regex for the default rules
- `Utf8JsonWriter` / `JsonDocument` — no `JsonSerializer` reflection
- Source-generated configuration binding — `AddSl4n(IConfiguration)` binds `Sl4nConfig` with no
  reflection (up to 1.3.0 it carried `[RequiresUnreferencedCode]`)

```csharp
// Both overloads are AOT-safe
services.AddSl4n(configuration.GetSection("sl4n"));
services.AddSl4n(cfg =>
{
    cfg.Masking.EnableDefaultRules = true;
    cfg.Context.Source = "frontend";
});
```

`OnLogFailure` and `OnMaskingError` are delegates and cannot come from configuration: set them with
`services.Configure<Sl4nConfig>(…)`. A configuration that would not bind as written fails at host
start: a value that does not convert — including one inside a masking rule or a retention policy —
with `InvalidOperationException`; and with `OptionsValidationException` a `loggingMatrix` level that
is not an array (`"error": "*"`), a masking `strategy` that is not exactly one name, or a `spec`
that would not run as written (see *Masking*). Write levels as arrays: `"error": ["*"]`.

---

## Performance

**Every comparison here holds for the run it comes from — not across machines or runtimes.**
Nanoseconds move with the CPU, and allocations move with the .NET version: the same libraries
allocate differently on .NET 8 and .NET 11. One `LogInformation` call, active scope
(`correlationId` + `traceId`), masked `Email` field (`ComparativeBenchmark`).

**sl4n 1.1.0, x86/Windows, .NET 8:**

| Method | Allocated | Mean (x86/Win — indicative) | Ratio |
|--------|----------:|----------------------------:|------:|
| MEL no-op (NullLogger) | 72 B | 39 ns | 1.00 |
| NLog (scope, NullTarget, via MEL) | 496 B | 328 ns | 8.3 |
| MEL working (scope + dict, no masking) | 792 B | 335 ns | 8.5 |
| **sl4n (scope + masking, null transport)** | **494 B** | **490 ns** | **12.4** |
| Serilog (scope, no sinks, via MEL) | 712 B | 1,434 ns | 36.4 |

**sl4n 1.4.0 (and 1.3.0 for reference), Apple M2, .NET 11** — both measured in the same session:

| Method | Allocated | Mean | Ratio |
|--------|----------:|-----:|------:|
| MEL no-op (NullLogger) | 72 B | 26 ns | 1.00 |
| MEL working (scope + dict, no masking) | 688 B | 158 ns | 6.1 |
| NLog (scope, NullTarget, via MEL) | 504 B | 180 ns | 6.9 |
| Serilog (scope, no sinks, via MEL) | 608 B | 244 ns | 9.4 |
| **sl4n 1.4.0 (scope + masking, null transport)** | **714 B** | **286 ns** | **11.0** |
| sl4n 1.3.0, same session | 785 B | 296 ns | 12.2 |

- **On x86/.NET 8 (1.1.0):** sl4n allocated less than a plain MEL scope, about the same as NLog and
  ~30% below Serilog, and ran ~3× faster than Serilog — *while doing PII masking that none of them do*.
- **On Apple M2/.NET 11 the picture is different:** Serilog is faster than sl4n there and allocates
  less. Since 1.2.0 the logging thread copies the log state — the price of the worker never reading
  a request that is already over (see *Reliability & observability*). 1.4.0 gives part of it back:
  a masked value is built in one string of its exact length (`MaskSpec`), 71 B less per call than
  1.3.0, with the time within noise.
- Slower in raw ns than a no-masking MEL/NLog on both machines. Either way it's the
  **asynchronous handoff**, not masking: `LogInformation` only snapshots scope + enqueues; masking,
  matrix filtering and sanitization run on a background worker, off the request's hot path. The number
  is caller-observed latency, *not* the cost of masking.

> Under this tight loop the `sl4n` row is bimodal (in the x86/.NET 8 run, fastest ~330 ns, on par
> with NLog): firing logs back-to-back saturates the async channel, so queued entries survive to
> Gen1 and add GC jitter. Real apps log sparsely — the channel drains between calls and this doesn't appear.

> Same machine and session, 1.3.0 → 1.4.0: `Sl4nLoggerBenchmark` (masking on, no scope) 720 B /
> 258 ns → 673 B / 240 ns; `WorkerBuildBenchmark` (the worker's `Build()`, 3 fields, masking on)
> 824 B → 712 B per entry, 336 → 351 ns (within noise: other rows of the same run went down). The
> x86/Windows table has not been re-measured since 1.1.0.

---

## What sl4n is not

It is a structured-logging and context-propagation framework. It is **not** a log aggregation backend (use Elasticsearch / Loki / CloudWatch), a distributed-tracing system (use OpenTelemetry), or a metrics collector (use Prometheus / Datadog). It is the component that makes every log line **correct, consistent, and safe before it reaches any of those systems**.

---

## Security

- **No network I/O at runtime.** sl4n contacts no external URLs; the only output is what your transports produce.
- **No extra runtime dependencies.** The core depends only on `Microsoft.Extensions.*` — already present in any ASP.NET Core app.
- **Hardened pipeline.** Masking never throws, custom regexes run under a ReDoS timeout, control characters are sanitized out, and a failing transport is isolated from the rest.

---

## What's in the box

| Feature | One-liner | API |
|---|---|---|
| **Logging Matrix** | Per-level whitelist of context fields; typed `MatrixBuilder` | `Sl4nConfig.LoggingMatrix` |
| **Masking** | Redact PII by field name before any transport; custom rules, ReDoS guard, never-throws | `MaskingConfig`, `MaskKeys`, `MaskingStrategy` |
| **Context propagation** | Conceptual↔wire header translation via `AsyncLocal` | `Sl4nContext`, `ContextConfig` |
| **ASP.NET Core middleware** | Extract inbound context + open MEL scope per request | `sl4n.AspNetCore`, `app.UseSl4n()` |
| **Outbound propagation** | Inject wire headers on outgoing `HttpClient` calls | `Sl4nDelegatingHandler` |
| **Retention** | Compliance tags plus a materialised `retentionUntil`, bypassing the matrix | `Sl4nRetention.BeginRetentionScope`, `RetentionPolicy` |
| **Retention off the log path** | Same window, resolved from your own write path | `RetentionRegistry.Resolve` / `.Until` / `.Policies` |
| **Unmasked audit sink** | One sink receives values before masking, declared with keyed DI | `Sl4nTransportKeys.Unmasked` |
| **Transports** | JSON + classic console; write your own `ITransport` | `ConsoleTransport`, `ClassicConsoleTransport` |
| **Durable buffer** | Self-emptying disk spool that survives outages | `DurableFileTransport` |
| **Silent-observer safety** | Sanitization + transport isolation + never-throw masking | (pipeline) |
| **Self-observability** | Runtime counters — logs, transport/masking failures, drops | `Sl4nStats.Snapshot()` |
| **Testing toolkit** | Capture emitted entries and assert on them | `sl4n.Testing`, `SpyTransport` |
| **NativeAOT** | Reflection-free pipeline (`GeneratedRegex`, `Utf8JsonWriter`) | `IsAotCompatible=true` |

---

## Running the tests & benchmarks

```bash
dotnet test tests/sl4n.Tests/sl4n.Tests.csproj
dotnet run --project benchmarks/sl4n.Benchmarks --configuration Release -- --filter '*WorkerBuildBenchmark*'
```

`WorkerBuildBenchmark` is the one that times the pipeline itself. `ComparativeBenchmark` and
`Sl4nLoggerBenchmark` time `ILogger.Log`, which only writes to the channel — the worker drains on
another thread, so nothing downstream of it shows up there.

### Hooks

The repo ships its gate as git hooks. One command per clone:

```bash
git config core.hooksPath .githooks
```

Both hooks first refuse to run on `main`: it is the published branch and only moves through a
merged PR. `git checkout main` for a tag leaves you sitting there, which is exactly how an
accidental commit happens. Override for a genuine hotfix with `SL4N_ALLOW_MAIN=1`.

**pre-commit** builds and runs the suite (~15 s). **pre-push** adds the NativeAOT smoke: it
publishes a real consumer app and *executes* the binary (~10 s more). Compiling proves it links;
running proves masking, keyed DI and the whole pipeline work with no JIT and no reflection.

The three published projects build with `TreatWarningsAsErrors`. A missing XML doc on a public
member, or an AOT/trim warning, fails the build rather than joining a pile nobody reads. Tests and
benchmarks are deliberately not strict.

---

## License

Apache-2.0 — see [LICENSE](./LICENSE).
