<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> A layered, AOT-native networking stack for .NET — from raw TCP/UDP sockets to a fully featured HTTP web framework.

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

**English** | [简体中文](README.zh.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [Español](README.es.md) | [Français](README.fr.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | [Русский](README.ru.md)

```
┌─────────────────────────────────────────────────────────────┐
│  PicoNode: layered networking for .NET                      │
│  ✓ Raw TCP/UDP socket transports with async I/O             │
│  ✓ HTTP/1.1 + HTTP/2 + WebSocket protocols                  │
│  ✓ Web framework with middleware, routing, static files      │
│  ✓ Integrated with PicoHex ecosystem (PicoDI/PicoLog/PicoCfg)│
│  ✓ Native AOT compatible on every net11.0 layer             │
│  ✓ Minimal runtime dependencies                             │
└─────────────────────────────────────────────────────────────┘
```

## Why PicoNode?

| Feature | PicoNode | ASP.NET Core |
|---------|----------|-------------|
| **Dependency model** | No Microsoft framework deps (PicoHex-native libraries only); layer pick-and-choose | `Microsoft.AspNetCore.App` framework reference |
| **Request parsing** | Span-based streaming, zero-copy `System.IO.Pipelines` | String-based with `IO.Pipelines` adapter |
| **HTTP/2** | Inline HPACK decoder, frame-level control | Transparent via Kestrel; limited low-level access |
| **AOT Support** | ✅ Native — every net11.0 library | ⚠️ Requires trimming |
| **DI / Logging / Config** | PicoDI + PicoLog + PicoCfg (PicoHex native) | Microsoft.Extensions.* |
| **WebSocket** | RFC 6455 frame codec with message handler abstraction | Transparent via middleware |
| **Line count** | 26,585 lines of C# (179 files under `src/`, `bin/`/`obj/` excluded) | not measured in this repository |

> **Design priority:** PicoNode prioritizes allocation efficiency and AOT compatibility. `ValueTask` on hot-path delegates, ArrayPool-based buffer management, and optional delegates (no forced allocations) are deliberate trade-offs — they keep the transport layer compact and predictable.

### The PicoHex Ecosystem

PicoNode is part of the PicoHex family and integrates natively with:

| Library | Purpose | NuGet |
|---------|---------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | Zero-reflection compile-time DI | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | Structured logging with AOT safety | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | Source-generated configuration binding | `PicoCfg.Abs` |

```
PicoNode.Abs        Core interfaces                                   (net11.0, zero deps)
    ↓
PicoNode             TCP & UDP transports + ILogger                    (net11.0)
    ↓
PicoNode.Http        HTTP/1.1 + HTTP/2 + WebSocket                     (net11.0)
    ↓
PicoNode.Web         Web framework + PicoDI ISvcContainer              (net11.0)
    ↓
PicoWeb              Ready-to-run web server + PicoCfg                 (net11.0)
PicoJsonRpc           JSON-RPC 2.0 over stdio (NDJSON)               (net11.0)
```

## Quick Start

### Installation

```bash
dotnet add package PicoNode
```

> Installing `PicoNode` brings in the TCP/UDP transport. Reference `PicoNode.Http` or `PicoNode.Web` for higher-level layers.

### Package Architecture

PicoNode ships as layered NuGet packages. Pick exactly the abstraction level you need:

| Package | Install when… | What you get |
|---------|--------------|-------------|
| **PicoWeb** | You want a ready-to-run web server | WebServer + WebApp + HTTP + TCP (all transitive) |
| **PicoNode.Web** | You want the web framework without hosting | WebApp, routing, middleware, static files, DI |
| **PicoNode.Web.Session.Abs** | You're writing a session store | `ISession` / `ISessionStore` — the session abstractions `PicoNode.Web` consumes |
| **PicoNode.Http** | You want raw HTTP protocol handling | HTTP/1.1 + HTTP/2 + WebSocket, HttpRouter |
| **PicoJsonRpc** | You're talking JSON-RPC 2.0 to a child process | `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode** | You want raw TCP/UDP transports | TcpNode, UdpNode, socket lifecycle, metrics |
| **PicoNode.Abs** | You're writing a handler or extension | INode, ITcpConnectionHandler, core contracts |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### TCP Echo Server

```csharp
using System.Buffers;
using System.Net;
using PicoNode;
using PicoNode.Abs;

var node = new TcpNode(
    new TcpNodeOptions
    {
        Endpoint = new IPEndPoint(IPAddress.Loopback, 7001),
        ConnectionHandler = new EchoHandler(),
    }
);

await node.StartAsync();
Console.ReadLine();
await node.DisposeAsync();

sealed class EchoHandler : ITcpConnectionHandler
{
    public Task OnConnectedAsync(ITcpConnectionContext c, CancellationToken ct) =>
        Task.CompletedTask;

    public ValueTask OnClosedAsync(
        ITcpConnectionContext c,
        TcpCloseReason r,
        Exception? e,
        CancellationToken ct
    ) => ValueTask.CompletedTask;

    public ValueTask<SequencePosition> OnReceivedAsync(
        ITcpConnectionContext connection,
        ReadOnlySequence<byte> buffer,
        CancellationToken ct
    )
    {
        _ = connection.SendAsync(buffer, ct);
        return ValueTask.FromResult(buffer.End);
    }
}
```

### HTTP Server (Low-Level)

<!-- readme-fragment: needs its own entry point: the block opens with using directives and ends in top-level await, so no method can hold it -->
```csharp
using System.Net;
using PicoNode;
using PicoNode.Http;

var node = new TcpNode(new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 7002),
    ConnectionHandler = new HttpConnectionHandler(new HttpConnectionHandlerOptions
    {
        RequestHandler = new HttpRouter(new HttpRouterOptions
        {
            Routes =
            [
                Route<HttpRequestHandler>.MapGet("/", static (_, _) =>
                    ValueTask.FromResult(new HttpResponse
                    {
                        StatusCode = 200, ReasonPhrase = "OK",
                        Headers = [new("Content-Type", "text/plain")],
                        Body = "Hello from PicoNode.Http"u8.ToArray(),
                    })),
            ],
        }).HandleAsync,
        ServerHeader = "PicoNode",
    }),
});

await node.StartAsync();
Console.ReadLine();
await node.DisposeAsync();
```

### Web Application (DI First + Delegate)

<!-- readme-fragment: binds the application's own IUserService/UserService behind a console entry point; samples/PicoWeb.Samples wires the same builder against real services -->
```csharp
using PicoNode.Web;
using PicoWeb;

var api = new WebApiBuilder()
    .ConfigureApp(_ => new WebAppOptions { ServerHeader = "MyApp" })
    // ConfigureApp receives the CURRENT options — later calls can build on
    // earlier configuration instead of starting from defaults.
    .RegisterScoped<IUserService, UserService>()
    .Build();

api.App.MapGet("/", static (WebContext ctx, CancellationToken _) =>
    ValueTask.FromResult(Results.Text(200, "Hello, World!")));

api.App.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});

api.App.MapPost("/echo", async (WebContext ctx, CancellationToken _) =>
{
    using var reader = new StreamReader(ctx.Request.BodyStream);
    var body = await reader.ReadToEndAsync();
    return Results.Text(200, body);
});

await api.RunAsync("http://+:8080");
```

### Web Application (Controller-based)

<!-- readme-fragment: two files in one block (Controllers/UsersController.cs and Program.cs) plus the generated EndpointRegistrar, so no single file can hold it -->
```csharp
// Controllers/UsersController.cs
using PicoJetson;

public class UsersController
{
    public UserDto GetUser(int id) { return new UserDto { Id = id }; }
}

// Program.cs
var api = new WebApiBuilder()
    .RegisterScoped<UsersController>()
    .Build();

// Controllers.Gen auto-generates endpoint stubs (DTO serializers: PicoJetson.Gen)
await api.RunAsync("http://+:8080");
```

## Configuration

PicoNode supports two configuration modes:

### Code-First (inline)

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### PicoCfg Binding (AOT-safe, source-generated)

<!-- readme-fragment: declares the AppSettings class inside the block, so it is file content rather than a fragment a method can hold; CfgBindSmokeTest compiles the same calls -->
```csharp
var config = await Cfg.CreateBuilder()
    .Add(new Dictionary<string, string>
    {
        ["App:Name"] = "PicoCfg",
        ["App:Enabled"] = "true",
    })
    .BuildAsync();

var settings = CfgBind.Bind<AppSettings>(config, "App");

public sealed class AppSettings
{
    public string? Name { get; set; }
    public bool Enabled { get; set; }
}
```

### Runtime Reload

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### Key Options

#### TcpNodeOptions

| Option | Default | Description |
|--------|---------|-------------|
| `Endpoint` | *(required)* | Local endpoint to bind |
| `ConnectionHandler` | *(required)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | Maximum concurrent connections |
| `IdleTimeout` | 2 min | Time before idle connections are closed |
| `DrainTimeout` | 5 sec | Grace period on shutdown |
| `SslOptions` | `null` | TLS/SSL configuration |
| `NoDelay` | `true` | TCP_NODELAY (Nagle disabled) |
| `Logger` | `null` | PicoLog `ILogger` for structured diagnostics |

#### UdpNodeOptions

| Option | Default | Description |
|--------|---------|-------------|
| `Endpoint` | *(required)* | Local endpoint to bind |
| `DatagramHandler` | *(required)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | Concurrent datagram workers |
| `DatagramQueueCapacity` | 1024 | Per-worker queue depth |
| `QueueOverflowMode` | `DropNewest` | Behavior when queues are full |
| `Logger` | `null` | PicoLog `ILogger` |

#### HttpConnectionHandlerOptions

| Option | Default | Description |
|--------|---------|-------------|
| `RequestHandler` | *(required)* | HttpRequestHandler delegate |
| `ServerHeader` | `null` | Value for the `Server` header |
| `MaxRequestBytes` | 8192 | Maximum request size in bytes |
| `MaxRequestBodySize` | 67108864 (64 MB) | Maximum request body size in bytes |
| `StreamingResponseBufferSize` | 4096 | Buffer size for streamed response bodies |
| `RequestTimeout` | 30 sec | Maximum time to receive a complete request |
| `WebSocketMessageHandler` | `null` | WebSocket message handler |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | Maximum reassembled WebSocket message size |
| `Logger` | `null` | PicoLog `ILogger` |

## Logging

PicoNode uses PicoLog for structured diagnostics. All non-fatal errors are logged with operation context:

```csharp
var logger = new LoggerFactory([new ColoredConsoleSink(new ConsoleFormatter())])
    .CreateLogger("PicoNode.Tcp");

var node = new TcpNode(new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 7001),
    ConnectionHandler = handler,
    Logger = logger, // All transport faults logged here
});

// Log output:
// [Error] Operation tcp.accept failed: AcceptFailed - System.Net.Sockets.SocketException
// [Warning] Operation tcp.reject.limit failed: SessionRejected
// [Debug] Socket shutdown during TLS teardown failed
```

**Log levels by fault code:**
- `Error`: StartFailed, StopFailed, AcceptFailed, ReceiveFailed, SendFailed, HandlerFailed, DatagramReceiveFailed, DatagramHandlerFailed
- `Warning`: SessionRejected, DatagramDropped
- `Debug`: TlsFailed, Socket shutdown during cleanup (best-effort operations)

## Dependency Injection

PicoNode.Web requires `ISvcContainer` at construction time (DI First). Scopes are created per-request automatically.

### Manual DI resolution in handlers

<!-- readme-fragment: depends on the application's own IDatabase/SqlDatabase implementations and on a top-level await -->
```csharp
using PicoNode.Web;
using PicoWeb;
using PicoJetson;

var container = new SvcContainer();
container.RegisterScoped<IDatabase, SqlDatabase>();

var app = new WebApp(container);
app.MapGet("/db", async (WebContext ctx, CancellationToken _) =>
{
    var db = (IDatabase)ctx.Services.GetService(typeof(IDatabase))!;
    var data = await db!.QueryAsync("...");
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(data);
    return Results.Json(200, bytes);
});

app.Build();
```

### Resolving services inside handlers

Handlers always use the `WebRequestHandler` signature
`(WebContext, CancellationToken)`. Services come from the request scope via
`ctx.Services` — there is no parameter injection:

<!-- readme-fragment: declares a handler that resolves the application's own IUserService, so it cannot compile in isolation; the WebApiBuilder block shows the same handler -->
```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### AOT-compatible serialization

PicoJetson source generators run at compile time. Handlers must call `SerializeToUtf8Bytes<T>()` directly in user code to trigger generator:

<!-- readme-fragment: the block is two comments, not code: it contrasts the attribute path with the PCW003 failure, so there is nothing to compile -->
```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder (convenience)

<!-- readme-fragment: binds the application's own IUserService/UserService behind a console entry point, exactly like the builder sample above it -->
```csharp
using PicoNode.Web;
using PicoWeb;

var api = new WebApiBuilder()
    .RegisterScoped<IUserService, UserService>()
    .ConfigureJson(o => o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase)
    .Build();

api.App.MapGet("/api/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});

await api.RunAsync("http://+:5000");
```

### WebApiBuilder with Controllers (endpoint registration)

<!-- readme-fragment: contains `{ ... }` placeholders for the DTO bodies - a sketch of the contract the generator consumes, not C# -->
```csharp
// 1. Controller in Controllers/ folder (convention)
//    Controllers/UsersController.cs
public class UsersController
{
    public UserDto GetUser(int id) { return new UserDto { ... }; }
    public List<UserDto> GetAllUsers() { return ...; }
}

// 2. Controllers.Gen auto-registers non-static controllers in DI via a generated
//    [ModuleInitializer] (no manual registration needed).
// 3. Call EndpointRegistrar (auto-generated by Controllers.Gen) to wire the routes:
EndpointRegistrar.RegisterAll(app);

// 4. Then run the app:
new WebApiBuilder()
    .RegisterScoped<UsersController>()
    .Build()
    .RunAsync("http://+:5000");
```

The Controllers.Gen source generator:
- Scans the `Controllers/` folder (or `[ApiController]` classes)
- Generates endpoint stubs that resolve non-static controllers from DI and register them

PicoWeb.Gen emits a build-time diagnostic (PWR001) for `app.MapGet/MapPost` handler
return types; it generates no source. DTO serializers are produced by PicoJetson.Gen
from explicit `SerializeToUtf8Bytes<T>()` call sites.

> **Note:** In a project with no controllers that references an application already exporting `EndpointRegistrar` (e.g. an integration test referencing a sample app), Controllers.Gen emits no registrar of its own and `RegisterAll` binds to the referenced app's one — avoiding the CS0436 duplicate-type error and a silent no-op registration.

> **Note:** The controller-based pattern requires PicoJetson.Gen for automatic DTO serialization registration.
> For the MapXX pattern, call `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()` explicitly in your handler.

## Built-in Middleware

### Compression

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

Supports Brotli, Gzip, and Deflate. Auto-selects the best encoding from the client's `Accept-Encoding` header.

### Static Files

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

Serves files from a root directory. Prevents directory traversal. Maps 28 file extensions to MIME types.

### CORS

```csharp
app.Use(async (ctx, next, ct) =>
{
    var corsOptions = new CorsOptions
    {
        AllowedOrigins = ["https://example.com"],
        AllowedMethods = ["GET", "POST"],
        AllowCredentials = true,
    };
    var preflight = CorsHandler.HandlePreflight(ctx.Request, corsOptions);
    if (preflight is not null)
        return preflight;
    var response = await next(ctx, ct);
    // Add CORS response headers
    foreach (var header in CorsHandler.GetResponseHeaders(ctx.Request, corsOptions))
    {
        response.Headers.Add(header.Key, header.Value);
    }
    return response;
});
```

### Cookies & Multipart

```csharp
// Cookie parsing
var cookies = CookieParser.Parse(context.Request.HeaderFields);

// Set-Cookie
var setCookie = new SetCookieBuilder("session", "abc123")
    .Path("/").HttpOnly().Secure().SameSite("Strict").MaxAge(3600)
    .Build();

// Multipart form data
// Limits (MaxPartSizeBytes/MaxTotalSizeBytes) are enforced on both the in-memory
// Body path and the streaming BodyStream path; exceeding one throws InvalidDataException.
var form = await MultipartFormDataParser.ParseAsync(
    context.Request,
    new MultipartFormDataParserOptions
    {
        MaxPartSizeBytes = 64 * 1024 * 1024, // per part (default)
        MaxTotalSizeBytes = 64 * 1024 * 1024, // all parts (default)
        MaxBoundaryLength = 70, // default
    }
);
foreach (var field in form?.Fields ?? [])
    Console.WriteLine($"{field.Name} = {field.Value}");
foreach (var file in form?.Files ?? [])
    Console.WriteLine($"{file.FileName}: {file.ContentType} ({file.Content.Length} bytes)");
```

### Rate Limiting

Two layers: ordered **policy tiers** (one token-bucket store per tier) and the single-bucket middleware.

```csharp
using var policy = RateLimitPolicy.Create("web")
    .Exempt("/api/health")                                  // OR-accumulating path whitelist (segment-boundary prefix)
    .Applies(RateLimitPath.Prefix("/api"))                  // policy scope: must pass this AND not be exempt
    .Tier("trusted",   RateLimitBudget.PerSecond(300, 30), RateLimitKeys.TokenMatch(ownerToken))
    .Tier("anonymous", RateLimitBudget.PerSecond(60, 1),   RateLimitKeys.Not(RateLimitKeys.TokenMatch(ownerToken), "instance"))
    .OnRejected(r => metrics.CountRejection(r.Policy, r.Tier, r.Reason))   // LimitReached | StoreError
    .Build();

app.UseRateLimit(policy);   // register before AuthMiddleware (the pre-auth shield); the host owns disposal
```

Tiers are evaluated in declaration order; a tier applies when its `Key` returns a key (and its `Applies`, if given, passes), and a request that matches no tier passes through untouched. Keys: `Identity` (authenticated user, else the fallback), `RemoteAddress` (peer IP - no port, IPv4-mapped IPv6 normalized), `Header`, `Path`, `Constant`, `TokenMatch` (constant-time, same bearer parsing as the auth side) and `Not(inner, fallback)`. Budgets refill by elapsed time, so `PerMinute(60, 60)` means "60 burst + about 1/s", not 60 at once per minute.

An allowed request gets `X-RateLimit-Limit`/`-Remaining`/`-Reset` and a `RateLimitState` (with the winning `Policy`/`Tier`) in `context.Items`; a rejected one gets `429` + `Retry-After`. A store that throws counts as a rejection (`RateLimitRejectionReason.StoreError`) unless the policy opts in with `FailOpen()`. Policy names are unique per app - a duplicate throws at startup.

```csharp
// Single bucket: the original middleware (one store, one key selector)
var bucket = RateLimitMiddleware.Create(new RateLimitOptions
{
    MaxTokens = 60,
    RefillRate = 1,
    RefillInterval = TimeSpan.FromSeconds(1),   // ~1 token/s, burst 60
    KeySelector = RateLimitKeys.RemoteAddress(),   // a null key shares the "anonymous" bucket
});
app.Use(bucket);
```

## Metrics

Both `TcpNode` and `UdpNode` expose real-time counters:

```csharp
// TCP
var tcpMetrics = tcpNode.GetMetrics();
Console.WriteLine($"Accepted: {tcpMetrics.TotalAccepted}");
Console.WriteLine($"Active: {tcpMetrics.ActiveConnections}");
Console.WriteLine($"Sent: {tcpMetrics.TotalBytesSent}");
Console.WriteLine($"Received: {tcpMetrics.TotalBytesReceived}");

// UDP
var udpMetrics = udpNode.GetMetrics();
Console.WriteLine($"Datagrams sent: {udpMetrics.TotalDatagramsSent}");
Console.WriteLine($"Datagrams received: {udpMetrics.TotalDatagramsReceived}");
Console.WriteLine($"Dropped: {udpMetrics.TotalDatagramsDropped}");
Console.WriteLine($"Sent: {udpMetrics.TotalBytesSent}");
Console.WriteLine($"Received: {udpMetrics.TotalBytesReceived}");
```

The JSON-RPC client (`PicoJsonRpc`) counts rather than logs the stream notifications it
cannot attribute to an open subscription: `JsonRpcClient.DroppedNotifications` (an
`Interlocked` counter, `internal`) records both cases — a chunk naming a stream that is no
longer open, and an uncorrelated chunk while several streams are open. The package takes
**no logging dependency**, so a drop is a number, not a silent loss.

## Projects

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | Core interfaces: `INode`, `ITcpConnectionHandler`, `IUdpDatagramHandler`, fault codes, enums |
| **PicoNode** | net11.0 | `TcpNode` and `UdpNode` — production-grade async socket transports |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`, `HttpRouter` — HTTP/1.1, HTTP/2, WebSocket |
| **PicoJsonRpc** | net11.0 | JSON-RPC 2.0 protocol core: `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`, `WebRouter`, middleware, static files, compression, CORS, DI |
| **PicoNode.Web.Session.Abs** | net11.0 | Session abstractions: `ISession`, `ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — thin host wiring `WebApp` to `TcpNode` |

## Samples

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | Raw TCP/UDP echo server |
| `PicoNode.Samples.Http` | 7003 | HTTP routing with `HttpRouter` |
| `PicoWeb.Samples` | 7004 | Full web app with middleware and DI |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## Building & Testing

```bash
# Build the entire solution
dotnet build PicoNode.slnx -c Release

# Run all tests
dotnet test --solution PicoNode.slnx -c Release

# Run a specific test project
dotnet test --project tests/PicoNode.Http.Tests/PicoNode.Http.Tests.csproj -c Release

# AOT publish check (publishes tests/PicoWeb.AotVerify and runs it; -RuntimeIdentifier is optional)
pwsh ./scripts/test-aot-publish.ps1 -RuntimeIdentifier win-x64
```

## Benchmarks

Microbenchmarks are provided via [PicoBench](https://github.com/PicoHex/PicoBench):

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

Benchmarks cover HTTP parsing, router dispatch (hit/miss/405), full pipeline, and localhost round-trips.

`tests/PicoNode.PerfHarness` is the regression gate rather than a benchmark: a floor on echo round trips
per second and an allocation ceiling of **64 B per 4 KiB echo round trip**, both with measured head-room,
run in CI and in the release gate. A per-message allocation that creeps back fails the build instead of
reaching production.

## Requirements

- **.NET 11.0+** (all seven packages: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (optional): PicoDI, PicoLog, PicoCfg

## License

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — layered networking for .NET
</p>
