# Release notes — capability-gated generation and the Size tier (2026-12-20)

Shipped as **v2026.7.3**.

## Version

**`y` bump.** The public API is unchanged in all seven packages, the wire snapshot is byte-identical
(`4e60e344…`), and no package changed its target frameworks.

## The aggressive AOT tier now asks for Size

`Directory.Build.targets` set `StackTraceSupport=false` and `UseSystemResourceKeys=true` on the
aggressive tier but never `OptimizationPreference`, so ILC used its Speed default. Size, measured on
win-x64 with one variable:

| project | Speed | Size |
|---|---:|---:|
| `PicoNode.Samples.Echo` | 2,788,352 | **2,522,624** (−9.6 %) |
| `PicoWeb.Samples` | 6,425,600 | **5,708,288** (−11.2 %) |

Part of that is ILC's dehydrate switch, whose targets only add it on Windows when
`OptimizationPreference` is Size — a Linux measurement shows less and is not the number to quote.
Scope: the four samples are the only aggressive projects and none is packable; the benchmark project
stays `minimal` with no Size, so a throughput reading is not polluted.

## `Controllers.Gen`: the DI registration file is gated on an instance controller

The owner's rule for PicoHex AOT: record what a type *uses* and generate only that. In this generator
the one place it buys native bytes is `ControllerServiceRegistrations.g.cs`.

It is a `[ModuleInitializer]`, so ILC keeps it — and the whole `SvcContainerAutoConfiguration`
registration path behind it — whether or not anything is registered. The registration block skips
`IsStatic` controllers (a static class cannot be DI-resolved), so a project whose controllers are all
static emitted an initializer that registered nothing.

| | native exe | registration-path methods in the map |
|---|---:|---:|
| without the gate | 1,122,816 | 9 |
| with the gate | **1,118,208** | **0** |

**−4,608 bytes (−0.41 %)**, measured on a probe with one static controller — small in absolute terms
because the path is only four methods, and it is zero work for any project with an instance
controller.

### What was measured and deliberately NOT gated

The `__H` helpers. `IlcGenerateMapFile` shows ILC already drops every one of them when unused —
`__H__*` is absent from the map in both an instance-controller and a static-only probe. A usage gate
would buy 0 bytes and add four flags to maintain. `Pi` and `R<T>` stay gated as they were; they were
only ever measurable in the generated text.

### Three rulings that do not apply to this repository

- **Union of discoveries + compile-time diagnostic** — one `ControllerModel` per controller and one
  `MethodModel` per action, derived from that type alone: nothing to union. The diagnostics that
  exist (`PCW001`/`PCW002`/`PCW003`) already report the conflict case.
- **Attribute subclass marking a capability, parent meaning all of it** — no capability attribute
  exists here; capabilities are read off the type shape (`IsWebResult`, `IsComplex`, `IsStatic`).
  Adding a hierarchy would be a new public API for something already inferable.
- **`AttributeTargets.Assembly` registration** — this repository declares no assembly-level
  registration attribute (`[Route]`, `[HttpGet…]`, `[SvcConstructor]` are all Class/Method-scoped),
  so there is nothing for the predicate to miss.

## Known limitations left open

- The gate's saving is proportional to the number of static-only projects; a project with any
  instance controller pays nothing and saves nothing.
- The `IL3053`/`IL3050` diagnostic split still costs `-p:TrimmerSingleWarn=false` to read.
- `PicoHtmx`/`PicoTui` live in other repositories and answer for their own `net10.0` assets.
