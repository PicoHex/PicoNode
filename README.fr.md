<p align="center"><img src="assets/picohex.svg" alt="PicoHex" width="120"></p>

# PicoNode

> Une stack réseau en couches, compatible AOT native pour .NET — des sockets bruts TCP/UDP jusqu'à un framework HTTP complet.

[![NuGet](https://img.shields.io/nuget/v/PicoNode.svg)](https://www.nuget.org/packages/PicoNode)
[![License](https://img.shields.io/github/license/PicoHex/PicoNode)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com)

[English](README.md) | [简体中文](README.zh.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [Español](README.es.md) | **Français** | [日本語](README.ja.md) | [한국어](README.ko.md) | [Português (Brasil)](README.pt-BR.md) | [Русский](README.ru.md)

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

## Pourquoi PicoNode ?

| Fonctionnalité | PicoNode | ASP.NET Core |
|----------------|----------|--------------|
| **Modèle de dépendances** | Aucune dépendance au framework Microsoft (bibliothèques natives PicoHex uniquement) ; couches au choix | Référence framework `Microsoft.AspNetCore.App` |
| **Analyse des requêtes** | Streaming basé sur Span, zéro copie `System.IO.Pipelines` | Basé sur des chaînes avec adaptateur `IO.Pipelines` |
| **HTTP/2** | Décodeur HPACK intégré, contrôle au niveau des trames | Transparent via Kestrel ; accès bas niveau limité |
| **Support AOT** | ✅ Natif — toutes les bibliothèques net11.0 | ⚠️ Nécessite du trimming |
| **DI / Journalisation / Configuration** | PicoDI + PicoLog + PicoCfg (natifs PicoHex) | Microsoft.Extensions.* |
| **WebSocket** | Codec de trames RFC 6455 avec abstraction de gestionnaire de messages | Transparent via middleware |
| **Nombre de lignes** | 26 585 lignes de C# (179 fichiers dans `src/`, hors `bin/`/`obj/`) | non mesuré dans ce dépôt |

> **Priorité de conception :** PicoNode privilégie l'efficacité d'allocation et la compatibilité AOT. `ValueTask` sur les delegates à chaud, la gestion des buffers basée sur ArrayPool et les delegates optionnels (pas d'allocation forcée) sont des compromis délibérés — ils maintiennent la couche de transport compacte et prévisible.

### L'Écosystème PicoHex

PicoNode fait partie de la famille PicoHex et s'intègre nativement avec :

| Bibliothèque | Objectif | NuGet |
|--------------|----------|-------|
| [PicoDI](https://github.com/PicoHex/PicoDI) | Injection de dépendances à la compilation sans réflexion | `PicoDI.Abs` |
| [PicoLog](https://github.com/PicoHex/PicoLog) | Journalisation structurée avec sécurité AOT | `PicoLog.Abs` |
| [PicoCfg](https://github.com/PicoHex/PicoCfg) | Liaison de configuration générée à la compilation | `PicoCfg.Abs` |

```
PicoNode.Abs        Interfaces cœur                                   (net11.0, zero deps)
    ↓
PicoNode             Transports TCP & UDP + ILogger                    (net11.0)
    ↓
PicoNode.Http        HTTP/1.1 + HTTP/2 + WebSocket                     (net11.0)
    ↓
PicoNode.Web         Framework Web + PicoDI ISvcContainer              (net11.0)
    ↓
PicoWeb              Serveur Web prêt à l'emploi + PicoCfg             (net11.0)
PicoJsonRpc           JSON-RPC 2.0 via stdio (NDJSON)               (net11.0)
```

## Démarrage Rapide

### Installation

```bash
dotnet add package PicoNode
```

> Installer `PicoNode` inclut le transport TCP/UDP. Référencez `PicoNode.Http` ou `PicoNode.Web` pour les couches supérieures.

### Architecture des Paquets

PicoNode est distribué sous forme de paquets NuGet en couches. Choisissez exactement le niveau d'abstraction dont vous avez besoin :

| Paquet | Installer quand… | Ce que vous obtenez |
|--------|------------------|---------------------|
| **PicoWeb** | Vous voulez un serveur Web prêt à l'emploi | WebServer + WebApp + HTTP + TCP (tout transitif) |
| **PicoNode.Web** | Vous voulez le framework Web sans hébergement | WebApp, routage, middleware, fichiers statiques, DI |
| **PicoNode.Web.Session.Abs** | Vous écrivez un store de session | `ISession` / `ISessionStore` — les abstractions de session consommées par `PicoNode.Web` |
| **PicoNode.Http** | Vous voulez la gestion brute du protocole HTTP | HTTP/1.1 + HTTP/2 + WebSocket, HttpRouter |
| **PicoJsonRpc** | Vous parlez JSON-RPC 2.0 avec un processus enfant | `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode** | Vous voulez les transports bruts TCP/UDP | TcpNode, UdpNode, cycle de vie des sockets, métriques |
| **PicoNode.Abs** | Vous écrivez un gestionnaire ou une extension | INode, ITcpConnectionHandler, contrats de base |

```
PicoWeb  →  PicoNode.Web  →  PicoNode.Http  →  PicoNode.Abs
PicoWeb  →  PicoNode  →  PicoNode.Abs
```

### Serveur TCP Echo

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

### Serveur HTTP (Bas Niveau)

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

### Application Web (DI d'abord + Délégué)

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

### Application Web (Basée sur les contrôleurs)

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

PicoNode prend en charge deux modes de configuration :

### Code d'Abord (en ligne)

```csharp
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Any, 8080),
    MaxConnections = 500,
    IdleTimeout = TimeSpan.FromMinutes(5),
};
var node = new TcpNode(options);
```

### Liaison PicoCfg (sûre pour AOT, générée à la compilation)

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

### Rechargement à l'Exécution

```csharp
// TcpNode supports runtime config reload (except Endpoint)
var options = new TcpNodeOptions
{
    Endpoint = new IPEndPoint(IPAddress.Loopback, 8080),
    Config = config, // ICfgRoot for live reload
};
// Node starts a reload loop watching for config changes
```

### Options Clés

#### TcpNodeOptions

| Option | Défaut | Description |
|--------|--------|-------------|
| `Endpoint` | *(obligatoire)* | Point d'écoute local à lier |
| `ConnectionHandler` | *(obligatoire)* | `ITcpConnectionHandler` |
| `MaxConnections` | 1000 | Nombre maximum de connexions simultanées |
| `IdleTimeout` | 2 min | Durée avant fermeture des connexions inactives |
| `DrainTimeout` | 5 sec | Période de grâce lors de l'arrêt |
| `SslOptions` | `null` | Configuration TLS/SSL |
| `NoDelay` | `true` | TCP_NODELAY (Nagle désactivé) |
| `Logger` | `null` | `ILogger` PicoLog pour les diagnostics structurés |

#### UdpNodeOptions

| Option | Défaut | Description |
|--------|--------|-------------|
| `Endpoint` | *(obligatoire)* | Point d'écoute local à lier |
| `DatagramHandler` | *(obligatoire)* | `IUdpDatagramHandler` |
| `DispatchWorkerCount` | 1 | Travailleurs de datagrammes simultanés |
| `DatagramQueueCapacity` | 1024 | Profondeur de file par travailleur |
| `QueueOverflowMode` | `DropNewest` | Comportement quand les files sont pleines |
| `Logger` | `null` | `ILogger` PicoLog |

#### HttpConnectionHandlerOptions

| Option | Défaut | Description |
|--------|--------|-------------|
| `RequestHandler` | *(obligatoire)* | Délégué HttpRequestHandler |
| `ServerHeader` | `null` | Valeur pour l'en-tête `Server` |
| `MaxRequestBytes` | 8192 | Taille maximum des requêtes en octets |
| `MaxRequestBodySize` | 67108864 (64 MB) | Taille maximum du corps de requête en octets |
| `StreamingResponseBufferSize` | 4096 | Taille du tampon pour les corps de réponse en streaming |
| `RequestTimeout` | 30 s | Durée maximale pour recevoir une requête complète |
| `WebSocketMessageHandler` | `null` | Gestionnaire de messages WebSocket |
| `WebSocketMaxMessageSize` | 262144 (256 KB) | Taille maximale d'un message WebSocket réassemblé |
| `Logger` | `null` | `ILogger` PicoLog |

## Journalisation

PicoNode utilise PicoLog pour les diagnostics structurés. Toutes les erreurs non fatales sont enregistrées avec le contexte de l'opération :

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

**Niveaux de journalisation par code d'erreur :**
- `Error` : StartFailed, StopFailed, AcceptFailed, ReceiveFailed, SendFailed, HandlerFailed, DatagramReceiveFailed, DatagramHandlerFailed
- `Warning` : SessionRejected, DatagramDropped
- `Debug` : TlsFailed, Socket shutdown during cleanup (opérations au mieux)

## Injection de Dépendances

PicoNode.Web exige un `ISvcContainer` à la construction (DI d'abord). Les scopes sont créés automatiquement par requête.

### Résolution manuelle de la DI dans les gestionnaires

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

### Injection automatique de paramètres via le délégué

Les paramètres du gestionnaire sont résolus automatiquement (nécessite `using PicoNode.Web;`) :
- `WebContext` → contexte actuel
- `CancellationToken` → jeton d'annulation de la requête
- Tout service enregistré → résolu depuis le scope DI

```csharp
app.MapGet("/users/{id}", async (WebContext ctx, CancellationToken _) =>
{
    var svc = (IUserService)ctx.Services.GetService(typeof(IUserService))!;
    var user = await svc.GetByIdAsync(ctx.RouteValues["id"]);
    var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);
    return Results.Json(200, bytes);
});
```

### Sérialisation compatible AOT

Les générateurs de source PicoJetson s'exécutent à la compilation. Les gestionnaires doivent appeler `SerializeToUtf8Bytes<T>()` directement dans le code utilisateur pour déclencher le générateur :

```csharp
// ✅ Triggers PicoJetson.Gen — UserDto serializer generated
var bytes = PicoJetson.JsonSerializer.SerializeToUtf8Bytes(user);

// ❌ Does NOT trigger the generator: a controller's DTO is serialised by Controllers.Gen's
//    GENERATED code, which PicoJetson.Gen never sees — an unmarked DTO still compiles and
//    then throws on every request (NativeAOT cannot fall back to reflection). Mark it
//    [PicoJsonSerializable]; forgetting it surfaces as PCW003.
```

### WebApiBuilder (pratique)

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

### WebApiBuilder avec contrôleurs (enregistrement d'endpoints en trois étapes)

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

Le générateur de source Controllers.Gen :
- Analyse le dossier `Controllers/` (ou les classes `[ApiController]`)
- Génère des stubs d'endpoint qui résolvent les contrôleurs non statiques depuis DI et les enregistre

PicoWeb.Gen émet un diagnostic de compilation (PWR001) pour les types de retour des
handlers `app.MapGet/MapPost` ; il ne génère aucun code source. Les sérialiseurs DTO
sont générés par PicoJetson.Gen à partir des appels explicites à `SerializeToUtf8Bytes<T>()`.

> **Remarque :** Si un projet n'a pas de contrôleurs et référence une application qui exporte déjà `EndpointRegistrar` (par ex. un test d'intégration référençant une application d'exemple), Controllers.Gen n'en émet pas et `RegisterAll` se lie à celui de l'application référencée — évitant l'erreur de type dupliqué CS0436 et un enregistrement no-op silencieux.

> **Remarque :** le modèle basé sur les contrôleurs nécessite PicoJetson.Gen pour l'enregistrement automatique de la sérialisation des DTO.
> Pour le modèle MapXX, appelez `PicoJetson.JsonSerializer.SerializeToUtf8Bytes<T>()` explicitement dans le gestionnaire.
## Middleware Intégré

### Compression

```csharp
var compression = new CompressionMiddleware(
    CompressionLevel.Fastest, minimumBodySize: 860);
app.Use(compression.InvokeAsync);
```

Prend en charge Brotli, Gzip et Deflate. Sélectionne automatiquement le meilleur encodage depuis l'en-tête `Accept-Encoding` du client.

### Fichiers Statiques

```csharp
var staticFiles = new StaticFileMiddleware(
    "/path/to/wwwroot", requestPathPrefix: "/static");
app.Use(staticFiles.InvokeAsync);
```

Sert les fichiers depuis un répertoire racine. Empêche le parcours de répertoires. Mappe 28 extensions de fichiers vers des types MIME.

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

### Limitation de débit

Deux couches : des **paliers de politique** ordonnés (un stockage de jetons par palier) et le middleware classique à un seul seau.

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

Les paliers sont évalués dans l'ordre de déclaration ; un palier s'applique quand son `Key` renvoie une clé (et que son `Applies`, s'il est défini, est vrai), et une requête qui ne correspond à aucun palier passe sans modification. Clés : `Identity` (utilisateur authentifié, sinon la valeur de repli), `RemoteAddress` (IP du pair - sans port, IPv6 mappée en IPv4 normalisée), `Header`, `Path`, `Constant`, `TokenMatch` (comparaison à temps constant, même analyse du bearer que côté authentification) et `Not(inner, fallback)`. Les budgets se rechargent au prorata du temps écoulé : `PerMinute(60, 60)` signifie « 60 en rafale + environ 1/s », et non 60 d'un coup par minute.

Une requête autorisée reçoit `X-RateLimit-Limit`/`-Remaining`/`-Reset` et un `RateLimitState` (avec le `Policy`/`Tier` gagnant) dans `context.Items` ; une requête refusée reçoit `429` + `Retry-After`. Si le stockage lève une exception, cela compte comme un refus (`RateLimitRejectionReason.StoreError`), sauf si la politique active `FailOpen()`. Les noms de politique sont uniques par application - un doublon lève une exception au démarrage.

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

## Métriques

`TcpNode` et `UdpNode` exposent tous deux des compteurs en temps réel :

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

## Projets

| Project | Target | Description |
|---------|--------|-------------|
| **PicoNode.Abs** | net11.0 | Interfaces de base : `INode`, `ITcpConnectionHandler`, `IUdpDatagramHandler`, codes d'erreur, enums |
| **PicoNode** | net11.0 | `TcpNode` et `UdpNode` — transports socket asynchrones de qualité production |
| **PicoNode.Http** | net11.0 | `HttpConnectionHandler`, `HttpRouter` — HTTP/1.1, HTTP/2, WebSocket |
| **PicoJsonRpc** | net11.0 | Cœur du protocole JSON-RPC 2.0 : `NdjsonFramer`, `JsonRpcClient`, `ProcessLifecycle` |
| **PicoNode.Web** | net11.0 | `WebApp`, `WebRouter`, middleware, fichiers statiques, compression, CORS, DI |
| **PicoNode.Web.Session.Abs** | net11.0 | Abstractions de session : `ISession`, `ISessionStore` |
| **PicoWeb** | net11.0 | `WebServer` — hôte léger reliant `WebApp` à `TcpNode` |

## Exemples

| Sample | Port | Description |
|--------|------|-------------|
| `PicoNode.Samples.Echo` | 7001 (TCP), 7002 (UDP) | Serveur echo TCP/UDP brut |
| `PicoNode.Samples.Http` | 7003 | Routage HTTP avec `HttpRouter` |
| `PicoWeb.Samples` | 7004 | Application web complète avec middleware et DI |

```bash
dotnet run --project samples/PicoWeb.Samples/PicoWeb.Samples.csproj -f net11.0
```

## Compilation & Tests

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

Des microbenchmarks sont fournis via [PicoBench](https://github.com/PicoHex/PicoBench) :

```bash
dotnet run --project benchmarks/PicoNode.Http.Benchmarks/PicoNode.Http.Benchmarks.csproj -f net11.0 -c Release -- quick
```

Les benchmarks couvrent l'analyse HTTP, la répartition du routeur (succès/échec/405), le pipeline complet et les allers-retours localhost.

`tests/PicoNode.PerfHarness` est un garde-fou de régression, pas un benchmark : un plancher sur les
allers-retours echo par seconde et un plafond de **64 B par aller-retour echo de 4 Kio**, tous deux avec une
marge mesurée, exécuté en CI et dans le garde-fou de publication. Une allocation par message qui revient fait
échouer la compilation au lieu d'atteindre la production.

## Prérequis

- **.NET 11.0+** (les sept paquets : PicoNode, PicoNode.Abs, PicoNode.Http, PicoJsonRpc, PicoNode.Web, PicoNode.Web.Session.Abs, PicoWeb)
- PicoHex ecosystem (optionnel): PicoDI, PicoLog, PicoCfg

## Licence

[MIT](LICENSE) © 2025 XiaoFei Du

---

<p align="center">
  <b>PicoNode</b> — mise en réseau en couches pour .NET
</p>
