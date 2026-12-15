# Release notes — the removable allocations, and two dependency bands (2026-12-14)

Shipped as **v2026.7.2**.

## Version

**`y` bump.** The public API is unchanged in all seven packages, the wire snapshot is byte-identical
(`4e60e344…`), and no package changed its target frameworks.

## JSON-RPC encoding: one buffer per frame

`NdjsonFramer.Encode` + `JsonRpcWire.Encode` built a frame by making an `ArrayBufferWriter`, copying out of
it, transcoding the payload to a `byte[]` first, and then copying the whole frame again to append the NDJSON
terminator. A new `JsonFrameBuffer` (internal, pooled) writes straight into one buffer and returns exactly one
array.

| | before | after |
|---|---:|---:|
| JIT | 1672 B/frame | **392 B/frame (−76.6 %)** |
| AOT | 1576 B/frame | **296 B/frame (−81.2 %)** |

The floor is the returned frame (264 B) plus the buffer object; the 96 B JIT/AOT difference is the payload
branch that existed before and after. **The wire bytes did not move** — the fixture hash is unchanged and the
snapshot was not regenerated.

## `HttpHeaderCollection`: both stores are built on demand

A single header cost **368 B** — a `List`, a `Dictionary`, three arrays — and every response built with a
collection expression also paid **160 B** for a default collection it immediately replaced.

| row | before | after |
|---|---:|---:|
| one-header collection | 368 | **96 (−73.9 %)** |
| `WebResults.Json` | 640 | **264 (−58.8 %)** |
| loopback PicoWeb request (JIT) | 2096 | **1720 (−17.9 %)** |

**One behaviour had to be preserved, not optimised.** The old `GetValues` was a `List` iterator, which throws
`InvalidOperationException` when the collection is modified mid-enumeration; the index-based replacement did
not. That is observable, so it was restored with a version counter (zero allocation — every measured row is
unchanged), pinned by a test, and mutation-proven twice (drop the check → red; stop bumping the counter → red).

The loopback **AOT** row reads 1720.19 (median of 7 processes, range 1720.00–1796.24): its resolution is ±76 B
because a real socket's per-request suspension is itself a box, so that row is quoted as "on the ≤1750
ceiling", not as a hit.

## Dependency bands

- **`PicoJetson` `2026.18.*` → `2026.19.*`** — `v2026.18.3`, the version the previous band resolved to,
  shipped a process-fatal `Stack overflow` on `List<TimeSpan>` (the `TimeSpan` decode's `stackalloc char[128]`
  was emitted inline at call sites inside per-element loops, so the buffer was never released; upstream
  measured 5,800 elements fine, 6,000 fatal). This repository has **no** `[PicoSerializable]` type with a
  `TimeSpan` member and no serialized `List<TimeSpan>` — checked, not assumed — so the move is hygiene, not
  incident response. 19.0's API changes are all in `PicoYaml`, which this repository does not reference.
- **`PicoDI` / `PicoCfg` / `PicoLog` `2026.11.*` → `2026.13.*`** — brings `PicoLog.Info(string)` 208 → 120 B/op
  and `PicoCfg`'s bind miss to zero allocation, and picks up `2026.13.1` (PicoLog's scope snapshot is built
  once per scope; `PicoDI` allocates child-scope tracking lazily, 56 B of a 296 B scope).

## What was measured and **rejected**

An allocation survey of every hot path (`docs/perf/allocation-survey.md`) classified each allocation as
*part of the value the caller receives* or *a removable intermediate*. Three candidates were tested and
dropped: `HttpResponseSerializer`'s two `BufferSegment` nodes (removing them costs **more** — 536 B single
array vs 96 B), `HttpRequest`'s default headers dictionary (−9 %) and the chunked body's `MemoryStream`
(−6 %), both inside the 15 % band. Already at the floor and not to be touched: exact-route matching, the
middleware chain (0 B/request), SSE per event (0 B), HTTP/2 and WebSocket frame writing.

**Nothing here was 100× away**, and the numbers say why: HTTP/1 per request is 1296 B, of which ~1200 B is
the object graph the caller receives. The order-of-magnitude win in this repository was the receive path
(`129 → 1 B` per round trip, v2026.7.1) — a *removable* allocation, a boxed async state machine per
suspension. These paths do not have one.

## Documentation

- `docs/perf/allocation-survey.md` is new: the survey, the pre-registered predictions, and the measured
  reconciliation.
- `docs/releasing.md` and `AGENTS.md`: the release gate now names the AOT step it carries.
- Two `2026.10.0` examples that read as the current version were removed; one was a copy-pasteable command.

## Known limitations left open

- The `IL3053`/`IL3050` diagnostic split costs a flag to read (`-p:TrimmerSingleWarn=false`).
- The allocation ceiling in `PerfHarness` has a sensitivity floor near 50 B/round trip; the echo **rate**
  floor now has two tiers (2000 alone, 800 under contention) because a quiet-machine floor flaked at 1792
  when nine other suites shared two cores.
- `PicoHtmx` and `PicoTui` live in other repositories and carried `net10.0` assets when this one dropped
  them in v2026.7.0; their releases answer for that.
