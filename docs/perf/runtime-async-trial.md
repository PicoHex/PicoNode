# .NET 11 runtime async — trial on PicoNode

**Status: merged into `main` and shipped in v2026.7.4** (was `trial/runtime-async`, merged with
`--no-ff`). One property in `Directory.Build.targets`, no source change, no public-API change.

## What was switched on

```xml
<PropertyGroup Condition="'$(TargetFrameworkIdentifier)' == '.NETCoreApp'">
  <Features Condition="'$(Features)' == ''">runtime-async=on</Features>
  <Features Condition="'$(Features)' != '' and !$(Features.Contains('runtime-async'))">$(Features);runtime-async=on</Features>
</PropertyGroup>
```

- `Features` with the value **`runtime-async=on`** — the `=on` is required; a bare `runtime-async` and
  `<UseRuntimeAsync>true</UseRuntimeAsync>` both do nothing (measured on SDK 11.0.100).
- **`Directory.Build.targets`, not `.props`**: `TargetFrameworkIdentifier` is only known after the project
  file, and the switch must not reach the two `netstandard2.0` source generators (`Controllers.Gen`,
  `PicoWeb.Gen`) — they have no runtime to hand a state machine to.
- **Appends, never overwrites**: `Features` already set (`InterceptorsPreview`) becomes
  `InterceptorsPreview;runtime-async=on`; a value already containing `runtime-async` is left alone.
  (A `-p:Features=…` global property is immutable and cannot be appended to — that is MSBuild, not this
  condition.)

## Did it take effect

State-machine types (`<X>d__N`) in the built assembly, string search over the PE metadata:

| assembly | before | after |
|---|---:|---:|
| `PicoNode.Http.dll` | 40 | **6** (all six are `yield` iterators: `GetEnumerator`, `EnumerateKeys/Values`, `GetValues`) |
| `PicoNode.dll` | 0 | 0 |
| `PicoWeb.dll` | 0 | 0 |

## Build / test / AOT

| | result |
|---|---|
| `dotnet build PicoNode.slnx -c Release --no-incremental` | **0 errors, 52 warnings** — the same 52 as the baseline tree, no new warning |
| `dotnet test PicoNode.slnx -c Release` | **1571 / 1571** (includes the generator tests, which compile through `GeneratorHarness`'s real `Compilation.Emit`) |
| `scripts/test-aot-publish.ps1 -RuntimeIdentifier win-x64` (after deleting `bin/`/`obj/`) | **IL=0, PASS** |
| `scripts/release.ps1 -DryRun` | `API changed : false`, `wire changed : unchanged`, `tfms changed : unchanged` |

## Size

JIT assemblies under `src/**/bin/Release/net11.0` (same tree, one variable):

| assembly | before | after | delta |
|---|---:|---:|---:|
| `PicoNode.dll` | 90,624 | 60,416 | **−33.3 %** |
| `PicoNode.Http.dll` | 184,832 | 143,872 | **−22.2 %** |
| `PicoWeb.dll` | 19,456 | 15,360 | **−21.1 %** |
| `PicoNode.Web.dll` | 153,600 | 125,952 | **−18.0 %** |
| `PicoJsonRpc.dll` | 65,536 | 59,392 | −9.4 % |
| `PicoNode.Abs.dll` | 10,240 | 10,240 | 0 |
| `PicoNode.Web.Session.Abs.dll` | 8,192 | 8,192 | 0 |
| **total** | **532,480** | **423,424** | **−109,056 (−20.5 %)** |

NativeAOT (`PicoWeb.AotVerify`, win-x64, clean publish both sides):

| | bytes |
|---|---:|
| before | 6,409,216 |
| after | **6,271,488** |
| delta | **−137,728 (−2.15 %)** |

## Performance — no measurable change

- **`tests/PicoNode.PerfHarness` `TcpEchoHotPathFloors`** (the repository's own instrument, best of five
  rounds, floor-based): round trips/s **21897 → 21852** (0.2 %, inside noise); allocation **152 B → 112 B
  over 300 round trips** (1 → 0 B/round trip; the echo path was already allocation-free).
- **Loopback HTTP/1 probe** (`_wt/pn-ra-probe`, server process measures `GC.GetTotalAllocatedBytes(precise: true)`
  between the 201st and 701st request handler call; client process drives 701 keep-alive GETs; 3 runs each):
  bytes/request **1408.00–1440.82 (before) vs 1408.00–1409.23 (after)** — the ranges overlap; client-side
  µs/request **156.9–160.9 vs 149.4–172.2** — overlap.
- **Micro** (a method that suspends on a `TaskCompletionSource`): **208.00 B/iteration both ways**;
  a `Task.Yield` suspend: **104.12 B/call both ways**. The runtime-async build has no state machines and
  still allocates the same per suspension.
- **`benchmarks/PicoNode.Http.Benchmarks -- quick`**: 48 rows each side, both runs flagged `RSD ≥ 10 %` on
  many rows; the low-RSD rows moved in both directions (−6.8 % … +7.8 %). Per the repo's own rule
  (`< 15 %` is not a result, a single run is not a number) — **inconclusive**, and the sync-only router
  rows moved too, which is the signature of machine noise rather than of the change.

## Recommendation

**Adopt for the size, not for speed.** The size reduction is large and reproducible (JIT −20.5 %, AOT
−2.15 %); performance is unchanged in every instrument this repository has. Caveats: runtime async is a
**preview** feature in .NET 11; the switch only affects this repository's own compilation (consumers need
nothing); the two `netstandard2.0` generators are deliberately left out.
