<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> 生のTCP/UDPソケットから本格的なHTTP Webフレームワークまでをカバーする、.NET向けのレイヤ化されたAOTネイティブなネットワーキングスタック

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | [简体中文](README.zh.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [Español](README.es.md) | [Français](README.fr.md) | **日本語** | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | [Русский](README.ru.md)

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

## PicoNodeの特長

| 機能 | PicoNode | ASP.NET Core |
|---------|----------|-------------|
| **依存モデル** | Microsoft フレームワーク依存なし（PicoHex ネイティブ ライブラリのみ）。レイヤを選択して組み合わせ可能 | `Microsoft.AspNetCore.App` フレームワーク参照 |
| **リクエスト解析** | Spanベースのストリーミング、ゼロコピー `System.IO.Pipelines` | 文字列ベース + `IO.Pipelines` アダプタ |
| **HTTP/2** | インラインHPACKデコーダ、フレームレベル制御 | Kestrel経由で透過的。低レベルアクセスは限定 |
| **AOT対応** | ✅ ネイティブ — 全net11.0ライブラリで対応 | ⚠️ トリミングが必要 |
| **DI / ログ / 設定** | PicoDI + PicoLog + PicoCfg (PicoHexネイティブ) | Microsoft.Extensions.* |
| **WebSocket** | RFC 6455 フレームコーデック + メッセージハンドラ抽象化 | ミドルウェア経由で透過的 |
| **コード行数** | C# 26,585 行（`src/` 配下 179 ファイル、`bin/`/`obj/` を除く） | このリポジトリでは未計測 |

> **設計方針:** PicoNodeはアロケーション効率とAOT互換性を優先します。ホットパスデリゲートでの`ValueTask`、ArrayPoolベースのバッファ管理、オプショナルデリゲート（強制アロケーションなし）は意図的なトレードオフであり、トランスポート層をコンパクトで予測可能な状態に保ちます。

### PicoHexエコシステム

PicoNodeはPicoHexファミリーの一員であり、以下のライブラリとネイティブ統合します:

| ライブラリ | 目的 | NuGet |
|---------|---------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | リフレクションゼロのコンパイル時DI | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | AOTセーフな構造化ロギング | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | ソース生成による設定バインディング | `PicoCfg.Abs` |

```
PicoNode.Abs        コアインターフェース                             (net11.0, 依存ゼロ)
    ↓
PicoNode            TCP & UDP トランスポート + ILogger                 (net11.0)
    ↓
PicoNode.Http       HTTP/1.1 + HTTP/2 + WebSocket                      (net11.0)
    ↓
PicoNode.Web        Webフレームワーク + PicoDI ISvcContainer           (net11.0)
    ↓
PicoWeb             即時実行可能なWebサーバー + PicoCfg                 (net11.0)
PicoJsonRpc           JSON-RPC 2.0 / stdio（NDJSON）                 (net11.0)
```

## クイックスタート

### インストール

```bash
dotnet add package PicoNode
```

> `PicoNode`をインストールするとTCP/UDPトランスポートが導入されます。上位レイヤを使用するには`PicoNode.Http`または`PicoNode.Web`を参照してください。

### パッケージアーキテクチャ

PicoNodeはレイヤ化されたNuGetパッケージとして提供されます。必要な抽象化レベルを正確に選択してください:

| パッケージ | インストールのタイミング | 含まれるもの |
|---------|--------------|-------------|
| **PicoWeb** | 即時実行可能なWebサーバーが必要な場合 | WebServer + WebApp + HTTP + TCP (すべて推移的に含む) |
| **PicoNode.Web** | ホスティングなしでWebフレームワークが必要な場合 | WebApp、ルーティング、ミドルウェア、静的ファイル、DI |
| **PicoNode.Web.Session.Abs** | セッションストアを実装する場合 | `ISession` / `ISessionStore` — `PicoNode.Web` が利用するセッション抽象化 |
| **PicoNode.Http** | 生のHTTPプロトコル処理が必要な場合 | HTTP/1.1 + HTTP/2 + WebSocket、HttpRouter |
| **PicoJsonRpc** | 子プロセスとJSON-RPC 2.0で通信する場合 | `NdjsonFramer`、`JsonRpcClient`、`ProcessLifecycle` |
| **PicoNode** | 生のTCP/UDPトランスポートが必要な場合 | TcpNode、UdpNode、ソケットライフサイクル、メトリクス |
| **PicoNode.Abs** | ハンドラや拡張機能を書く場合 | INode、ITcpConnectionHandler、コアコントラクト |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### TCPエコーサーバー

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

### HTTPサーバー (低レベル)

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

### Webアプリケーション (DIファースト + デリゲート)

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

### Webアプリケーション (コントローラーベース)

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

PicoNodeは2つの設定モードをサポートします:

### コードファースト (インライン)

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### PicoCfgバインディング (AOTセーフ、ソース生成)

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

### 実行時リロード

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### 主要オプション

#### TcpNodeOptions

| オプション | デフォルト | 説明 |
|--------|---------|-------------|
| `Endpoint` | *(必須)* | バインドするローカルエンドポイント |
| `ConnectionHandler` | *(必須)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | 最大同時接続数 |
| `IdleTimeout` | 2分 | アイドル接続が閉じられるまでの時間 |
| `DrainTimeout` | 5秒 | シャットダウン時の猶予期間 |
| `SslOptions` | `null` | TLS/SSL設定 |
| `NoDelay` | `true` | TCP_NODELAY (Nagle無効) |
| `Logger` | `null` | 構造化診断用の PicoLog `ILogger` |

#### UdpNodeOptions

| オプション | デフォルト | 説明 |
|--------|---------|-------------|
| `Endpoint` | *(必須)* | バインドするローカルエンドポイント |
| `DatagramHandler` | *(必須)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | データグラムワーカーの並列数 |
| `DatagramQueueCapacity` | 1024 | ワーカーあたりのキュー深度 |
| `QueueOverflowMode` | `DropNewest` | キュー満杯時の動作 |
| `Logger` | `null` | PicoLog `ILogger` |

#### HttpConnectionHandlerOptions

| オプション | デフォルト | 説明 |
|--------|---------|-------------|
| `RequestHandler` | *(必須)* | HttpRequestHandler デリゲート |
| `ServerHeader` | `null` | `Server` ヘッダーの値 |
| `MaxRequestBytes` | 8192 | リクエストの最大サイズ（バイト） |
| `MaxRequestBodySize` | 67108864 (64 MB) | リクエストボディの最大サイズ（バイト） |
| `StreamingResponseBufferSize` | 4096 | ストリーミング応答ボディのバッファサイズ |
| `RequestTimeout` | 30 秒 | 完全なリクエストを受信する最大時間 |
| `WebSocketMessageHandler` | `null` | WebSocket メッセージハンドラー |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | WebSocket メッセージ再結合後の最大サイズ |
| `Logger` | `null` | PicoLog `ILogger` |

## ロギング

PicoNodeは構造化診断にPicoLogを使用します。致命的でないエラーはすべて操作コンテキストとともに記録されます:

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

**障害コード別のログレベル:**
- `Error`: StartFailed、StopFailed、AcceptFailed、ReceiveFailed、SendFailed、HandlerFailed、DatagramReceiveFailed、DatagramHandlerFailed
- `Warning`: SessionRejected、DatagramDropped
- `Debug`: TlsFailed、クリーンアップ中のソケットシャットダウン (ベストエフォート操作)

## 依存性注入

PicoNode.Web は構築時に `ISvcContainer` を必要とします（DIファースト）。スコープはリクエストごとに自動生成されます。

### ハンドラー内での手動 DI 解決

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

### デリゲートによる自動パラメータ注入

ハンドラーパラメータは自動的に解決されます（`using PicoNode.Web;` が必要）：
- `WebContext` → 現在のコンテキスト
- `CancellationToken` → リクエストのキャンセルトークン
- 登録済みサービス → DIスコープから解決

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### AOT互換のシリアライゼーション

PicoJetsonソースジェネレーターはコンパイル時に実行されます。ハンドラーはジェネレーターを起動するため、ユーザーコード内で `SerializeToUtf8Bytes<T>()` を直接呼び出す必要があります：

```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder（便利版）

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

### WebApiBuilder + コントローラー（三段階のエンドポイント登録）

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

Controllers.Gen ソースジェネレーター：
- `Controllers/` フォルダ（または `[ApiController]` クラス）をスキャン
- DI から非 static コントローラーを解決するエンドポイントスタブを生成して登録

PicoWeb.Gen は `app.MapGet/MapPost` ハンドラーの戻り値型に対するビルド時診断
（PWR001）を出力し、ソースコードは生成しません。DTO シリアライザーは、
明示的な `SerializeToUtf8Bytes<T>()` 呼び出しから PicoJetson.Gen が生成します。

> **注意：** 自身にコントローラーがなく、すでに `EndpointRegistrar` を公開しているアプリ（例：サンプルアプリを参照する統合テスト）を参照する場合、Controllers.Gen は登録器を生成せず、`RegisterAll` は参照先アプリの登録器にバインドされます（CS0436 の重複型エラーと無言の空登録を回避）。

> **注意：** コントローラーベースのパターンでは DTO の自動シリアライゼーション登録に PicoJetson.Gen が必要です。
> MapXX パターンでは、ハンドラー内で `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()` を明示的に呼び出してください。
## 組み込みミドルウェア

### 圧縮

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

Brotli、Gzip、Deflateをサポート。クライアントの `Accept-Encoding` ヘッダーから最適なエンコーディングを自動選択します。

### 静的ファイル

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

ルートディレクトリからファイルを配信します。ディレクトリトラバーサルを防止します。28個のファイル拡張子をMIMEタイプにマッピングします。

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

### Cookieとマルチパート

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

### レート制限

2 つの層があります。順序付きの**ポリシー階層**（階層ごとに 1 つのトークンバケット store）と、従来の単一バケットのミドルウェアです。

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

階層は宣言順に評価されます。その `Key` がキーを返し（`Applies` があればそれが真で）ある階層に一致し、どの階層にも一致しないリクエストはそのまま通ります。キー: `Identity`（認証済みユーザー、なければフォールバック）、`RemoteAddress`（ピア IP - ポートを含まず、IPv4-mapped IPv6 は正規化）、`Header`、`Path`、`Constant`、`TokenMatch`（定数時間比較、認証側と同じ bearer 解析）、`Not(inner, fallback)`。バケットは経過時間に比例して補充されるため、`PerMinute(60, 60)` は「バースト 60 + 約 1/s」であり、1 分ごとに 60 を一度に補給する意味ではありません。

許可されたリクエストには `X-RateLimit-Limit`/`-Remaining`/`-Reset` が付き、`context.Items` に `RateLimitState`（命中した `Policy`/`Tier` を含む）が入ります。拒否された場合は `429` + `Retry-After` です。store が例外を投げた場合は拒否として扱われ（`RateLimitRejectionReason.StoreError`）、ポリシーが `FailOpen()` を明示しない限りそうなります。ポリシー名はアプリごとに一意で、重複は起動時に例外になります。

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

## メトリクス

`TcpNode` と `UdpNode` はどちらもリアルタイムカウンターを公開します:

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

## プロジェクト

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | コアインターフェース：`INode`、`ITcpConnectionHandler`、`IUdpDatagramHandler`、フォルトコード、列挙型 |
| **PicoNode** | net11.0 | `TcpNode` と `UdpNode` — 本番品質の非同期ソケットトランスポート |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`、`HttpRouter` — HTTP/1.1、HTTP/2、WebSocket |
| **PicoJsonRpc** | net11.0 | JSON-RPC 2.0 プロトコルコア: `NdjsonFramer`、`JsonRpcClient`、`ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`、`WebRouter`、ミドルウェア、静的ファイル、圧縮、CORS、DI |
| **PicoNode.Web.Session.Abs** | net11.0 | セッション抽象化: `ISession`、`ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — `WebApp` を `TcpNode` に接続する軽量ホスト |

## サンプル

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | 生のTCP/UDPエコーサーバー |
| `PicoNode.Samples.Http` | 7003 | `HttpRouter` によるHTTPルーティング |
| `PicoWeb.Samples` | 7004 | ミドルウェアとDIを備えた本格的なWebアプリ |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## ビルドとテスト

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

## ベンチマーク

マイクロベンチマークは [PicoBench](https://github.com/PicoHex/PicoBench) 経由で提供されています：

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

ベンチマークは HTTP パース、ルーターのディスパッチ（ヒット/ミス/405）、フルパイプライン、localhost のラウンドトリップをカバーします。

`tests/PicoNode.PerfHarness` はベンチマークではなく回帰ゲートです。echo の 1 秒あたり往復回数に下限を、
4 KiB echo 往復あたりのアロケーションに **64 B の上限**を設定し、いずれも実測の余裕を持たせています。
CI とリリースゲートで実行され、メッセージあたりのアロケーションが再発すれば、生産環境に届く前にビルドが
失敗します。

## 要件

- **.NET 11.0+** (7 パッケージすべて: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (オプション): PicoDI, PicoLog, PicoCfg

## ライセンス

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — .NETのためのレイヤードネットワーキング
</p>
