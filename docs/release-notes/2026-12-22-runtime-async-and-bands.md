# Release notes — .NET 11 runtime async, and two dependency bands (2026-12-22)

Shipped as **v2026.7.4**.

## Version

**`y` bump.** The public API is unchanged in all seven packages, the wire snapshot is byte-identical
(`4e60e344…`), and no package changed its target frameworks.

## .NET 11 runtime async is on for every net11.0 project

```xml
<PropertyGroup Condition="'$(TargetFrameworkIdentifier)' == '.NETCoreApp'">
  <Features Condition="'$(Features)' == ''">runtime-async=on</Features>
  <Features Condition="'$(Features)' != '' and !$(Features.Contains('runtime-async'))">$(Features);runtime-async=on</Features>
</PropertyGroup>
```

`Directory.Build.targets`, not `.props`: `TargetFrameworkIdentifier` is only known after the project file,
and the switch must not reach the two `netstandard2.0` source generators (`Controllers.Gen`, `PicoWeb.Gen`) —
there is no runtime to hand a state machine to. It appends to an existing `Features` value rather than
overwriting it. The value must be `runtime-async=on`: a bare `runtime-async` and
`<UseRuntimeAsync>true</UseRuntimeAsync>` both leave the state machine in place (measured).

State-machine types (`<X>d__N`) in the built assembly, string search over the PE metadata:

| assembly | before | after |
|---|---:|---:|
| `PicoNode.Http.dll` | 40 | **6** — all six are `yield` iterators (`GetEnumerator`, `EnumerateKeys/Values`, `GetValues`) |
| `PicoNode.dll` | 0 | 0 |
| `PicoWeb.dll` | 0 | 0 |

Size (same tree, one variable):

| | before | after | delta |
|---|---:|---:|---:|
| JIT assemblies under `src/` (7) | 532,480 | 423,424 | **−109,056 (−20.5 %)** |
| · `PicoNode.dll` | 90,624 | 60,416 | −33.3 % |
| · `PicoNode.Http.dll` | 184,832 | 143,872 | −22.2 % |
| · `PicoWeb.dll` | 19,456 | 15,360 | −21.1 % |
| · `PicoNode.Web.dll` | 153,600 | 125,952 | −18.0 % |
| · `PicoJsonRpc.dll` | 65,536 | 59,392 | −9.4 % |
| NativeAOT exe (`PicoWeb.AotVerify`, win-x64) | 6,409,216 | 6,271,488 | **−137,728 (−2.15 %)** |

**No measurable performance change**, and that is worth stating plainly rather than quoting a percentage:

- `PerfHarness` `TcpEchoHotPathFloors` (best of five rounds): round trips/s 21897 → 21852; allocation
  152 → 112 B over 300 round trips (1 → 0 B/round trip — the echo path was already allocation-free).
- A loopback HTTP/1 probe (server process measures `GC.GetTotalAllocatedBytes(precise: true)` between the
  201st and 701st request-handler call, client drives 701 keep-alive GETs, 3 runs each): 1408.00–1440.82
  B/request before vs 1408.00–1409.23 after — the ranges overlap; client µs/request overlaps too.
- A micro suspend on a `TaskCompletionSource` allocates **208.00 B/iteration both ways**; a `Task.Yield`
  suspend **104.12 B/call both ways**. The runtime-async build has no state machines and still allocates
  the same per suspension.
- `benchmarks/PicoNode.Http.Benchmarks -- quick` is inconclusive: RSD ≥ 10 % on many rows, low-RSD rows move
  both ways, and sync-only router rows move too (machine noise).

**Adopted for the size, not for speed.** Runtime async is a **preview** feature in .NET 11; the switch only
affects this repository's own compilation — consumers need nothing. Numbers and method:
`docs/perf/runtime-async-trial.md`.

## Dependency bands

- **`PicoJetson` `2026.19.*` → `2026.20.*`** (resolves `2026.20.1`) — the `x` bump is additive. Upstream's
  migration note: `HasStreamingDelegate<T>()` now reads `false` for a type with no streaming call site
  (calling `DeserializeFromStreamAsync<T>` makes it `true`); `[PicoSerializable]` semantics unchanged.
  This repository calls neither (checked), so nothing here had to adapt.
- **`PicoDI` / `PicoDI.Abs` / `PicoCfg` / `PicoCfg.Abs` / `PicoLog` / `PicoLog.Abs` `2026.13.*` → `2026.14.*`**
  (resolves `2026.14.1`, PicoInfra v2026.14.1, API unchanged).

`dotnet restore --force-evaluate` after the edit (the ~30 gitignored `packages.lock.json` records hold the
old graph).

## Verification

| | |
|---|---|
| `dotnet build PicoNode.slnx -c Release --no-incremental` | 0 error, **52 warnings** — the same 52 as the baseline |
| `dotnet test PicoNode.slnx -c Release` | **1571 / 1571** |
| `scripts/test-aot-publish.ps1 -RuntimeIdentifier win-x64` (after deleting `bin/` and `obj/`) | **IL=0, PASS** |
| `scripts/release.ps1 -DryRun` | `API changed : false`, wire unchanged, tfms unchanged → v2026.7.4 |

## Known limitations left open

- Runtime async is a preview feature in .NET 11; the switch is opt-in per project and only this repository's
  own compilation carries it.
- It does not reduce the per-suspension heap allocation (measured above), so no allocation ceiling moved.
- `benchmarks/... -- quick` is too noisy to judge a change of this size; the floor-based `PerfHarness` is
  the instrument that answers.
