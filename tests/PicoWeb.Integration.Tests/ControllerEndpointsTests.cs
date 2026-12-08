using System.Net.Sockets;

namespace PicoWeb.Integration.Tests;

public sealed class ControllerEndpointsTests
{
    [Test]
    public async Task EndpointRegistrar_registers_generated_controller_routes()
    {
        // Controllers.Gen generates EndpointRegistrar + a [ModuleInitializer]
        // that registers controllers in DI. Consumers must call
        // EndpointRegistrar.RegisterAll(app) to wire the routes (README
        // documents this). Regression: PicoWeb.Samples never called it, so
        // the generated endpoints were dead code retained in AOT binaries.
        var container = new SvcContainer();
        container.Build();
        var app = new WebApp(container);
        EndpointRegistrar.RegisterAll(app);

        await using var server = await TestSupport.StartServerAsync(
            port =>
                new WebServer(
                    app,
                    new WebServerOptions { Endpoint = new IPEndPoint(IPAddress.Loopback, port) }
                )
        );

        using var client = new HttpClient();
        var response = await client.GetAsync(new Uri(server.BaseUri, "/api/widgets/item/42"));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(body).Contains("item 42");
    }

    [Test]
    public async Task Post_with_simple_parameter_binds_from_query()
    {
        // Audit F-02: [HttpPost] Create(string title) emits route /api/posts —
        // the parameter has no route segment, so it must bind from the query
        // string (RouteValues → Query). Regression: the generated handler used
        // the unguarded RouteValues indexer → KeyNotFoundException → 500.
        await using var server = await TestSupport.StartServerAsync(CreateServer);

        using var client = new HttpClient();
        using var content = new StringContent(string.Empty);
        var response = await client.PostAsync(
            new Uri(server.BaseUri, "/api/posts?title=hello"),
            content
        );
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That((int)response.StatusCode).IsEqualTo(200);
        await Assert.That(body).Contains("hello");
    }

    [Test]
    public async Task Post_without_the_parameter_returns_400_not_500()
    {
        // Neither a route segment nor a query value exists → the generated
        // guard must short-circuit with 400 instead of throwing.
        await using var server = await TestSupport.StartServerAsync(CreateServer);

        using var client = new HttpClient();
        using var content = new StringContent(string.Empty);
        var response = await client.PostAsync(new Uri(server.BaseUri, "/api/posts"), content);

        await Assert.That((int)response.StatusCode).IsEqualTo(400);
    }

    [Test]
    public async Task Int_route_parameter_that_parses_answers_200_from_the_generated_guard()
    {
        // The generated handler for `GetValue(int id)` runs the shared `LK`/`Pi` pair. Both are
        // spellings the byte-size task introduced, so this measures the bound case end to end.
        await using var server = await TestSupport.StartServerAsync(CreateServer);

        using var client = new HttpClient();
        var response = await client.GetAsync(new Uri(server.BaseUri, "/api/numbers/value/42"));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That((int)response.StatusCode).IsEqualTo(200);
        await Assert.That(body).Contains("value 42");
    }

    [Test]
    public async Task Int_route_parameter_that_does_not_parse_answers_404_not_500()
    {
        // The 404 branch of the generated parse guard. Regression this pins (audit F-02's sibling:
        // a browser asking for a relative markdown image): `{id}` matches ANY segment, so
        // `img.png` reached GuidParse/int.Parse and threw FormatException -> 500. The re-spelled
        // guard must still short-circuit with 404 and never throw.
        await using var server = await TestSupport.StartServerAsync(CreateServer);

        using var client = new HttpClient();
        var response = await client.GetAsync(new Uri(server.BaseUri, "/api/numbers/value/img.png"));

        await Assert.That((int)response.StatusCode).IsEqualTo(404);
    }

    [Test]
    public async Task Serialised_return_answers_200_with_a_json_body()
    {
        // The generated `R(...)` path: serialise the action's return value and answer 200. This is
        // the idiom that used to be three lines per endpoint, so the runtime shape is worth a
        // measurement rather than a text assertion.
        await using var server = await TestSupport.StartServerAsync(CreateServer);

        using var client = new HttpClient();
        var response = await client.GetAsync(new Uri(server.BaseUri, "/api/numbers/dto"));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That((int)response.StatusCode).IsEqualTo(200);
        await Assert.That(body).Contains("\"Id\":7");
        await Assert.That(body).Contains("seven");
    }

    private static WebServer CreateServer(int port)
    {
        var container = new SvcContainer();
        container.Build();
        var app = new WebApp(container);
        EndpointRegistrar.RegisterAll(app);

        return new WebServer(
            app,
            new WebServerOptions { Endpoint = new IPEndPoint(IPAddress.Loopback, port) }
        );
    }
}
