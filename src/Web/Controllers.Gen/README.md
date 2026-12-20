# Controllers.Gen

PicoWeb controller source generator. Discovers controller classes and auto-generates
route registration + DI registration code.

## Package Info

- **Embedded in**: `PicoWeb`
- **TFM**: `netstandard2.0`
- **Dependencies**: none from PicoHex — the Roslyn compiler API is a build-time reference of the analyzer, not a dependency of anything that consumes it
- **Type**: Roslyn Incremental Source Generator

## Discovery Rules

A class is a controller when **either** holds:

1. **Folder convention** — the source file lives in a `Controllers/` directory segment, or
2. **Attribute** — the class is decorated with `[ApiController]` (or a custom `[ApiControllerAttribute]`).

Only executable projects (`ConsoleApplication` / `WindowsApplication`) that reference
`PicoNode.Web.WebApp` get generated endpoints — library projects are skipped.

## Generated Output

| Input | Output |
|---|---|
| Controller classes (above) | `Controllers_Endpoints.g.cs` — one `{FullName}_Endpoints` class per controller registering one `MapGet/MapPost/MapPut/MapDelete/MapPatch` handler per HTTP method. The stub name is keyed by the controller's **fully-qualified** name (`global::` stripped, `.`/`+`/`<`/`>` → `_`), so `Admin.UsersController` and `Public.UsersController` produce two distinct stubs instead of colliding (CS0101) |
| Skipped controller | Nothing is emitted for it, and the skip is reported as a build diagnostic (`PCW002`, below) at the controller — not as the comments-only `SkippedControllers.g.cs` note the generator used to write, which was only visible to someone reading `obj/` |
| Same | `EndpointRegistrar.g.cs` — `public static class EndpointRegistrar` with `RegisterAll(WebApp app)`; consumers must call it to wire routes (see README). Skipped when the compilation already carries an `EndpointRegistrar` and this project has no controllers; with no controllers and no existing registrar, a no-op `RegisterAll(object)` shim keeps the call compiling |
| Same | `ControllerServiceRegistrations.g.cs` — `[ModuleInitializer]` that registers every non-static controller in PicoDI via `SvcContainerAutoConfiguration.RegisterConfigurator` (Scoped lifetime) |

## Capability-gated emission (generate only what is used)

The owner's rule: record what a type *uses*, and emit only that part — never code for a
capability the program cannot reach. For this generator the capabilities are structural (no
capability attribute exists, and none is needed): each one is read off the model already built
from the type, so there is no merge step and no "last discovery wins".

| Capability | Signal | Emitted only when |
|---|---|---|
| **DI registration** (`ControllerServiceRegistrations.g.cs`) | at least one **instance** controller (`!IsStatic`) | a project whose controllers are all `static` has nothing to register — the file is a `[ModuleInitializer]`, so ILC *keeps it and the whole `SvcContainerAutoConfiguration` path behind it* regardless. Measured on a static-only probe: **−4,608 bytes** of native exe, **9 → 0** methods of the registration path in `IlcGenerateMapFile` |
| **`Pi` parse guard** | a numeric/`Guid`/`Date*` route parameter | yes — a project with no such parameter otherwise pays ~300 B |
| **`R<T>` serialize-200** | a non-`IWebResult` return | yes — a project with no DTO return otherwise pays for it |
| **`LK`, `D<T>`, `E`, `W`** | always | **deliberately not gated**: measured, every one of them is dropped by ILC when unused (`__H__*` absent from the map in both an instance-controller and a static-only probe). A gate would buy 0 bytes of AOT output and add four flags to maintain. |

Three things this rule does **not** require, and why, so nobody re-derives them:

1. **Union of discoveries + a compile-time diagnostic** — not applicable: one `ControllerModel` per
   controller and one `MethodModel` per action, derived from that type alone. Nothing to union.
   The diagnostics that do exist (`PCW001`/`PCW002`/`PCW003`) already report the conflict case
   (`PCW003`: a DTO return not marked `[PicoJsonSerializable]`).
2. **Attribute subclass marking a capability, the parent meaning all of it** — no capability
   attribute exists here, so there is no hierarchy to honour; adding one would be a new public
   API for a generator whose capabilities are already inferable from the type shape.
3. **`AttributeTargets.Assembly` registration** — this repository declares no assembly-level
   registration attribute (the only attributes are `[Route]`, `[HttpGet…]`, `[SvcConstructor]`,
   all Class/Method-scoped), so there is nothing for the predicate to miss.

## Route Convention

| Rule | Example |
|---|---|
| Prefix: `{ClassName}` minus `Controller` suffix → `/api/{kebab-case}` | `UsersController` → `/api/users` |
| Verb: method name prefix (`Get`/`Post`/`Put`/`Delete`/`Patch`) or `[HttpGet]`-style attribute | `GetUser` → GET |
| Path: method name minus verb prefix, kebab-cased | `GetUser` → `/user` |
| Params: simple-typed parameters bind from the route value, else the query string, else 400 — no `{name}` segment is invented — and non-string types keep their TryParse guard (404 on mismatch) | `GetUser(int id)` → `/api/users/user/{id}`, `[HttpPost] Create(string title)` → `POST /api/posts?title=...` |
| Attribute override: `[Route(...)]` on class, `[HttpGet("...")]`-style on method | absolute or relative path |

Complex-typed parameters and `WebContext`/`CancellationToken` are resolved at runtime
(`ctx.Services` / handler args), not from the route.

Prefixes and action routes are read through the **semantic** model, not the attribute
syntax: `[Route("api/x")]` is normalised to `/api/x` (a pattern that does not start with
`/` aborts `WebApp.Build()` at startup), and `[HttpGet(Routes.Posts)]` resolves to the
constant's value rather than the literal text `Routes.Posts`.

## Diagnostics

Descriptors are declared once in `Diagnostics.cs` and tracked in
`AnalyzerReleases.Unshipped.md`. Each is reported **at a source location**, so it is
navigable — `location: null`, which the sibling generator used to report, is not.

| ID | Severity | Fires when |
|---|---|---|
| `PCW001` | Warning | A controller (by `*Controller` name or `[ApiController]`) was discovered and **no action matched an HTTP verb** — no endpoint is generated for it, and the route would otherwise 404 silently |
| `PCW002` | Error | A **generic** controller was discovered. Its type parameters cannot be bound in an endpoint map, so it is skipped; it used to be emitted as `ItemsController<T>` with `T` unbound (CS0246) |
| `PCW003` | Warning | A non-`IWebResult` return type is serialised by the generated endpoint but is not marked `[PicoJsonSerializable]`, so PicoJetson has no serializer for it and the endpoint fails per request |

## Notes

- **Genuinely incremental**: the value the pipeline caches is the controller model — strings,
  bools and `EquatableArray<T>`, with no `ISymbol` or `Compilation` in it — so a run whose
  models come out equal does not re-enter the emitters. The syntax transform itself is not
  cached by Roslyn (it re-runs per class declaration on each pass); what value equality
  saves is the generated text. Pinned by
  `ControllersGeneratorTests.Generator_output_is_cached_across_an_unrelated_edit` and
  `...Only_the_changed_controller_is_rebuilt`, which assert the driver's step reasons.
- The generator emits **no `[PicoJsonSerializable]` markers** — apply the attribute to DTOs
  directly for PicoJetson.Gen serialization.
- `EndpointRegistrar` lives in the **global namespace** — do not declare your own type
  with that name in a project that owns controllers.
- Imported registrar: an Exe referencing an application that already exports
  `EndpointRegistrar` (e.g. an integration-test project referencing a sample app) does not
  get a second one — `RegisterAll` binds to the referenced app's registrar. Without this
  rule the two public types collide (CS0436, a hard error under warnings-as-errors) and the
  local empty shim silently swallows the referenced app's endpoint registration.
