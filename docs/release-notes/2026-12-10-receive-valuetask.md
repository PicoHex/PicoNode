# Release notes — receive path stops allocating per message (2026-12-10)

Shipped as **v2026.7.1**.

## Version

**`y` bump.** The public API is unchanged in all seven packages, the wire snapshot is byte-identical, and
no package changed its target frameworks. Everything below is invisible to `api-surface`, which is why the
release script answers `API changed : false` and why nothing here asks a consumer to adapt.

## One state machine instead of one per suspension

`TcpConnectionReceiveLoop`'s two receive helpers were `async ValueTask<int>` / `async ValueTask<FlushResult>`
methods that awaited the socket or stream operation themselves. A `ValueTask`-returning `async` method keeps
its state machine on the stack while it completes synchronously - and **boxes it on the way into
`AwaitUnsafeOnCompleted` the moment the operation suspends**. A connection waiting for its next request
suspends on every round trip, so that box was a per-message allocation.

Both helpers now return the operation's own `ValueTask` to the pump, which already awaits it. The await lands
in the pump's per-connection state machine, allocated once per connection instead of once per suspension.

Measured on a clean tree (`bin/` and `obj/` deleted, `restore --force-evaluate`):

| Check | Result |
|---|---|
| 4 KiB echo round trip, allocation | **1 B** (was **129 B**), three consecutive runs |
| 2-CPU affinity mask | **1 B** per round trip; `PerfHarness` 9/9 |
| 2-CPU affinity mask | `PicoWeb.Integration` 59/59 |
| Full suite | **1556 / 1556** |
| AOT publish (`win-x64`) | **`IL=0`**, native binary PASS |

**How it was attributed**, because "it is slower/faster" is not a diagnosis: the ablation ladder put the
cost on the suspension rather than the traffic - 128.9 B/round trip at 64-, 512- and 4096-byte payloads, and
a pipelined client kept it at one box **per batch** while the per-message figure fell from 128.1 to 4.1 as
the batch grew to 32. Removing `async` from the same code reproduced by hand then measured **0.13 B**.

**Throughput: no claim.** The intervals overlap the pre-change runs and the bare-socket echo ceiling
(≈21k round trips/s on this machine, which is 12-14 % above the measured path). Under the repository's
rule that is "no measurable difference", not a win.

## The allocation budget tightened to match

`tests/PicoNode.PerfHarness` capped a 4 KiB echo round trip at **2048 B**, sixteen times the 129 B the path
actually allocated, so a regression could have tripled the allocation and stayed green. The ceiling is now
**64 B**: 2x below the cheapest known per-message async allocation (the boxed state machine, ~128 B) and
well above the host residue - twenty back-to-back runs of the untouched tree measured 1 B fifteen times,
2 twice and 14 three times, **max 14**. Its sensitivity floor is stated on the constant rather than hidden.

## Two flaky tests fixed, and what they were NOT

Two CI failures that had been read as product regressions were **defects in the tests**:

- `Each_event_reaches_the_client_before_the_handler_writes_the_next` asserted `data: [DONE]` against the
  buffer that had carried the *previous* event, without reading until the terminator arrived. A chunk is one
  completed write, so two frames written back to back leave the pipe as one chunk or as two depending on
  whether the writer's read continuation beats the handler's next write. Measured on the loop that ran the
  real test method: **134/500 and 400/1000 failed on an idle 16-core machine, 11/1000 under a 2-CPU mask,
  and 0/1000 with both cores saturated** - saturation keeps the pipe reader off the CPU that would split the
  chunk, so load *hides* this one. With the loop waiting for the frame: 0/3000.
- `test_cancellation` in the SSE E2E harness sampled the handler's counters between two **adjacent**
  instructions and reported the gap as "the handler never unwound".

Neither was caused by the receive change, and a revert made on that evidence was itself reverted.

## Documentation moved with the release

- The ten READMEs now name `tests/PicoNode.PerfHarness` as a regression gate and its 64 B allocation ceiling;
  before this, the ceiling existed, failed builds, and was described in no user-facing document.
- `AGENTS.md` and `docs/releasing.md` described the release gate without its AOT step; `docs/releasing.md`
  now matches `release.yml`, and `AGENTS.md` cites the `.gitignore` pattern instead of a line number that
  had already rotted once.

## Known limitations left open

- **`IL3053` is the only AOT warning a default publish prints**; naming the member needs
  `-p:TrimmerSingleWarn=false`. The gate catches either form, so this is a diagnosis cost, not a hole.
- **The allocation ceiling's sensitivity floor is ~50 B/round trip.** A regression smaller than that - one
  closure, one `byte[16]` per message - is invisible to a bound that must survive CI-runner noise.
- **`PicoHtmx` and `PicoTui` live in other repositories** and carried `net10.0` assets when this repository
  dropped them in v2026.7.0; their own releases have to answer for that, not this one.
