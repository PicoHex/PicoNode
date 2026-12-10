using System.Net.Sockets;
using PicoNode;

namespace PicoWeb.Integration.Tests;

/// <summary>
/// SSE is a streaming protocol, so latency is part of the contract, not just the bytes: an
/// event has to reach the client when its write returns, not when the handler finishes.
/// Batching or buffering writes to save allocations would turn a live stream into one that
/// never flushes, so the real socket path is asserted here.
/// </summary>
public sealed class SseEventPromptnessTests
{
    private static readonly TimeSpan ClientBudget = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HandlerBudget = TimeSpan.FromSeconds(5);

    [Test]
    public async Task Each_event_reaches_the_client_before_the_handler_writes_the_next()
    {
        var clientSawFirst = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var handlerFault = new TaskCompletionSource<Exception>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        var (node, port) = await StartSseServerAsync(async (sse, ct) =>
        {
            try
            {
                await sse.WriteJsonAsync("""{"seq":1}""", ct);

                // Nothing else may be written until the client has read event 1. If the
                // event were buffered until the handler finished — or until a later write
                // — this await could never be satisfied and the write below never happens.
                await clientSawFirst.Task.WaitAsync(HandlerBudget, ct);

                await sse.WriteJsonAsync("""{"seq":2}""", ct);
                await sse.CompleteAsync(ct);
            }
            catch (Exception ex)
            {
                handlerFault.TrySetResult(ex);
                throw;
            }
        });

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port);
            var stream = tcp.GetStream();
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes("GET /events HTTP/1.1\r\nHost: localhost\r\n\r\n")
            );

            var received = new StringBuilder();
            var buffer = new byte[1024];
            var deadline = DateTime.UtcNow + ClientBudget;

            var first = await ReadUntilAsync(
                stream,
                buffer,
                received,
                FirstEventBody,
                deadline,
                // The client has the event: the handler may now write the next one. Releasing it
                // from inside the read loop is what turns "buffered until the handler finishes"
                // into a client-side timeout instead of a silent pass.
                onMarkerReached: () => clientSawFirst.TrySetResult()
            );

            await Assert
                .That(received.ToString())
                .Contains(FirstEventBody)
                .Because(
                    Reason(
                        first,
                        "an event must reach the client without waiting for the handler to finish"
                    )
                );

            // The handler's own account of whether the event arrived: a buffered write
            // would surface here as a TimeoutException even if the bytes eventually came.
            if (handlerFault.Task.IsCompletedSuccessfully)
            {
                throw new Exception(
                    "the SSE handler could not hand its first event to the client",
                    handlerFault.Task.Result
                );
            }

            clientSawFirst.TrySetResult();

            // Wait for the terminator as its own frame. Two writes the handler makes back to back
            // leave the pipe as one chunk or as two, depending on whether the response writer's
            // read continuation wins the race against the handler's next write - a transport
            // detail the SSE contract says nothing about, and on a machine with a spare core the
            // split is the common case (measured: 134/500 runs failed on an idle 16-core box).
            // Asserting on the buffer that happened to carry the event before it therefore reads
            // the outcome of that race instead of the outcome of the stream.
            var terminated = await ReadUntilAsync(stream, buffer, received, DoneFrame, deadline);

            await Assert
                .That(received.ToString())
                .Contains(SecondEventBody)
                .Because(Reason(terminated, "the second event must reach the client too"));

            await Assert
                .That(received.ToString())
                .Contains(DoneFrame)
                .Because(
                    Reason(terminated, $"a completed SSE stream ends with the '{DoneFrame}' frame")
                        + HandlerFaultSuffix(handlerFault)
                );
        }
        finally
        {
            await node.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await node.DisposeAsync();
        }
    }

    private const string FirstEventBody = "data: {\"seq\":1}\n\n";

    private const string SecondEventBody = "data: {\"seq\":2}\n\n";

    /// <summary>What a read loop stopped on - the reason an assertion names when a marker is absent.</summary>
    private enum ReadOutcome
    {
        /// <summary>The marker was in the buffer.</summary>
        Found,

        /// <summary>The server closed the connection before the marker arrived.</summary>
        EndOfStream,

        /// <summary>
        /// The response's chunked body ended (its 0-length chunk) while the connection stayed open:
        /// a truncated body on a keep-alive connection, which a read loop cannot tell from a
        /// producer that has not finished yet unless it recognises the framing.
        /// </summary>
        EndOfBody,

        /// <summary>The client gave up waiting: no bytes within the handler budget, or past the deadline.</summary>
        WaitingTimedOut,
    }

    /// <summary>
    /// Reads the response into <paramref name="received"/> until <paramref name="marker"/> is in it, the
    /// response ends, or the client runs out of patience. Every wait in this test goes through here,
    /// so no assertion can run against a buffer nothing was waiting for: a chunk boundary is a
    /// transport detail (the response writer emits one chunk per read it completes), while the test
    /// is about which frames the stream carries.
    /// </summary>
    private static async Task<ReadOutcome> ReadUntilAsync(
        NetworkStream stream,
        byte[] buffer,
        StringBuilder received,
        string marker,
        DateTime deadline,
        Action? onMarkerReached = null
    )
    {
        while (true)
        {
            var text = received.ToString();
            if (text.Contains(marker))
            {
                onMarkerReached?.Invoke();
                return ReadOutcome.Found;
            }

            // The 0-length chunk is the transport's end-of-body: no byte can follow it on this
            // response. Recognising it keeps "the body ended without the frame" a verdict instead
            // of a five-second silence.
            if (text.EndsWith(ChunkedBodyTerminator, StringComparison.Ordinal))
            {
                return ReadOutcome.EndOfBody;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return ReadOutcome.WaitingTimedOut;
            }

            using var readTimeout = new CancellationTokenSource(HandlerBudget);
            int read;
            try
            {
                read = await stream.ReadAsync(buffer, readTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                // HandlerBudget of silence. Reported, not thrown: the caller knows what the missing
                // marker means, and an exception escaping here would name the cancelled read
                // instead of the frame that never arrived.
                return ReadOutcome.WaitingTimedOut;
            }

            if (read == 0)
            {
                return ReadOutcome.EndOfStream;
            }

            received.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }
    }

    /// <summary>
    /// Names what the read loop observed, so a red run says whether the server cut the response
    /// short or the client gave up waiting - the difference between a product fault and a slow
    /// producer, which a bare "expected to contain" leaves to be guessed.
    /// </summary>
    private static string Reason(ReadOutcome outcome, string expectation) =>
        outcome switch
        {
            ReadOutcome.EndOfStream => $"{expectation}; the server closed the connection first",
            ReadOutcome.EndOfBody => $"{expectation}; the chunked body ended first",
            ReadOutcome.WaitingTimedOut =>
                $"{expectation}; the client gave up waiting ({HandlerBudget.TotalSeconds}s of "
                    + $"silence, client budget {ClientBudget.TotalSeconds}s)",
            _ => expectation,
        };

    /// <summary>
    /// The handler's own verdict appended to a failure about bytes that never arrived: without it
    /// the red run reports a missing frame when the cause is an exception the handler raised.
    /// </summary>
    private static string HandlerFaultSuffix(TaskCompletionSource<Exception> handlerFault) =>
        handlerFault.Task.IsCompletedSuccessfully
            ? $"; the handler threw {handlerFault.Task.Result}"
            : string.Empty;

    private const string DoneFrame = "data: [DONE]";

    private const string ChunkedBodyTerminator = "0\r\n\r\n";

    private static Task<(TcpNode Node, int Port)> StartSseServerAsync(
        Func<SseConnection, CancellationToken, Task> sseHandler
    )
    {
        var httpHandler = new PicoNode.Http.HttpRequestHandler(
            (request, ct) =>
            {
                if (!request.Path.StartsWith("/events", StringComparison.Ordinal))
                {
                    return ValueTask.FromResult(
                        new PicoNode.Http.HttpResponse { StatusCode = 404, ReasonPhrase = "Not Found" }
                    );
                }

                var endpoint = SseEndpoint.Create(sseHandler, keepAliveInterval: TimeSpan.Zero);
                return endpoint(WebContext.Create(request), ct);
            }
        );

        var connectionHandler = new PicoNode.Http.HttpConnectionHandler(
            new PicoNode.Http.HttpConnectionHandlerOptions { RequestHandler = httpHandler }
        );

        return TestSupport.StartNodeAsync(port =>
            new TcpNode(
                new TcpNodeOptions
                {
                    Endpoint = new IPEndPoint(IPAddress.Loopback, port),
                    ConnectionHandler = connectionHandler,
                }
            )
        );
    }
}
