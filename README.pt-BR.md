<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> Uma pilha de rede em camadas, nativa AOT para .NET — de sockets TCP/UDP brutos a um framework web HTTP completo.

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | [简体中文](README.zh.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [Español](README.es.md) | [Français](README.fr.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | **Português (Brasil)** | [Русский](README.ru.md)

```
┌─────────────────────────────────────────────────────────────┐
│  PicoNode: redes em camadas para .NET                       │
│  ✓ Transporte TCP/UDP bruto com I/O assíncrona              │
│  ✓ Protocolos HTTP/1.1 + HTTP/2 + WebSocket                 │
│  ✓ Framework web com middleware, roteamento, arquivos estáticos│
│  ✓ Integrado ao ecossistema PicoHex (PicoDI/PicoLog/PicoCfg) │
│  ✓ AOT nativo em todas as camadas net11.0                   │
│  ✓ Dependências mínimas em tempo de execução                 │
└─────────────────────────────────────────────────────────────┘
```

## Por que PicoNode?

| Característica | PicoNode | ASP.NET Core |
|----------------|----------|-------------|
| **Modelo de dependências** | Sem dependências do framework Microsoft (apenas bibliotecas nativas PicoHex); escolha a camada | Referência ao `Microsoft.AspNetCore.App` |
| **Análise de requisições** | Streaming baseado em Span, zero-copy com `System.IO.Pipelines` | Baseado em string com adaptador `IO.Pipelines` |
| **HTTP/2** | Decodificador HPACK embutido, controle de nível de frame | Transparente via Kestrel; acesso limitado a baixo nível |
| **Suporte AOT** | ✅ Nativo — todas as bibliotecas net11.0 | ⚠️ Requer trimming |
| **DI / Log / Config** | PicoDI + PicoLog + PicoCfg (nativos PicoHex) | Microsoft.Extensions.* |
| **WebSocket** | Codec de frame RFC 6455 com abstração de handler de mensagem | Transparente via middleware |
| **Linhas de código** | 26.585 linhas de C# (179 arquivos em `src/`, sem `bin/`/`obj/`) | não medido neste repositório |

> **Prioridade de projeto:** O PicoNode prioriza eficiência de alocação e compatibilidade AOT. `ValueTask` em delegates de hot-path, gerenciamento de buffers baseado em ArrayPool e delegates opcionais (sem alocações forçadas) são escolhas deliberadas — elas mantêm a camada de transporte compacta e previsível.

### O Ecossistema PicoHex

O PicoNode faz parte da família PicoHex e se integra nativamente com:

| Biblioteca | Propósito | NuGet |
|------------|-----------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | DI em tempo de compilação sem reflexão | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | Log estruturado com segurança AOT | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | Vinculação de configuração gerada por fonte | `PicoCfg.Abs` |

```
PicoNode.Abs        Interfaces centrais                                (net11.0, zero deps)
    ↓
PicoNode             Transportes TCP & UDP + ILogger                    (net11.0)
    ↓
PicoNode.Http        HTTP/1.1 + HTTP/2 + WebSocket                      (net11.0)
    ↓
PicoNode.Web         Framework web + PicoDI ISvcContainer               (net11.0)
    ↓
PicoWeb              Servidor web pronto para execução + PicoCfg          (net11.0)
PicoJsonRpc           JSON-RPC 2.0 via stdio (NDJSON)               (net11.0)
```

## Início Rápido

### Instalação

```bash
dotnet add package PicoNode
```

> Instalar o `PicoNode` traz o transporte TCP/UDP. Referencie `PicoNode.Http` ou `PicoNode.Web` para camadas de nível superior.

### Arquitetura de Pacotes

O PicoNode é distribuído como pacotes NuGet em camadas. Escolha exatamente o nível de abstração que você precisa:

| Pacote | Instale quando… | O que você obtém |
|---------|----------------|-----------------|
| **PicoWeb** | Você quer um servidor web pronto para execução | WebServer + WebApp + HTTP + TCP (tudo transitivo) |
| **PicoNode.Web** | Você quer o framework web sem hospedagem | WebApp, roteamento, middleware, arquivos estáticos, DI |
| **PicoNode.Web.Session.Abs** | Você está escrevendo um store de sessão | `ISession` / `ISessionStore` — as abstrações de sessão que `PicoNode.Web` consome |
| **PicoNode.Http** | Você quer manipulação de protocolo HTTP bruta | HTTP/1.1 + HTTP/2 + WebSocket, HttpRouter |
| **PicoJsonRpc** | Você fala JSON-RPC 2.0 com um processo filho | `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode** | Você quer transportes TCP/UDP brutos | TcpNode, UdpNode, ciclo de vida de sockets, métricas |
| **PicoNode.Abs** | Você está escrevendo um handler ou extensão | INode, ITcpConnectionHandler, contratos centrais |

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

### Servidor HTTP (Baixo Nível)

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

### Aplicação Web (DI Primeiro + Delegado)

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

### Aplicação Web (Baseada em Controllers)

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
## Configuração

O PicoNode suporta dois modos de configuração:

### Código-Primeiro (inline)

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### Vinculação PicoCfg (segura para AOT, gerada por fonte)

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

### Recarga em Tempo de Execução

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### Opções Principais

#### TcpNodeOptions

| Opção | Padrão | Descrição |
|-------|--------|-----------|
| `Endpoint` | *(obrigatório)* | Endpoint local para vincular |
| `ConnectionHandler` | *(obrigatório)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | Máximo de conexões simultâneas |
| `IdleTimeout` | 2 min | Tempo antes de fechar conexões ociosas |
| `DrainTimeout` | 5 s | Período de graça no desligamento |
| `SslOptions` | `null` | Configuração TLS/SSL |
| `NoDelay` | `true` | TCP_NODELAY (Nagle desabilitado) |
| `Logger` | `null` | PicoLog `ILogger` para diagnósticos estruturados |

#### UdpNodeOptions

| Opção | Padrão | Descrição |
|-------|--------|-----------|
| `Endpoint` | *(obrigatório)* | Endpoint local para vincular |
| `DatagramHandler` | *(obrigatório)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | Workers de datagramas simultâneos |
| `DatagramQueueCapacity` | 1024 | Profundidade da fila por worker |
| `QueueOverflowMode` | `DropNewest` | Comportamento quando as filas estão cheias |
| `Logger` | `null` | PicoLog `ILogger` |

#### HttpConnectionHandlerOptions

| Opção | Padrão | Descrição |
|-------|--------|-----------|
| `RequestHandler` | *(obrigatório)* | Delegate HttpRequestHandler |
| `ServerHeader` | `null` | Valor para o cabeçalho `Server` |
| `MaxRequestBytes` | 8192 | Tamanho máximo da requisição em bytes |
| `MaxRequestBodySize` | 67108864 (64 MB) | Tamanho máximo do corpo da requisição em bytes |
| `StreamingResponseBufferSize` | 4096 | Tamanho do buffer para corpos de resposta em streaming |
| `RequestTimeout` | 30 s | Tempo máximo para receber uma requisição completa |
| `WebSocketMessageHandler` | `null` | Manipulador de mensagens WebSocket |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | Tamanho máximo de uma mensagem WebSocket remontada |
| `Logger` | `null` | PicoLog `ILogger` |

## Log

O PicoNode usa PicoLog para diagnósticos estruturados. Todos os erros não fatais são registrados com contexto da operação:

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

**Níveis de log por código de falha:**
- `Error`: StartFailed, StopFailed, AcceptFailed, ReceiveFailed, SendFailed, HandlerFailed, DatagramReceiveFailed, DatagramHandlerFailed
- `Warning`: SessionRejected, DatagramDropped
- `Debug`: TlsFailed, Socket shutdown durante limpeza (operações de melhor esforço)

## Injeção de Dependência

O PicoNode.Web exige `ISvcContainer` no momento da construção (DI primeiro). Escopos são criados automaticamente por requisição.

### Resolução manual de DI nos handlers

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

### Injeção automática de parâmetros via Delegate

Os parâmetros do handler são resolvidos automaticamente (requer `using PicoNode.Web;`):
- `WebContext` → contexto atual
- `CancellationToken` → token de cancelamento da requisição
- Qualquer serviço registrado → resolvido a partir do escopo DI

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### Serialização compatível com AOT

Os geradores de código-fonte do PicoJetson rodam em tempo de compilação. Os handlers devem chamar `SerializeToUtf8Bytes<T>()` diretamente no código do usuário para acionar o gerador:

```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder (conveniência)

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

### WebApiBuilder com Controllers (registro de endpoints em três etapas)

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

O gerador de código-fonte Controllers.Gen:
- Escaneia a pasta `Controllers/` (ou classes `[ApiController]`)
- Gera stubs de endpoint que resolvem controllers não estáticos a partir do DI e os registra

PicoWeb.Gen emite um diagnóstico de compilação (PWR001) para os tipos de retorno dos
handlers `app.MapGet/MapPost`; ele não gera código-fonte. Os serializadores DTO são
gerados pelo PicoJetson.Gen a partir de chamadas explícitas a `SerializeToUtf8Bytes<T>()`.

> **Nota:** Se um projeto não tem controladores próprios e referencia uma aplicação que já exporta `EndpointRegistrar` (por exemplo, um teste de integração que referencia um app de exemplo), o Controllers.Gen não emite nenhum e `RegisterAll` se liga ao da aplicação referenciada — evitando o erro de tipo duplicado CS0436 e um registro no-op silencioso.

> **Nota:** o padrão baseado em controllers requer PicoJetson.Gen para o registro automático de serialização de DTOs.
> Para o padrão MapXX, chame `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()` explicitamente no handler.
## Middleware Embutido

### Compressão

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

Suporta Brotli, Gzip e Deflate. Seleciona automaticamente a melhor codificação a partir do cabeçalho `Accept-Encoding` do cliente.

### Arquivos Estáticos

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

Serve arquivos de um diretório raiz. Previne directory traversal. Mapeia 28 extensões de arquivo para tipos MIME.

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

### Limitação de taxa

Duas camadas: **níveis de política** ordenados (um armazenamento de tokens por nível) e o middleware clássico de bucket único.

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

Os níveis são avaliados na ordem de declaração; um nível se aplica quando seu `Key` retorna uma chave (e seu `Applies`, se houver, é verdadeiro), e uma requisição que não corresponde a nenhum nível passa inalterada. Chaves: `Identity` (usuário autenticado, senão o fallback), `RemoteAddress` (IP do par - sem porta, IPv6 mapeado em IPv4 normalizado), `Header`, `Path`, `Constant`, `TokenMatch` (comparação em tempo constante, mesma análise de bearer do lado de autenticação) e `Not(inner, fallback)`. Os orçamentos são reabastecidos proporcionalmente ao tempo decorrido, então `PerMinute(60, 60)` é "60 de burst + cerca de 1/s", e não 60 de uma vez por minuto.

Uma requisição permitida recebe `X-RateLimit-Limit`/`-Remaining`/`-Reset` e um `RateLimitState` (com o `Policy`/`Tier` vencedor) em `context.Items`; uma rejeitada recebe `429` + `Retry-After`. Se o armazenamento lançar exceção, isso conta como rejeição (`RateLimitRejectionReason.StoreError`), a menos que a política habilite `FailOpen()`. Nomes de política são únicos por aplicação - duplicatas lançam exceção na inicialização.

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

Tanto `TcpNode` quanto `UdpNode` expõem contadores em tempo real:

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

## Projetos

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | Interfaces principais: `INode`, `ITcpConnectionHandler`, `IUdpDatagramHandler`, códigos de falha, enums |
| **PicoNode** | net11.0 | `TcpNode` e `UdpNode` — transportes de socket assíncronos de nível de produção |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`, `HttpRouter` — HTTP/1.1, HTTP/2, WebSocket |
| **PicoJsonRpc** | net11.0 | Núcleo do protocolo JSON-RPC 2.0: `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`, `WebRouter`, middleware, arquivos estáticos, compressão, CORS, DI |
| **PicoNode.Web.Session.Abs** | net11.0 | Abstrações de sessão: `ISession`, `ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — host fino que conecta `WebApp` ao `TcpNode` |

## Exemplos

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | Servidor echo TCP/UDP puro |
| `PicoNode.Samples.Http` | 7003 | Roteamento HTTP com `HttpRouter` |
| `PicoWeb.Samples` | 7004 | Aplicação web completa com middleware e DI |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## Build e Testes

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

Microbenchmarks são fornecidos via [PicoBench](https://github.com/PicoHex/PicoBench):

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

Os benchmarks cobrem análise de HTTP, despacho do roteador (acerto/erro/405), pipeline completo e round-trips em localhost.

`tests/PicoNode.PerfHarness` não é um benchmark, e sim uma barreira de regressão: um piso de idas e voltas
echo por segundo e um teto de **64 B por ida e volta echo de 4 KiB**, ambos com folga medida, executados em CI
e na barreira de publicação. Se uma alocação por mensagem voltar, a compilação falha em vez de chegar à
produção.

## Requisitos

- **.NET 11.0+** (todos os sete pacotes: PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (opcional): PicoDI, PicoLog, PicoCfg

## Licença

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — rede em camadas para .NET
</p>
