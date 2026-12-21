<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> 一個分層式的 AOT 原生 .NET 網路堆疊 — 從原始 TCP/UDP 通訊端到功能完整的 HTTP 網頁框架。

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | [简体中文](README.zh.md) | **繁體中文** | [Deutsch](README.de.md) | [Español](README.es.md) | [Français](README.fr.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | [Русский](README.ru.md)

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

## 為什麼選擇 PicoNode？

| 特性 | PicoNode | ASP.NET Core |
|---------|----------|-------------|
| **相依模型** | 無 Microsoft 框架相依（僅 PicoHex 原生程式庫）；隨選分層使用 | 需要 `Microsoft.AspNetCore.App` 架構參考 |
| **請求解析** | Span 基礎的串流處理，零複製 `System.IO.Pipelines` | 字串基礎搭配 `IO.Pipelines` 配接器 |
| **HTTP/2** | 內建 HPACK 解碼器，框架層級控制 | 透過 Kestrel 透明處理；低階存取有限 |
| **AOT 支援** | ✅ 原生支援 — 所有 net11.0 程式庫 | ⚠️ 需要修剪（trimming） |
| **DI / 紀錄 / 設定** | PicoDI + PicoLog + PicoCfg（PicoHex 原生） | Microsoft.Extensions.* |
| **WebSocket** | RFC 6455 框架編解碼器，訊息處理器抽象 | 透過中介軟體透明處理 |
| **程式碼行數** | C# 26,585 行（`src/` 下 179 個檔案，不含 `bin/`/`obj/`） | 本儲存庫未測量 |

> **設計優先順序：** PicoNode 優先考量配置效率和 AOT 相容性。熱路徑委派使用 `ValueTask`、ArrayPool 基礎的緩衝區管理，以及可選委派（無強迫配置）都是經過審慎權衡的取捨 — 它們讓傳輸層保持精簡且可預測。

### PicoHex 生態系

PicoNode 是 PicoHex 家族的一員，並與以下專案原生整合：

| 程式庫 | 用途 | NuGet |
|---------|---------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | 零反射的編譯時期 DI | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | 具結構化紀錄且具 AOT 安全性 | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | 原始碼產生的設定檔繫結 | `PicoCfg.Abs` |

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
PicoJsonRpc           JSON-RPC 2.0 / stdio（NDJSON）                 (net11.0)
```

## 快速入門

### 安裝

```bash
dotnet add package PicoNode
```

> 安裝 `PicoNode` 會一併引入 TCP/UDP 傳輸功能。如需更高層的抽象，請參考 `PicoNode.Http` 或 `PicoNode.Web`。

### 套件架構

PicoNode 以分層 NuGet 套件形式提供。選擇您需要的抽象層級：

| 套件 | 安裝時機… | 包含內容 |
|---------|--------------|-------------|
| **PicoWeb** | 想要一個可直接執行的網頁伺服器 | WebServer + WebApp + HTTP + TCP（全部傳遞相依） |
| **PicoNode.Web** | 想要網頁框架但不需要主機 | WebApp、路由、中介軟體、靜態檔案、DI |
| **PicoNode.Web.Session.Abs** | 正在撰寫工作階段存放區 | `ISession` / `ISessionStore` — `PicoNode.Web` 使用的工作階段抽象 |
| **PicoNode.Http** | 想要原始 HTTP 協定處理 | HTTP/1.1 + HTTP/2 + WebSocket、HttpRouter |
| **PicoJsonRpc** | 與子行程以 JSON-RPC 2.0 通訊 | `NdjsonFramer`、`JsonRpcClient`、`ProcessLifecycle` |
| **PicoNode** | 想要原始 TCP/UDP 傳輸 | TcpNode、UdpNode、通訊端生命週期、度量 |
| **PicoNode.Abs** | 正在撰寫處理器或擴充功能 | INode、ITcpConnectionHandler、核心合約 |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### TCP 回聲伺服器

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

### HTTP 伺服器（低階）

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

### 網頁應用程式（DI 優先 + 委派）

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

### 網頁應用程式（控制器式）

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
## 設定

PicoNode 支援兩種設定模式：

### 程式碼優先（內嵌）

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### PicoCfg 繫結（AOT 安全，原始碼產生）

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

### 執行時期重新載入

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### 主要選項

#### TcpNodeOptions

| 選項 | 預設值 | 說明 |
|--------|---------|-------------|
| `Endpoint` | *(必填)* | 要繫結的本機端點 |
| `ConnectionHandler` | *(必填)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | 最大同時連線數 |
| `IdleTimeout` | 2 分鐘 | 閒置連線關閉前的等待時間 |
| `DrainTimeout` | 5 秒 | 關機時的緩衝期間 |
| `SslOptions` | `null` | TLS/SSL 設定 |
| `NoDelay` | `true` | TCP_NODELAY（停用 Nagle 演算法） |
| `Logger` | `null` | 用於結構化診斷的 PicoLog `ILogger` |

#### UdpNodeOptions

| 選項 | 預設值 | 說明 |
|--------|---------|-------------|
| `Endpoint` | *(必填)* | 要繫結的本機端點 |
| `DatagramHandler` | *(必填)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | 並行資料包工作者數量 |
| `DatagramQueueCapacity` | 1024 | 每個工作者的佇列深度 |
| `QueueOverflowMode` | `DropNewest` | 佇列滿載時的行為 |
| `Logger` | `null` | PicoLog `ILogger` |

#### HttpConnectionHandlerOptions

| 選項 | 預設值 | 說明 |
|--------|---------|-------------|
| `RequestHandler` | *(必填)* | HttpRequestHandler 委派 |
| `ServerHeader` | `null` | `Server` 標頭的值 |
| `MaxRequestBytes` | 8192 | 最大請求大小（位元組） |
| `MaxRequestBodySize` | 67108864 (64 MB) | 最大請求主體大小（位元組） |
| `StreamingResponseBufferSize` | 4096 | 串流回應主體緩衝區大小 |
| `RequestTimeout` | 30 秒 | 接收完整請求的最長時間 |
| `WebSocketMessageHandler` | `null` | WebSocket 訊息處理常式 |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | WebSocket 訊息重組後的最大大小 |
| `Logger` | `null` | PicoLog `ILogger` |

## 紀錄

PicoNode 使用 PicoLog 進行結構化診斷。所有非致命錯誤都會附帶操作上下文進行紀錄：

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

**依錯誤碼的紀錄層級：**
- `Error`：StartFailed、StopFailed、AcceptFailed、ReceiveFailed、SendFailed、HandlerFailed、DatagramReceiveFailed、DatagramHandlerFailed
- `Warning`：SessionRejected、DatagramDropped
- `Debug`：TlsFailed、清理期間的通訊端關閉（盡力而為的操作）

## 相依性注入

PicoNode.Web 在建構時需要 `ISvcContainer`（DI 優先）。作用域會按請求自動建立。

### 在處理器中手動解析 DI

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

### 透過委派自動參數注入

處理器參數會自動解析（需要 `using PicoNode.Web;`）：
- `WebContext` → 目前內容
- `CancellationToken` → 請求取消權杖
- 任何已註冊的服務 → 從 DI 作用域解析

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### AOT 相容的序列化

PicoJetson 原始碼產生器在編譯期執行。處理器必須在使用者程式碼中直接呼叫 `SerializeToUtf8Bytes<T>()` 才能觸發產生器：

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

### WebApiBuilder + 控制器（三階段端點註冊）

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

Controllers.Gen 原始碼產生器：
- 掃描 `Controllers/` 資料夾（或 `[ApiController]` 類別）
- 產生從 DI 解析非 static 控制器並完成註冊的端點存根

PicoWeb.Gen 針對 `app.MapGet/MapPost` 處理常式的傳回型別輸出建置期診斷（PWR001），
不產生任何原始碼。DTO 序列化器由 PicoJetson.Gen 根據明確的
`SerializeToUtf8Bytes<T>()` 呼叫產生。

> **注意：** 若專案本身沒有控制器，又引用了已匯出 `EndpointRegistrar` 的應用程式（例如整合測試引用範例應用程式），Controllers.Gen 不會發射註冊器，`RegisterAll` 會綁定到被引用應用程式的註冊器——避免 CS0436 重複型別錯誤與靜默空註冊。

> **注意：** 基於控制器的模式需要 PicoJetson.Gen 來自動註冊 DTO 序列化。
> 對於 MapXX 模式，請在處理器中明確呼叫 `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()`。
## 內建中介軟體

### 壓縮

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

支援 Brotli、Gzip 和 Deflate。會自動從用戶端的 `Accept-Encoding` 標頭中選擇最佳的編碼方式。

### 靜態檔案

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

從根目錄提供檔案服務。防止目錄遍歷攻擊。將 28 種副檔名對應至 MIME 類型。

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

### Cookie 與多部分表單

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

兩層：有序的**策略檔**（每檔一個權杖桶 store）與傳統的單桶中介軟體。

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

檔依宣告順序求值；某檔在其 `Key` 回傳鍵（且 `Applies` 若存在則為真）時生效，任何檔都不匹配的請求原樣放行。鍵選擇器：`Identity`（已驗證使用者，否則用回退值）、`RemoteAddress`（對端 IP —— 不含埠，IPv4-mapped IPv6 正規化）、`Header`、`Path`、`Constant`、`TokenMatch`（常量時間比較，與驗證側同一套 bearer 解析）以及 `Not(inner, fallback)`。預算依經過時間平滑回填，所以 `PerMinute(60, 60)` 是「突發 60 + 約 1/s」，不是每分鐘一次性給 60。

放行的請求帶上 `X-RateLimit-Limit`/`-Remaining`/`-Reset`，並在 `context.Items` 裡放入 `RateLimitState`（含命中的 `Policy`/`Tier`）；被拒絕的請求回傳 `429` + `Retry-After`。store 拋例外時按拒絕處理（`RateLimitRejectionReason.StoreError`），除非策略明確開啟 `FailOpen()`。策略名在每個應用內唯一——重名會在啟動期拋例外。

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

## 度量

`TcpNode` 和 `UdpNode` 都公開即時計數器：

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

## 專案

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | 核心介面：`INode`、`ITcpConnectionHandler`、`IUdpDatagramHandler`、故障碼、列舉 |
| **PicoNode** | net11.0 | `TcpNode` 與 `UdpNode` — 生產級非同步 socket 傳輸 |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`、`HttpRouter` — HTTP/1.1、HTTP/2、WebSocket |
| **PicoJsonRpc** | net11.0 | JSON-RPC 2.0 協定核心：`NdjsonFramer`、`JsonRpcClient`、`ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`、`WebRouter`、中介軟體、靜態檔案、壓縮、CORS、DI |
| **PicoNode.Web.Session.Abs** | net11.0 | 工作階段抽象：`ISession`、`ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — 將 `WebApp` 接到 `TcpNode` 的輕量主機 |

## 範例

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | 原始 TCP/UDP 回聲伺服器 |
| `PicoNode.Samples.Http` | 7003 | 以 `HttpRouter` 進行 HTTP 路由 |
| `PicoWeb.Samples` | 7004 | 具中介軟體與 DI 的完整網頁應用 |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## 建置與測試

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

## 基準測試

微基準測試透過 [PicoBench](https://github.com/PicoHex/PicoBench) 提供：

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

基準涵蓋 HTTP 解析、路由器分發（命中/未命中/405）、完整管線以及 localhost 往返。

`tests/PicoNode.PerfHarness` 是回歸閘門而非基準測試：它為 echo 每秒往返次數設下限，並為每次 4 KiB
echo 往返的配置設 **64 B 上限**，兩者皆帶實測餘量，在 CI 與發佈閘門中執行。若每次訊息的配置重新出現，
建置會失敗，而不是流到生產。

## 需求

- **.NET 11.0+** (全部七個套件: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (選用): PicoDI, PicoLog, PicoCfg

## 授權條款

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — 面向 .NET 的分層網路
</p>
