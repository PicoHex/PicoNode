<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> Un stack de networking nativo AOT y por capas para .NET — desde sockets TCP/UDP puros hasta un framework web HTTP completo.

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | [简体中文](README.zh.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | **Español** | [Français](README.fr.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | [Русский](README.ru.md)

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

## ¿Por qué PicoNode?

| Característica | PicoNode | ASP.NET Core |
|---------|----------|-------------|
| **Modelo de dependencias** | Sin dependencias del framework de Microsoft (solo bibliotecas nativas de PicoHex); capas seleccionables | Referencia al framework `Microsoft.AspNetCore.App` |
| **Análisis de solicitudes** | Streaming basado en Span, `System.IO.Pipelines` zero-copy | Basado en strings con adaptador `IO.Pipelines` |
| **HTTP/2** | Decodificador HPACK inline, control a nivel de trama | Transparente vía Kestrel; acceso limitado a bajo nivel |
| **Compatibilidad AOT** | ✅ Nativo — todas las librerías net11.0 | ⚠️ Requiere trimming |
| **DI / Logging / Config** | PicoDI + PicoLog + PicoCfg (nativos de PicoHex) | Microsoft.Extensions.* |
| **WebSocket** | Códec de trama RFC 6455 con abstracción de manejador de mensajes | Transparente vía middleware |
| **Líneas de código** | 26.585 líneas de C# (179 archivos en `src/`, sin `bin/`/`obj/`) | no se mide en este repositorio |

> **Prioridad de diseño:** PicoNode prioriza la eficiencia de asignación y la compatibilidad AOT. El uso de `ValueTask` en delegados de ruta crítica, la gestión de búferes basada en ArrayPool y los delegados opcionales (sin asignaciones forzadas) son compensaciones deliberadas — mantienen la capa de transporte compacta y predecible.

### El Ecosistema PicoHex

PicoNode es parte de la familia PicoHex y se integra de forma nativa con:

| Librería | Propósito | NuGet |
|---------|---------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | DI en tiempo de compilación sin reflection | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | Logging estructurado con seguridad AOT | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | Vinculación de configuración generada en código fuente | `PicoCfg.Abs` |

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
PicoJsonRpc           JSON-RPC 2.0 sobre stdio (NDJSON)             (net11.0)
```

## Inicio Rápido

### Instalación

```bash
dotnet add package PicoNode
```

> Al instalar `PicoNode` se incluye el transporte TCP/UDP. Referencia `PicoNode.Http` o `PicoNode.Web` para capas de nivel superior.

### Arquitectura de Paquetes

PicoNode se distribuye como paquetes NuGet por capas. Elige exactamente el nivel de abstracción que necesites:

| Paquete | Instalar cuando… | Qué obtienes |
|---------|--------------|-------------|
| **PicoWeb** | Quieres un servidor web listo para ejecutar | WebServer + WebApp + HTTP + TCP (todo transitivo) |
| **PicoNode.Web** | Quieres el framework web sin hosting | WebApp, routing, middleware, archivos estáticos, DI |
| **PicoNode.Web.Session.Abs** | Estás escribiendo un store de sesiones | `ISession` / `ISessionStore` — las abstracciones de sesión que consume `PicoNode.Web` |
| **PicoNode.Http** | Quieres manejo de protocolo HTTP puro | HTTP/1.1 + HTTP/2 + WebSocket, HttpRouter |
| **PicoJsonRpc** | Hablas JSON-RPC 2.0 con un proceso hijo | `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode** | Quieres transportes TCP/UDP puros | TcpNode, UdpNode, ciclo de vida de sockets, métricas |
| **PicoNode.Abs** | Estás escribiendo un manejador o extensión | INode, ITcpConnectionHandler, contratos principales |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### Servidor TCP Echo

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

### Servidor HTTP (Bajo Nivel)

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

### Aplicación Web (DI Primero + Delegado)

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

### Aplicación Web (Basada en controladores)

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
## Configuración

PicoNode admite dos modos de configuración:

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

### Vinculación PicoCfg (seguro para AOT, generado en código fuente)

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

### Recarga en Tiempo de Ejecución

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### Opciones Clave

#### TcpNodeOptions

| Opción | Por Defecto | Descripción |
|--------|-------------|-------------|
| `Endpoint` | *(obligatorio)* | Endpoint local al que vincularse |
| `ConnectionHandler` | *(obligatorio)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | Máximo de conexiones concurrentes |
| `IdleTimeout` | 2 min | Tiempo antes de cerrar conexiones inactivas |
| `DrainTimeout` | 5 seg | Período de gracia al apagar |
| `SslOptions` | `null` | Configuración TLS/SSL |
| `NoDelay` | `true` | TCP_NODELAY (Nagle desactivado) |
| `Logger` | `null` | `ILogger` de PicoLog para diagnóstico estructurado |

#### UdpNodeOptions

| Opción | Por Defecto | Descripción |
|--------|-------------|-------------|
| `Endpoint` | *(obligatorio)* | Endpoint local al que vincularse |
| `DatagramHandler` | *(obligatorio)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | Trabajadores de datagramas concurrentes |
| `DatagramQueueCapacity` | 1024 | Profundidad de cola por trabajador |
| `QueueOverflowMode` | `DropNewest` | Comportamiento cuando las colas están llenas |
| `Logger` | `null` | `ILogger` de PicoLog |

#### HttpConnectionHandlerOptions

| Opción | Por Defecto | Descripción |
|--------|-------------|-------------|
| `RequestHandler` | *(obligatorio)* | Delegado HttpRequestHandler |
| `ServerHeader` | `null` | Valor para la cabecera `Server` |
| `MaxRequestBytes` | 8192 | Tamaño máximo de solicitud en bytes |
| `MaxRequestBodySize` | 67108864 (64 MB) | Tamaño máximo del cuerpo de la solicitud en bytes |
| `StreamingResponseBufferSize` | 4096 | Tamaño del búfer para cuerpos de respuesta en streaming |
| `RequestTimeout` | 30 s | Tiempo máximo para recibir una solicitud completa |
| `WebSocketMessageHandler` | `null` | Manejador de mensajes WebSocket |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | Tamaño máximo de un mensaje WebSocket reensamblado |
| `Logger` | `null` | `ILogger` de PicoLog |

## Logging

PicoNode usa PicoLog para diagnóstico estructurado. Todos los errores no fatales se registran con contexto de operación:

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

**Niveles de log según código de fallo:**
- `Error`: StartFailed, StopFailed, AcceptFailed, ReceiveFailed, SendFailed, HandlerFailed, DatagramReceiveFailed, DatagramHandlerFailed
- `Warning`: SessionRejected, DatagramDropped
- `Debug`: TlsFailed, Socket shutdown durante la limpieza (operaciones de mejor esfuerzo)

## Inyección de Dependencias

PicoNode.Web requiere `ISvcContainer` en el momento de la construcción (DI primero). Los scopes se crean automáticamente por solicitud.

### Resolución manual de DI en los manejadores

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

### Inyección automática de parámetros mediante delegado

Los parámetros del manejador se resuelven automáticamente (requiere `using PicoNode.Web;`):
- `WebContext` → contexto actual
- `CancellationToken` → token de cancelación de la solicitud
- Cualquier servicio registrado → resuelto desde el scope DI

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### Serialización compatible con AOT

Los generadores de código fuente de PicoJetson se ejecutan en tiempo de compilación. Los manejadores deben llamar a `SerializeToUtf8Bytes<T>()` directamente en el código de usuario para activar el generador:

```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder (conveniencia)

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

### WebApiBuilder con controladores (registro de endpoints en tres pasos)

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

El generador de código fuente Controllers.Gen:
- Escanea la carpeta `Controllers/` (o clases `[ApiController]`)
- Genera stubs de endpoint que resuelven controladores no estáticos desde DI y los registra

PicoWeb.Gen emite un diagnóstico de compilación (PWR001) para los tipos de retorno
de los handlers `app.MapGet/MapPost`; no genera código fuente. Los serializadores
DTO los genera PicoJetson.Gen a partir de llamadas explícitas a `SerializeToUtf8Bytes<T>()`.

> **Nota:** Si un proyecto no tiene controladores propios y referencia una aplicación que ya exporta `EndpointRegistrar` (p. ej. una prueba de integración que referencia una app de ejemplo), Controllers.Gen no emite ninguno y `RegisterAll` se enlaza al de la aplicación referenciada — evitando el error de tipo duplicado CS0436 y un registro no-op silencioso.

> **Nota:** el patrón basado en controladores requiere PicoJetson.Gen para el registro automático de serialización de DTO.
> Para el patrón MapXX, llama a `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()` explícitamente en el manejador.
## Middleware Integrado

### Compresión

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

Soporta Brotli, Gzip y Deflate. Selecciona automáticamente la mejor codificación según la cabecera `Accept-Encoding` del cliente.

### Archivos Estáticos

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

Sirve archivos desde un directorio raíz. Previene el directory traversal. Asigna 28 extensiones de archivo a tipos MIME.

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

### Cookies y Multipart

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

### Limitación de tasa

Dos capas: **niveles de política** ordenados (un almacén de tokens por nivel) y el middleware clásico de un solo bucket.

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

Los niveles se evalúan en orden de declaración; un nivel se aplica cuando su `Key` devuelve una clave (y su `Applies`, si existe, se cumple), y una petición que no coincide con ningún nivel pasa sin cambios. Claves: `Identity` (usuario autenticado, o el valor de reserva), `RemoteAddress` (IP del par - sin puerto, IPv6 mapeada a IPv4 normalizada), `Header`, `Path`, `Constant`, `TokenMatch` (comparación en tiempo constante, mismo análisis de bearer que el lado de autenticación) y `Not(inner, fallback)`. Los presupuestos se rellenan según el tiempo transcurrido, así que `PerMinute(60, 60)` son "60 de ráfaga + ~1/s", no 60 de golpe por minuto.

Una petición permitida recibe `X-RateLimit-Limit`/`-Remaining`/`-Reset` y un `RateLimitState` (con el `Policy`/`Tier` ganador) en `context.Items`; una rechazada recibe `429` + `Retry-After`. Si el almacén lanza una excepción cuenta como rechazo (`RateLimitRejectionReason.StoreError`), salvo que la política active `FailOpen()`. Los nombres de política son únicos por aplicación: un duplicado lanza al arrancar.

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

## Métricas

Tanto `TcpNode` como `UdpNode` exponen contadores en tiempo real:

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

## Proyectos

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | Interfaces principales: `INode`, `ITcpConnectionHandler`, `IUdpDatagramHandler`, códigos de fallo, enums |
| **PicoNode** | net11.0 | `TcpNode` y `UdpNode` — transportes de socket asíncronos de grado producción |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`, `HttpRouter` — HTTP/1.1, HTTP/2, WebSocket |
| **PicoJsonRpc** | net11.0 | Núcleo del protocolo JSON-RPC 2.0: `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`, `WebRouter`, middleware, archivos estáticos, compresión, CORS, DI |
| **PicoNode.Web.Session.Abs** | net11.0 | Abstracciones de sesión: `ISession`, `ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — host ligero que conecta `WebApp` con `TcpNode` |

## Ejemplos

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | Servidor echo TCP/UDP sin procesar |
| `PicoNode.Samples.Http` | 7003 | Enrutamiento HTTP con `HttpRouter` |
| `PicoWeb.Samples` | 7004 | Aplicación web completa con middleware e DI |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## Compilación y Pruebas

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

Los microbenchmarks se proporcionan a través de [PicoBench](https://github.com/PicoHex/PicoBench):

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

Los benchmarks cubren el análisis HTTP, el despacho del enrutador (acierto/fallo/405), el pipeline completo y los viajes de ida y vuelta en localhost.

`tests/PicoNode.PerfHarness` no es un benchmark sino una barrera de regresión: un mínimo de idas y vueltas
echo por segundo y un techo de **64 B por ida y vuelta echo de 4 KiB**, ambos con margen medido, ejecutados en
CI y en la barrera de publicación. Si vuelve una asignación por mensaje, la compilación falla en lugar de llegar
a producción.

## Requisitos

- **.NET 11.0+** (los siete paquetes: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (opcional): PicoDI, PicoLog, PicoCfg

## Licencia

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — redes por capas para .NET
</p>
