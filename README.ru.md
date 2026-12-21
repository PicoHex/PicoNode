<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> Многоуровневый AOT-совместимый сетевой стек для .NET — от сырых TCP/UDP сокетов до полнофункционального HTTP веб-фреймворка.

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | [简体中文](README.zh.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [Español](README.es.md) | [Français](README.fr.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | **Русский**

```
┌─────────────────────────────────────────────────────────────┐
│  PicoNode: многоуровневый сетевой стек для .NET             │
│  ✓ Сырые TCP/UDP транспорты с асинхронным вводом-выводом   │
│  ✓ Протоколы HTTP/1.1 + HTTP/2 + WebSocket                  │
│  ✓ Веб-фреймворк с middleware, маршрутизацией, статикой     │
│  ✓ Интеграция с экосистемой PicoHex (PicoDI/PicoLog/PicoCfg)│
│  ✓ Нативная AOT-совместимость на всех уровнях net11.0       │
│  ✓ Минимальные зависимости времени выполнения               │
└─────────────────────────────────────────────────────────────┘
```

## Почему PicoNode?

| Возможность | PicoNode | ASP.NET Core |
|-------------|----------|-------------|
| **Модель зависимостей** | Без зависимостей от фреймворка Microsoft (только нативные библиотеки PicoHex); выбирай уровень | Ссылка на `Microsoft.AspNetCore.App` |
| **Разбор запросов** | Потоковый на основе Span, zero-copy `System.IO.Pipelines` | Строковый с адаптером `IO.Pipelines` |
| **HTTP/2** | Встроенный HPACK-декодер, управление на уровне фреймов | Прозрачно через Kestrel; ограниченный низкоуровневый доступ |
| **AOT-поддержка** | ✅ Нативно — все библиотеки net11.0 | ⚠️ Требует trimming |
| **DI / Логирование / Конфиг** | PicoDI + PicoLog + PicoCfg (родные PicoHex) | Microsoft.Extensions.* |
| **WebSocket** | Кодек фреймов RFC 6455 с абстракцией обработчика сообщений | Прозрачно через middleware |
| **Строк кода** | 26 585 строк C# (179 файлов в `src/`, без `bin/`/`obj/`) | в этом репозитории не измеряется |

> **Приоритет дизайна:** PicoNode ставит во главу угла эффективность выделения памяти и AOT-совместимость. `ValueTask` в горячих делегатах, управление буферами через ArrayPool и опциональные делегаты (без принудительных аллокаций) — это осознанные компромиссы, которые делают транспортный уровень компактным и предсказуемым.

### Экосистема PicoHex

PicoNode — часть семейства PicoHex и нативно интегрируется с:

| Библиотека | Назначение | NuGet |
|------------|-----------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | Компиля-time DI без рефлексии | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | Структурированное логирование с AOT-безопасностью | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | Привязка конфигурации через source generation | `PicoCfg.Abs` |

```
PicoNode.Abs        Базовые интерфейсы                                (net11.0, zero deps)
    ↓
PicoNode             TCP и UDP транспорты + ILogger                    (net11.0)
    ↓
PicoNode.Http        HTTP/1.1 + HTTP/2 + WebSocket                     (net11.0)
    ↓
PicoNode.Web         Веб-фреймворк + PicoDI ISvcContainer              (net11.0)
    ↓
PicoWeb              Готовый к запуску веб-сервер + PicoCfg            (net11.0)
PicoJsonRpc           JSON-RPC 2.0 через stdio (NDJSON)             (net11.0)
```

## Быстрый старт

### Установка

```bash
dotnet add package PicoNode
```

> Установка `PicoNode` подтягивает TCP/UDP транспорт. Добавляйте `PicoNode.Http` или `PicoNode.Web` для работы на более высоких уровнях.

### Архитектура пакетов

PicoNode поставляется в виде уровневых NuGet-пакетов. Выбирайте ровно тот уровень абстракции, который нужен:

| Пакет | Установи, когда… | Что получишь |
|-------|-----------------|-------------|
| **PicoWeb** | Нужен готовый веб-сервер | WebServer + WebApp + HTTP + TCP (всё транзитивно) |
| **PicoNode.Web** | Нужен веб-фреймворк без хостинга | WebApp, маршрутизация, middleware, статика, DI |
| **PicoNode.Web.Session.Abs** | Пишешь хранилище сессий | `ISession` / `ISessionStore` — абстракции сессий, которые использует `PicoNode.Web` |
| **PicoNode.Http** | Нужна работа с HTTP на уровне протокола | HTTP/1.1 + HTTP/2 + WebSocket, HttpRouter |
| **PicoJsonRpc** | Общаешься с дочерним процессом по JSON-RPC 2.0 | `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode** | Нужны сырые TCP/UDP транспорты | TcpNode, UdpNode, жизненный цикл сокетов, метрики |
| **PicoNode.Abs** | Пишешь обработчик или расширение | INode, ITcpConnectionHandler, базовые контракты |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### TCP эхо-сервер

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

### HTTP-сервер (низкоуровневый)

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

### Веб-приложение (DI-сначала + делегат)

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

### Веб-приложение (на основе контроллеров)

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
## Конфигурация

PicoNode поддерживает два режима конфигурации:

### Сначала код (inline)

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### Привязка через PicoCfg (AOT-безопасно, source-генерация)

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

### Перезагрузка в рантайме

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### Ключевые параметры

#### TcpNodeOptions

| Параметр | По умолчанию | Описание |
|----------|-------------|----------|
| `Endpoint` | *(обязательно)* | Локальная конечная точка для привязки |
| `ConnectionHandler` | *(обязательно)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | Максимум одновременных подключений |
| `IdleTimeout` | 2 мин | Время до закрытия неактивного соединения |
| `DrainTimeout` | 5 сек | Время ожидания при завершении работы |
| `SslOptions` | `null` | Настройки TLS/SSL |
| `NoDelay` | `true` | TCP_NODELAY (отключение алгоритма Нейгла) |
| `Logger` | `null` | PicoLog `ILogger` для структурированной диагностики |

#### UdpNodeOptions

| Параметр | По умолчанию | Описание |
|----------|-------------|----------|
| `Endpoint` | *(обязательно)* | Локальная конечная точка для привязки |
| `DatagramHandler` | *(обязательно)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | Количество параллельных обработчиков датаграмм |
| `DatagramQueueCapacity` | 1024 | Глубина очереди на одного рабочего |
| `QueueOverflowMode` | `DropNewest` | Поведение при переполнении очереди |
| `Logger` | `null` | PicoLog `ILogger` |

#### HttpConnectionHandlerOptions

| Параметр | По умолчанию | Описание |
|----------|-------------|----------|
| `RequestHandler` | *(обязательно)* | Делегат HttpRequestHandler |
| `ServerHeader` | `null` | Значение заголовка `Server` |
| `MaxRequestBytes` | 8192 | Максимальный размер запроса в байтах |
| `MaxRequestBodySize` | 67108864 (64 MB) | Максимальный размер тела запроса в байтах |
| `StreamingResponseBufferSize` | 4096 | Размер буфера для потоковых тел ответа |
| `RequestTimeout` | 30 с | Максимальное время на приём полного запроса |
| `WebSocketMessageHandler` | `null` | Обработчик сообщений WebSocket |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | Максимальный размер собранного сообщения WebSocket |
| `Logger` | `null` | PicoLog `ILogger` |

## Логирование

PicoNode использует PicoLog для структурированной диагностики. Все нефатальные ошибки логируются с контекстом операции:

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

**Уровни логирования по кодам ошибок:**
- `Error`: StartFailed, StopFailed, AcceptFailed, ReceiveFailed, SendFailed, HandlerFailed, DatagramReceiveFailed, DatagramHandlerFailed
- `Warning`: SessionRejected, DatagramDropped
- `Debug`: TlsFailed, Завершение сокета при очистке (best-effort операции)

## Внедрение зависимостей

PicoNode.Web требует `ISvcContainer` при создании (DI-сначала). Скоупы создаются автоматически для каждого запроса.

### Ручное разрешение DI в обработчиках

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

### Автоматическое внедрение параметров через делегат

Параметры обработчика разрешаются автоматически (требуется `using PicoNode.Web;`):
- `WebContext` → текущий контекст
- `CancellationToken` → токен отмены запроса
- Любой зарегистрированный сервис → разрешается из DI-скоупа

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### AOT-совместимая сериализация

Генераторы исходного кода PicoJetson работают на этапе компиляции. Обработчики должны вызывать `SerializeToUtf8Bytes<T>()` непосредственно в пользовательском коде, чтобы запустить генератор:

```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder (удобный способ)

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

### WebApiBuilder с контроллерами (трёхэтапная регистрация эндпоинтов)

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

Генератор исходного кода Controllers.Gen:
- Сканирует папку `Controllers/` (или классы `[ApiController]`)
- Генерирует заглушки эндпоинтов, разрешающие нестатические контроллеры из DI, и регистрирует их

PicoWeb.Gen выдаёт диагностику сборки (PWR001) для типов возврата обработчиков
`app.MapGet/MapPost`; исходный код он не генерирует. Сериализаторы DTO создаёт
PicoJetson.Gen по явным вызовам `SerializeToUtf8Bytes<T>()`.

> **Примечание:** Если в проекте нет собственных контроллеров и он ссылается на приложение, уже экспортирующее `EndpointRegistrar` (например, интеграционный тест, ссылающийся на пример приложения), Controllers.Gen ничего не создаёт, а `RegisterAll` привязывается к регистратору такого приложения — это исключает ошибку дублирования типа CS0436 и молчаливую пустую регистрацию.

> **Примечание:** паттерн на основе контроллеров требует PicoJetson.Gen для автоматической регистрации сериализации DTO.
> Для паттерна MapXX явно вызывайте `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()` в обработчике.
## Встроенный Middleware

### Сжатие

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

Поддерживает Brotli, Gzip и Deflate. Автоматически выбирает наилучшее кодирование из заголовка `Accept-Encoding` клиента.

### Статические файлы

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

Раздаёт файлы из корневой директории. Предотвращает directory traversal. Сопоставляет 28 расширений файлов с MIME-типами.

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

### Cookies и Multipart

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

### Ограничение скорости

Два слоя: упорядоченные **уровни политики** (по одному хранилищу токенов на уровень) и классический middleware с одним бакетом.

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

Уровни вычисляются в порядке объявления; уровень применяется, когда его `Key` возвращает ключ (и его `Applies`, если задан, истинен), а запрос, не совпавший ни с одним уровнем, проходит без изменений. Ключи: `Identity` (аутентифицированный пользователь, иначе запасное значение), `RemoteAddress` (IP пира - без порта, IPv4-mapped IPv6 нормализуется), `Header`, `Path`, `Constant`, `TokenMatch` (сравнение за постоянное время, тот же разбор bearer, что и на стороне аутентификации) и `Not(inner, fallback)`. Бакеты пополняются пропорционально прошедшему времени, поэтому `PerMinute(60, 60)` - это «всплеск 60 + примерно 1/с», а не 60 раз в минуту единовременно.

Разрешённый запрос получает `X-RateLimit-Limit`/`-Remaining`/`-Reset` и `RateLimitState` (с победившими `Policy`/`Tier`) в `context.Items`; отклонённый - `429` + `Retry-After`. Если хранилище бросает исключение, это считается отклонением (`RateLimitRejectionReason.StoreError`), если только политика не включает `FailOpen()`. Имена политик уникальны в пределах приложения - дубликат приводит к исключению при запуске.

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

## Метрики

`TcpNode` и `UdpNode` предоставляют счётчики в реальном времени:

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

## Проекты

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | Основные интерфейсы: `INode`, `ITcpConnectionHandler`, `IUdpDatagramHandler`, коды ошибок, перечисления |
| **PicoNode** | net11.0 | `TcpNode` и `UdpNode` — асинхронные сокетные транспорты production-уровня |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`, `HttpRouter` — HTTP/1.1, HTTP/2, WebSocket |
| **PicoJsonRpc** | net11.0 | Ядро протокола JSON-RPC 2.0: `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`, `WebRouter`, middleware, статические файлы, сжатие, CORS, DI |
| **PicoNode.Web.Session.Abs** | net11.0 | Абстракции сессий: `ISession`, `ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — тонкий хост, подключающий `WebApp` к `TcpNode` |

## Примеры

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | Простой TCP/UDP эхо-сервер |
| `PicoNode.Samples.Http` | 7003 | HTTP-маршрутизация с `HttpRouter` |
| `PicoWeb.Samples` | 7004 | Полноценное веб-приложение с middleware и DI |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## Сборка и тестирование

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

## Бенчмарки

Микробенчмарки предоставляются через [PicoBench](https://github.com/PicoHex/PicoBench):

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

Бенчмарки охватывают разбор HTTP, диспетчеризацию маршрутизатора (попадание/промах/405), полный конвейер и локальные round-trips.

`tests/PicoNode.PerfHarness` — это не бенчмарк, а регрессионный шлюз: нижняя граница числа echo-обменов в
секунду и потолок **64 B на один echo-обмен в 4 КиБ**, оба с измеренным запасом; запускается в CI и в шлюзе
публикации. Если выделение памяти на сообщение вернётся, сборка упадёт, вместо того чтобы дойти до продакшена.

## Требования

- **.NET 11.0+** (все семь пакетов: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (опционально): PicoDI, PicoLog, PicoCfg

## Лицензия

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — многоуровневая сеть для .NET
</p>
