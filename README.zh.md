<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> 分层式、原生 AOT 的 .NET 网络栈 — 从裸 TCP/UDP 套接字到功能完备的 HTTP Web 框架。

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | **简体中文** | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [Español](README.es.md) | [Français](README.fr.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | [Русский](README.ru.md)

```
┌─────────────────────────────────────────────────────────────┐
│  PicoNode：面向 .NET 的分层式网络框架                           │
│  ✓ 基于异步 I/O 的裸 TCP/UDP 套接字传输层                      │
│  ✓ 支持 HTTP/1.1 + HTTP/2 + WebSocket 协议                    │
│  ✓ 包含中间件、路由、静态文件的 Web 框架                        │
│  ✓ 集成 PicoHex 生态（PicoDI / PicoLog / PicoCfg）             │
│  ✓ 所有 net11.0 层均兼容原生 AOT                              │
│  ✓ 最小化运行时依赖                                           │
└─────────────────────────────────────────────────────────────┘
```

## 为什么选择 PicoNode？

| 特性 | PicoNode | ASP.NET Core |
|---------|----------|-------------|
| **依赖模型** | 无 Microsoft 框架依赖（仅 PicoHex 原生库）；分层按需选用 | `Microsoft.AspNetCore.App` 框架引用 |
| **请求解析** | 基于 Span 的流式解析，`System.IO.Pipelines` 零拷贝 | 基于字符串，`IO.Pipelines` 适配器 |
| **HTTP/2** | 内联 HPACK 解码器，帧级控制 | 通过 Kestrel 透明处理；底层访问能力有限 |
| **AOT 支持** | ✅ 原生支持 — 所有 net11.0 库 | ⚠️ 需要裁剪 |
| **DI / 日志 / 配置** | PicoDI + PicoLog + PicoCfg（PicoHex 原生） | Microsoft.Extensions.* |
| **WebSocket** | RFC 6455 帧编码器加消息处理器抽象 | 通过中间件透明处理 |
| **代码行数** | C# 26,585 行（`src/` 下 179 个文件，不含 `bin/`/`obj/`） | 本仓库未测量 |

> **设计原则：** PicoNode 优先考虑分配效率和 AOT 兼容性。热路径委托使用 `ValueTask`，基于 ArrayPool 的缓冲区管理，可选委托（无强制分配）— 这些都是有意为之的权衡，旨在保持传输层紧凑且可预测。

### PicoHex 生态

PicoNode 是 PicoHex 家族的一员，原生集成以下库：

| 库 | 用途 | NuGet |
|---------|---------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | 零反射编译时 DI | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | AOT 安全的结构化日志 | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | 源代码生成的配置绑定 | `PicoCfg.Abs` |

```
PicoNode.Abs        核心接口                                           (net11.0, zero deps)
    ↓
PicoNode             TCP & UDP 传输层 + ILogger                        (net11.0)
    ↓
PicoNode.Http        HTTP/1.1 + HTTP/2 + WebSocket                     (net11.0)
    ↓
PicoNode.Web         Web 框架 + PicoDI ISvcContainer                   (net11.0)
    ↓
PicoWeb              开箱即用的 Web 服务器 + PicoCfg                     (net11.0)
PicoJsonRpc           JSON-RPC 2.0 / stdio（NDJSON）                 (net11.0)
```

## 快速开始

### 安装

```bash
dotnet add package PicoNode
```

> 安装 `PicoNode` 将引入 TCP/UDP 传输层。需要更上层功能时，请引用 `PicoNode.Http` 或 `PicoNode.Web`。

### 包结构

PicoNode 以分层 NuGet 包的形式发布。按需选择你需要的抽象层级：

| 包 | 何时安装 | 包含内容 |
|---------|--------------|-------------|
| **PicoWeb** | 你想要一个开箱即用的 Web 服务器 | WebServer + WebApp + HTTP + TCP（全部传递依赖） |
| **PicoNode.Web** | 你想要 Web 框架但不需托管层 | WebApp、路由、中间件、静态文件、DI |
| **PicoNode.Web.Session.Abs** | 你在编写会话存储 | `ISession` / `ISessionStore` — `PicoNode.Web` 使用的会话抽象 |
| **PicoNode.Http** | 你想要原生 HTTP 协议处理 | HTTP/1.1 + HTTP/2 + WebSocket、HttpRouter |
| **PicoJsonRpc** | 与子进程进行 JSON-RPC 2.0 通信 | `NdjsonFramer`、`JsonRpcClient`、`ProcessLifecycle` |
| **PicoNode** | 你想要裸 TCP/UDP 传输层 | TcpNode、UdpNode、套接字生命周期、指标 |
| **PicoNode.Abs** | 你在编写处理器或扩展 | INode、ITcpConnectionHandler、核心契约 |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### TCP 回显服务器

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

### HTTP 服务器（底层）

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

### Web 应用（DI 优先 + 委托）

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

### Web 应用（基于控制器）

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
## 配置

PicoNode 支持两种配置模式：

### 代码优先（内联）

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### PicoCfg 绑定（AOT 安全，源代码生成）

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

### 运行时重载

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### 关键选项

#### TcpNodeOptions

| 选项 | 默认值 | 说明 |
|--------|---------|-------------|
| `Endpoint` | *（必填）* | 要绑定的本地端点 |
| `ConnectionHandler` | *（必填）* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | 最大并发连接数 |
| `IdleTimeout` | 2 分钟 | 空闲连接关闭前的等待时间 |
| `DrainTimeout` | 5 秒 | 关闭时的宽限期 |
| `SslOptions` | `null` | TLS/SSL 配置 |
| `NoDelay` | `true` | TCP_NODELAY（禁用 Nagle 算法） |
| `Logger` | `null` | 用于结构化诊断的 PicoLog `ILogger` |

#### UdpNodeOptions

| 选项 | 默认值 | 说明 |
|--------|---------|-------------|
| `Endpoint` | *（必填）* | 要绑定的本地端点 |
| `DatagramHandler` | *（必填）* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | 并发数据报工作线程数 |
| `DatagramQueueCapacity` | 1024 | 每个工作线程的队列深度 |
| `QueueOverflowMode` | `DropNewest` | 队列满时的处理策略 |
| `Logger` | `null` | PicoLog `ILogger` |

#### HttpConnectionHandlerOptions

| 选项 | 默认值 | 说明 |
|--------|---------|-------------|
| `RequestHandler` | *（必填）* | HttpRequestHandler 委托 |
| `ServerHeader` | `null` | `Server` 响应头的值 |
| `MaxRequestBytes` | 8192 | 最大请求大小（字节） |
| `MaxRequestBodySize` | 67108864 (64 MB) | 最大请求体大小（字节） |
| `StreamingResponseBufferSize` | 4096 | 流式响应体缓冲区大小 |
| `RequestTimeout` | 30 秒 | 接收完整请求的最长时间 |
| `WebSocketMessageHandler` | `null` | WebSocket 消息处理器 |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | WebSocket 消息重组后的最大大小 |
| `Logger` | `null` | PicoLog `ILogger` |

## 日志

PicoNode 使用 PicoLog 进行结构化诊断。所有非致命错误都会附带操作上下文进行记录：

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

**按错误码划分的日志级别：**
- `Error`：StartFailed、StopFailed、AcceptFailed、ReceiveFailed、SendFailed、HandlerFailed、DatagramReceiveFailed、DatagramHandlerFailed
- `Warning`：SessionRejected、DatagramDropped
- `Debug`：TlsFailed、清理期间套接字关闭（尽力而为的操作）

## 依赖注入

PicoNode.Web 在构造时需要 `ISvcContainer`（DI 优先）。作用域按请求自动创建。

### 在处理器中手动解析 DI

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

### 通过委托自动参数注入

处理器参数会自动解析（需要 `using PicoNode.Web;`）：
- `WebContext` → 当前上下文
- `CancellationToken` → 请求取消令牌
- 任何已注册的服务 → 从 DI 作用域解析

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### AOT 兼容的序列化

PicoJetson 源生成器在编译期运行。处理器必须在用户代码中直接调用 `SerializeToUtf8Bytes<T>()` 才能触发生成器：

```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder（便捷方式）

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

### WebApiBuilder + 控制器（三阶段端点注册）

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

Controllers.Gen 源生成器：
- 扫描 `Controllers/` 文件夹（或 `[ApiController]` 类）
- 生成从 DI 解析非 static 控制器并完成注册的端点存根

PicoWeb.Gen 针对 `app.MapGet/MapPost` 处理程序的返回类型输出构建期诊断（PWR001），
不生成任何源代码。DTO 序列化器由 PicoJetson.Gen 根据显式的
`SerializeToUtf8Bytes<T>()` 调用生成。

> **注意：** 若工程自身没有控制器，又引用了已导出 `EndpointRegistrar` 的应用（例如集成测试引用示例应用），Controllers.Gen 将不再发射注册器，`RegisterAll` 会绑定到被引用应用的注册器——避免 CS0436 重复类型错误与静默空注册。

> **注意：** 基于控制器的模式需要 PicoJetson.Gen 来自动注册 DTO 序列化。
> 对于 MapXX 模式，请在处理器中显式调用 `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()`。
## 内置中间件

### 压缩

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

支持 Brotli、Gzip 和 Deflate。根据客户端 `Accept-Encoding` 请求头自动选择最佳编码。

### 静态文件

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

从根目录提供文件服务。防止目录遍历。将 28 种文件扩展名映射到 MIME 类型。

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

### Cookies 与 Multipart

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

### 限流

两层：有序的**策略档**（每档一个令牌桶 store）与传统的单桶中间件。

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

档按声明顺序求值；某档在其 `Key` 返回键（且 `Applies` 若存在则为真）时生效，任何档都不匹配的请求原样放行。键选择器：`Identity`（已认证用户，否则用回退值）、`RemoteAddress`（对端 IP —— 不含端口，IPv4-mapped IPv6 归一化）、`Header`、`Path`、`Constant`、`TokenMatch`（常量时间比较，与认证侧同一套 bearer 解析）以及 `Not(inner, fallback)`。预算按经过时间平滑回填，所以 `PerMinute(60, 60)` 是「突发 60 + 约 1/s」，不是每分钟一次性给 60。

放行的请求带上 `X-RateLimit-Limit`/`-Remaining`/`-Reset`，并在 `context.Items` 里放入 `RateLimitState`（含命中的 `Policy`/`Tier`）；被拒绝的请求返回 `429` + `Retry-After`。store 抛异常时按拒绝处理（`RateLimitRejectionReason.StoreError`），除非策略显式开启 `FailOpen()`。策略名在每个应用内唯一——重名会在启动期抛异常。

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

## 指标

`TcpNode` 和 `UdpNode` 都暴露实时计数器：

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

## 项目

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | 核心接口：`INode`、`ITcpConnectionHandler`、`IUdpDatagramHandler`、故障码、枚举 |
| **PicoNode** | net11.0 | `TcpNode` 与 `UdpNode` — 生产级异步 socket 传输 |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`、`HttpRouter` — HTTP/1.1、HTTP/2、WebSocket |
| **PicoJsonRpc** | net11.0 | JSON-RPC 2.0 协议核心：`NdjsonFramer`、`JsonRpcClient`、`ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`、`WebRouter`、中间件、静态文件、压缩、CORS、DI |
| **PicoNode.Web.Session.Abs** | net11.0 | 会话抽象：`ISession`、`ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — 将 `WebApp` 接入 `TcpNode` 的轻量宿主 |

## 示例

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | 原始 TCP/UDP 回显服务器 |
| `PicoNode.Samples.Http` | 7003 | 使用 `HttpRouter` 的 HTTP 路由 |
| `PicoWeb.Samples` | 7004 | 带中间件和 DI 的完整 Web 应用 |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## 构建与测试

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

## 基准测试

微基准测试通过 [PicoBench](https://github.com/PicoHex/PicoBench) 提供：

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

基准覆盖 HTTP 解析、路由器分发（命中/未命中/405）、完整流水线以及 localhost 往返。

`tests/PicoNode.PerfHarness` 是回归门禁而不是基准测试：它给 echo 每秒往返次数设下限，并给每次 4 KiB
echo 往返的分配设 **64 B 上限**，两者都带实测余量，在 CI 与发布门禁中运行。若每次消息的分配重新出现，
构建会失败，而不是流到生产。

## 要求

- **.NET 11.0+** (全部七个包: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (可选): PicoDI, PicoLog, PicoCfg

## 许可证

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — 面向 .NET 的分层网络
</p>
