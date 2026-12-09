# Release notes — audit remediation (2026-10-25)

Draft for the release that ships branch `fix/audit-remediation`. Every API line below was produced by
`scripts/api-surface diff` against `api/*.public.txt`; every behaviour claim is backed by a test named in the plan ledgers
under `.superpowers/sdd/`. **The API baselines in `api/` have deliberately not been refreshed** — refresh them once, at
release, together with the version bump below.

## Version

`x` bump (not `y`): the public surface changed in four packages, one change is source-breaking, and the JSON-RPC wire
format changed. Numbering follows the existing scheme; the point is that a `y` bump would be a lie about all three.

## Added after the audit remediation (2026-10-27): the UI-event cursor

`PicoNode.Web.UiEvent` gained `long Epoch` and `long Seq` (both `0 = not provided`), and `UiEventHub` gained a
`Publish(UiEvent)` overload. Requested by the PicoAgent team so the `/events/ui` SSE channel can stamp
`id: {Epoch}:{Seq}` from the **publisher's** cursor instead of from a write-side frame counter.

- The hub mints the pair under the same lock it delivers under, so a subscriber's seq is monotonic **across
  connections**, and a gap (an event dropped by the bounded channel) stays visible as a gap.
- Both halves belong to the **hub**: `Epoch` is derived from the process start instant plus a per-instance ordinal, and
  `Seq` is that hub's counter from 1. Sharing one half but not the other would make a restart indistinguishable from a
  rewind (shared epoch, per-hub counters) or invent gaps that never happened (shared counter, interleaved hubs).
- A caller that supplies **both** halves keeps them and does not consume the hub's counter; supplying **one** half gets
  both minted, because completing it would fabricate a position that never existed. A blank event name publishes nothing
  and consumes no seq.
- Purely additive: `new UiEvent("name", "payload")` still compiles, and a consumer that ignores the two members reads the
  same `Name`/`Payload` as before. **`UiEvent` is a record**, so its equality now includes the cursor — compare
  `Name`/`Payload` for content.

## After v2026.6.0 (unreleased): the wire codec speaks PicoJetson, not System.Text.Json

`PicoJetson` is PicoSerDe's JSON format, and the stack rule is that System.Text.Json is replaced by
`picohex-picoserde`. Two files still used STJ (`JsonRpcWire`, `StreamCorrelation`); they now use
`JsonWriter` / `JsonReader` / `PicoDocument`, so `src/` contains no `System.Text.Json` at all.

- **The bytes did not move.** The golden snapshot `wire-v1.ndjson` is unchanged (sha256
  `4e60e344…`, the same hash `release.ps1` printed for v2026.6.0). 4091 frames encoded byte-for-byte
  equal to the previous implementation during the migration.
- **Reading is stricter in one place:** an *escaped* lone surrogate (the JSON escape for U+D800) in an
  inbound frame is now **rejected** with `FormatException: malformed JSON frame: Lone high surrogate
  U+D800`. System.Text.Json accepted it. Emitting is unchanged (a lone surrogate in caller text is
  still substituted with U+FFFD before it reaches the codec). Both directions are pinned by
  `WireConformanceTests`.
- `JsonWriter` is a `ref struct`: internal helpers take `ref JsonWriter` (a by-value copy silently
  loses its bytes), and `Encode` uses `try/finally { writer.Dispose(); }` rather than `using`, because
  a `using` variable cannot be passed by `ref` (CS1657).
- **No public API change** (`scripts/api-surface diff`: added=0 removed=0). Consumers that build
  `PicoJetson.JsonOptions` themselves must note that 2026.13 moved the ignore enum:
  `PicoJetson.JsonIgnoreCondition` is gone, `PicoSerDe.Core.PicoIgnoreCondition` replaces it.

## BREAKING (unreleased): net10.0 dropped, every package is net11.0 only

The repository moved from `net10.0;net11.0` to **`net11.0` alone** (28 csproj). This is an
**x-bump class** change even though `api/*.public.txt` shows nothing:

- **A consumer restoring a package on net10.0 now gets an incompatibility from `dotnet`**, not a
  warning from us. `TargetFramework` is not part of the assembly surface `api-surface` compares, so
  the version rule reported `API changed : false` for a change that removes a supported framework.
- Pin the previous release if you must stay on net10.0, or target net11.0.
- The generator packages (`Controllers.Gen`, `PicoWeb.Gen`) stay `netstandard2.0` — analysis-time
  assemblies, not runtime ones.

`scripts/release.ps1` now measures this: `-DryRun` prints `tfms` (what is packed today) and
`tfms changed` (compared against the `lib/<tfm>/` folders inside the packages the last tag
published on nuget.org, three states like the wire check, WARN-only). A commit that adds or drops a
framework carries a **`tfms-change:`** line, in the same spirit as `wire-change:`.

## Breaking changes

| Change | Impact | Where |
|---|---|---|
| `ISessionStore.RegenerateAsync(string oldId, CancellationToken)` added as **abstract** | **Source-breaking for anyone implementing `ISessionStore`** — the type gains a required member. `InMemorySessionStore` implements it. | `PicoNode.Web.Session.Abs` |
| `JsonRpcChannel.Stderr` added as **`required`** | **Source-breaking for external code that constructs `JsonRpcChannel`** — the initializer must now be supplied. | `PicoJsonRpc` |
| `InMemoryRateLimitStore(in RateLimitBudget, TimeSpan?)` **replaced** by `(in RateLimitBudget, TimeSpan?, int maxBuckets = 100000)` | Binary-breaking; source-compatible unless the ctor is referenced by method group or reflection. | `PicoNode.Web` |
| JSON-RPC wire format is now standard 2.0 | **Wire-breaking for peers.** See below. | `PicoJsonRpc` |

## JSON-RPC wire format (the only change that moves bytes)

A peer now sees JSON-RPC 2.0 objects instead of a serializer's dump of a C# class:

```
{"jsonrpc":"2.0","id":"req-1","method":"stream","params":{"messages":[]}}
{"jsonrpc":"2.0","method":"chunk","params":{"text":"a"}}            // notification: no "id" member at all
{"jsonrpc":"2.0","id":"req-2","result":{"ok":true}}                 // exactly one of result/error
```

- `params`/`result`/`error.data` are **inlined as JSON values** instead of string-embedded JSON.
- A response carries **exactly one** of `result`/`error` (the old shape emitted both, one of them `null`).
- The nested error is camelCase (`code`/`message`/`data`).
- An inbound numeric `id` is echoed back **as a number**.
- A batch line (`[`) is answered with `-32600` and the channel stays usable.
- Every emitted frame is **exactly one line**: a pretty-printed payload is normalised, because a frame carrying a newline
  would corrupt NDJSON framing (this was a real defect found in review and is pinned by a golden snapshot).

**Consumers must move in lockstep.** `PicoAgent.Binding` (same family) must ship the matching change: it now has to send
`params._streamId` for multi-stream routing, and the old string-embedded payload shape fails at deserialisation rather than
mis-parsing. The repository pins the new shape in `tests/PicoJsonRpc.Tests/Fixtures/wire-v1.ndjson`; a future shape change
must update that file in the same commit as the encoder, and `release.ps1 -DryRun` prints the wire hash and whether it
changed since the last tag.

## Behaviour changes (no API change, but observable)

- **`RemoteCloseToken` now fires on every close** (not only peer-initiated) and stays readable afterwards.
- **A naked RST no longer closes silently**: it surfaces as `RemoteClosed` + `ReceiveFailed`, so `OnFault` fires per RST.
- **`AcceptFaultBackoff = 0` now means 1 ms**, not "retry immediately" (which spun the accept loop).
- **`MaxTotalSizeBytes` now counts header bytes**, not just body bytes.
- **`StopAsync` is idempotent**, and it drains before releasing members; UDP handlers have their own lifetime, so a stop can
  drain them. A drain that gives up after 2 s is **reported if a fault sink is wired** (`Options.Logger`/`OnFault`) and is
  silent otherwise — this is now what the docs say, instead of the stronger claim they used to make.
- **`StopAsync` on a node whose drain times out no longer leaks the internal timeout to the caller.**
- **WebSocket protocol errors now send the RFC 6455 close code** (`1002` protocol error, `1007` invalid UTF-8, `1009` too
  big). Previously every protocol-error path sent a **code-less** close frame.
- **WebSocket masking is enforced**: an unmasked client frame is rejected with `1002` (the server previously accepted it).
- **Multipart**: parts are bounded (`MaxPartCount`, `MaxHeaderBytesPerPart`), an empty part can no longer swallow the next
  one, and `SafeFileName` is exposed.
- **Rate limiting**: buckets are bounded (`MaxBuckets`), eviction no longer refills a bucket's budget, and
  `RateLimitKeys.UntrustedHeader` exists for keys that must not trust the header ordering.
- **Sessions**: the store is bounded (`MaxSessions`, `MaxBytesPerSession`), idle expiry is enforced on load, and rotation
  failures surface instead of being swallowed. `SessionMiddleware.Create` overloads now accept a logger.
- **Caching**: `CacheMiddleware` will not advertise public caching for identity-carrying requests (`IdentityHeaders`,
  `ShouldCache`), and `AuthOptions.RequireIdentity` sends `WWW-Authenticate` on the 401.
- **CORS**: wildcard origin + credentials is now a startup error rather than a silent misconfiguration.
- **HTTP/2**: closed-stream table is bounded, padded DATA is charged to flow control, a stale deferred header-table resize
  can no longer be re-applied, header blocks are written in one send (nothing can interleave), and HPACK integers/header
  lists are validated rather than overflowing.
- **`Http2Frame.Payload` lifetime is now the caller's**: it is a view valid until the caller's `AdvanceTo`, or a pooled
  buffer owned by the frame and returned through the internal `ReturnPayload`. Split payloads (>4 KB frames) still take
  the old pooled copy. Anyone storing `Payload` beyond its sequence must copy.
- **Controller generator**: a `generic` controller is now a **`PCW002` error** (it used to emit code that did not compile);
  `PCW001`/`PCW003` are warnings with real source locations; `[Route("api/x")]` without a leading slash no longer throws at
  startup; stub type names are namespace-qualified. **A generic controller now fails an upgrading build** — this is
  deliberate (silently dropping endpoints is worse), and it is the one change most likely to surprise a consumer.
- **AOT**: `PicoNode.Abs` and `PicoNode.Web.Session.Abs` are now `IsAotCompatible`/`IsTrimmable`, and the AOT gate
  publishes and runs generated controller code.

## Performance (measured, not estimated)

| Change | Before → after |
|---|---|
| HTTP/1 request header parsing | **1688 → 864 B/request (−49 %)** |
| HTTP/2 frame payload | header block **424 → 0 B/frame** |
| SSE event write | **≈624 → 0 B/event**, 6 → 0 objects |
| Controller generator | now genuinely incremental (step reasons `Cached`/`Unchanged`), output byte-identical |

## Test-infrastructure changes a contributor will notice

- `PicoJsonRpc.Tests` needs **node** (CI now installs it); without node, 21 tests **skip loudly** and name themselves.
- A **missing fixture now fails** instead of skipping — "no node on this machine" and "the fixture was not copied" are
  different failures on purpose.
- Perf floors are **scaled by a measured machine calibration**, so a busy CI box no longer reads as a slow product. The
  floor is a bound relative to machine capability, not an absolute throughput claim.
- Docs are guarded by measurement, not a ban-word list: test counts, block coverage and claims are checked against the
  tree.

## Security

**Rotate the key that `e2cb3fe6` removed.** The one-shot script is gone from the tree, but the value is still reachable in
Git history; removing it from the working tree is not the same as revoking it.

## Known limitations left open (tracked, not fixed)

- A UDP datagram still in the socket buffer at stop time is abandoned (only *queued* datagrams drain).
- `Http2Frame` split payloads (> 4 KB frames) still take the old pooled copy — removing it needs a public type change.
- The JSON-RPC client attaches the stderr tail only on the EOF path; a write to an already-dead child surfaces a bare
  `IOException` with no tail (untested, not proven absent).
- `IsComplexType` treats `List<T>`/`T[]`/`Nullable<T>` as complex, so collections resolve through DI rather than body
  binding (compiles; semantically suspect — needs its own audit id), and a generic **action method** still emits `CS0411`.
- `PCW003` over-promises when user code serialises the type elsewhere; `PCW001` has no "controller-shaped" heuristic yet.
- The wire version guard forces a file edit and a visible diff; it does **not** force a version bump. That last mile is a
  human-checked discipline, stated in `AGENTS.md`.
