namespace PicoJsonRpc.Tests;

public sealed class FramerTests
{
    [Test]
    public async Task Encode_And_Read_RoundTrip()
    {
        // Read-side contract: the parent only receives notifications and
        // responses from the child — a request frame (id+method) is a protocol
        // error and must throw (see Read_ChildRequest_BothIdAndMethod_Throws).
        var msg = JsonRpcFrame.Notification("ping", null);
        var bytes = NdjsonFramer.Encode(msg);
        await Assert.That(bytes[^1]).IsEqualTo((byte)'\n');
        using var ms = new MemoryStream(bytes);
        var list = await NdjsonFramer.ReadAsync(ms, default).ToListAsync();
        await Assert.That(list).Count().IsEqualTo(1);
        await Assert.That(list[0].Method).IsEqualTo("ping");
        await Assert.That(list[0].Id).IsNull();
    }

    [Test]
    public async Task Read_NotificationAndResponse_Discriminated()
    {
        var notif = JsonRpcFrame.Notification("chunk", "{\"text\":\"a\"}");
        var resp = JsonRpcFrame.Response("9", "null");
        using var ms = new MemoryStream();
        ms.Write(NdjsonFramer.Encode(notif));
        ms.Write(NdjsonFramer.Encode(resp));
        ms.Position = 0;
        var list = await NdjsonFramer.ReadAsync(ms, default).ToListAsync();
        await Assert.That(list[0].Method).IsEqualTo("chunk");
        await Assert.That(list[0].Id).IsNull();
        await Assert.That(list[1].Id).IsEqualTo("9");
        await Assert.That(list[1].Method).IsNull();
    }

    [Test]
    public async Task Read_MalformedLine_Throws()
    {
        using var ms = new MemoryStream("not json\n"u8.ToArray());
        await Assert
            .That(async () => await NdjsonFramer.ReadAsync(ms, default).ToListAsync())
            .Throws<FormatException>();
    }

    [Test]
    public async Task Read_ChildRequest_BothIdAndMethod_Throws()
    {
        // id + method non-null = the child sent a request — protocol error, fail-loud
        using var ms = new MemoryStream();
        ms.Write(NdjsonFramer.Encode(JsonRpcFrame.Request("1", "method", null)));
        ms.Position = 0;
        await Assert
            .That(async () => await NdjsonFramer.ReadAsync(ms, default).ToListAsync())
            .Throws<FormatException>();
    }

    /// <summary>
    /// The encode path writes a frame into ONE growable buffer and copies it out once, so
    /// a frame that does not fit the initial allocation takes the GROW path: the buffer is
    /// re-rented, the bytes already written are carried over, and the copy-out must read
    /// the new length. A small frame never touches any of that, so the sizes here straddle
    /// the allocation — the boundary itself, one byte either side, and well past the first
    /// doubling.
    /// <para>
    /// What a broken GROW looks like is not a crash: a dropped carry-over loses the frame's
    /// prefix (<c>{"jsonrpc":…</c>) and a stale length truncates the tail, both of which
    /// still produce <em>an</em> array. So the assertions are the properties a peer depends
    /// on — one line, the payload verbatim, no duplicated or missing prefix — and then the
    /// frame is read back.
    /// </para>
    /// </summary>
    [Test]
    [Arguments(1)]
    [Arguments(200)]
    [Arguments(511)]
    [Arguments(512)]
    [Arguments(513)]
    [Arguments(600)]
    [Arguments(4096)]
    public async Task Encode_And_Read_RoundTrip_Across_Buffer_Sizes(int payloadChars)
    {
        var payload = "{\"text\":\"" + new string('x', payloadChars) + "\"}";
        var frame = JsonRpcFrame.Notification("chunk", payload);

        var bytes = NdjsonFramer.Encode(frame);

        await Assert.That(bytes[^1]).IsEqualTo((byte)'\n');
        var text = Encoding.UTF8.GetString(bytes, 0, bytes.Length - 1);
        await Assert.That(text.Contains('\n')).IsFalse();
        await Assert.That(text.Contains(payload)).IsTrue();
        await Assert.That(text.StartsWith("{\"jsonrpc\":\"2.0\",\"method\":\"chunk\"", StringComparison.Ordinal)).IsTrue();

        var read = JsonRpcWire.ReadFrame(bytes.AsMemory(0, bytes.Length - 1));
        await Assert.That(read.Id).IsNull();
        await Assert.That(read.Method).IsEqualTo("chunk");
        await Assert.That(read.Params).IsEqualTo(payload);
    }

    /// <summary>
    /// The encoder's backing array is POOLED — the frame is copied out of it and the array
    /// goes back before <see cref="NdjsonFramer.Encode"/> returns. Handing that array out
    /// as the result instead passes every single-frame test, because nothing overwrites it
    /// until the NEXT encode rents it again: this one checks the first frame after the
    /// second call, which is the only vantage point where the aliasing exists.
    /// </summary>
    [Test]
    public async Task Encoded_Frames_Do_Not_Share_Their_Array()
    {
        var first = NdjsonFramer.Encode(JsonRpcFrame.Notification("a", "{\"first\":1}"));
        var firstAsEmitted = first.ToArray();
        var second = NdjsonFramer.Encode(JsonRpcFrame.Notification("b", "{\"second\":22}"));

        await Assert.That(ReferenceEquals(first, second)).IsFalse();
        await Assert.That(first.SequenceEqual(firstAsEmitted)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(first).Contains("\"first\":1")).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(second).Contains("\"second\":22")).IsTrue();
    }

    [Test]
    public async Task Encode_OverMaxFrameBytes_Throws()
    {
        // UTF-8 encodes 'x' as one byte: a payload of MaxFrameBytes chars
        // serializes to > 16 MiB once quotes/braces/property names are added.
        var big = new string('x', NdjsonFramer.MaxFrameBytes);
        var frame = JsonRpcFrame.Notification("chunk", big);
        await Assert.That(() => NdjsonFramer.Encode(frame)).Throws<InvalidOperationException>();
    }
}
