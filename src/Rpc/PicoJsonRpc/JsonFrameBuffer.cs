using System.Buffers;

namespace PicoJsonRpc;

/// <summary>
/// The ONE buffer a frame is encoded into — the single writer the encode path used
/// to lack. Replaces the <see cref="ArrayBufferWriter{T}"/> + <c>ToArray()</c> pair,
/// whose cost was measured, not assumed:
/// <list type="bullet">
/// <item><b>312 B</b> for the writer object and its 256-byte array. The initial
/// capacity was guessed small, so the guess was then paid for TWICE: the root
/// <c>{</c> is committed at depth 0 (the writer's <c>CommitBare</c> flushes it), so
/// the next <c>GetSpan(256)</c> sees 255 free bytes, asks for 256 and <em>grows</em>
/// — another <b>536 B</b> for the 512-byte array. A 236-byte frame therefore
/// allocated 848 B of buffer for 237 bytes of output.</item>
/// <item><b>264 B</b> for <c>WrittenSpan.ToArray()</c>, and another <b>264 B</b> in
/// <see cref="NdjsonFramer"/> to copy that into a new array one byte longer for the
/// NDJSON terminator.</item>
/// </list>
/// <para>
/// So the shape here is: one buffer that grows only when it must, and ONE exact-sized
/// array at the end — the value the caller receives, with the terminator written into
/// it rather than paid for by a second array. The backing array is
/// <see cref="ArrayPool{T}"/>-rented (the frame is copied out and the array returned
/// inside the same call, so nothing pooled outlives the encode).
/// </para>
/// <para>
/// <see cref="ArrayBufferWriter{T}"/> is not used as the backing store because it
/// cannot surrender its array: <c>WrittenSpan.ToArray()</c> is its only exit, which is
/// exactly the copy this type exists to remove.
/// </para>
/// </summary>
internal sealed class JsonFrameBuffer : IBufferWriter<byte>
{
    /// <summary>One pool bucket, and comfortably more than a single small frame (a
    /// request carrying 170 bytes of <c>params</c> and its envelope is 236 bytes), so
    /// the ordinary frame never grows.</summary>
    private const int InitialCapacity = 512;

    /// <summary>The span the writer asks for when its cache runs dry
    /// (<c>JsonWriter.MinSpanSize</c>). A hint is a FLOOR, never a suggestion: the
    /// writer trusts the answer and would fault on a shorter span, and a span of
    /// length ZERO is not "any size" but a broken writer — see
    /// <see cref="EnsureRoom"/>.</summary>
    private const int MinSpanSize = 256;

    /// <summary>The largest backing array worth KEEPING. A frame may be up to 16 MiB
    /// (<c>NdjsonFramer.MaxFrameBytes</c>), and a shared pool that cached such an array
    /// would hold it for the life of the process after one oversized frame — memory
    /// retained for the steady state that is never the steady state. Above this, the
    /// array is dropped for the GC instead of returned.</summary>
    private const int MaxPooledLength = 128 * 1024;

    private byte[] _buffer;
    private int _count;
    private bool _released;

    public JsonFrameBuffer() => _buffer = ArrayPool<byte>.Shared.Rent(InitialCapacity);

    /// <summary>Bytes committed so far — the frame length, before any terminator.</summary>
    public int Count => _count;

    public void Advance(int count)
    {
        ThrowIfReleased();
        if (count < 0 || count > _buffer.Length - _count)
            throw new ArgumentOutOfRangeException(nameof(count));
        _count += count;
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        ThrowIfReleased();
        EnsureRoom(sizeHint);
        return _buffer.AsSpan(_count);
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ThrowIfReleased();
        EnsureRoom(sizeHint);
        return _buffer.AsMemory(_count);
    }

    /// <summary>
    /// The frame as ONE exact-sized array — the only allocation the encode path keeps
    /// — with <paramref name="terminator"/> already in its last byte when one is asked
    /// for. The pooled array is NOT handed out: it is going back to the pool, and a
    /// caller that received it would hold an array another thread is about to write a
    /// different frame into.
    /// </summary>
    public byte[] ToExactArray(byte? terminator)
    {
        ThrowIfReleased();
        var extra = terminator.HasValue ? 1 : 0;
        var result = new byte[_count + extra];
        _buffer.AsSpan(0, _count).CopyTo(result);
        if (terminator is { } value)
            result[^1] = value;
        return result;
    }

    /// <summary>Returns the backing array to the pool. Idempotent — a double return
    /// would hand the same array to two owners, which is silent byte-level corruption
    /// rather than a failure.</summary>
    public void Release()
    {
        if (_released)
            return;
        _released = true;
        ReturnIfWorthPooling(_buffer);
        _buffer = [];
    }

    /// <summary>One policy for every array this type gives back, so a growth step and
    /// the final release cannot disagree about what is worth keeping.</summary>
    private static void ReturnIfWorthPooling(byte[] buffer)
    {
        if (buffer.Length <= MaxPooledLength)
            ArrayPool<byte>.Shared.Return(buffer);
    }

    private void EnsureRoom(int sizeHint)
    {
        if (sizeHint < 0)
            throw new ArgumentOutOfRangeException(nameof(sizeHint));
        // 0 means "any size" in IBufferWriter's contract — but it does NOT mean "or
        // none". <c>BuffersExtensions.Write</c> asks <c>GetSpan()</c> with no hint once
        // the span it was given is consumed, and an EMPTY answer is a hard
        // <c>ArgumentOutOfRangeException(nameof(writer))</c>, not a retry: measured, a
        // 513-byte <c>Write</c> into this buffer threw on exactly the second call. So
        // the guard compares against the FLOOR, not against the hint, and a full buffer
        // grows even for a caller that asked for nothing in particular.
        var wanted = sizeHint < MinSpanSize ? MinSpanSize : sizeHint;
        if (_buffer.Length - _count >= wanted)
            return;

        var required = _count + wanted;
        var doubled = _buffer.Length * 2;
        var next = ArrayPool<byte>.Shared.Rent(required < doubled ? doubled : required);
        _buffer.AsSpan(0, _count).CopyTo(next);
        ReturnIfWorthPooling(_buffer);
        _buffer = next;
    }

    /// <summary>A write after <see cref="Release"/> would land in an array the pool has
    /// already given to somebody else — loud here, silently corrupt there.</summary>
    private void ThrowIfReleased()
    {
        if (_released)
            throw new ObjectDisposedException(nameof(JsonFrameBuffer));
    }
}
