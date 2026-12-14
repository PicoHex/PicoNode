# Allocation survey — PicoNode.Http / PicoWeb / PicoJsonRpc

Step 1 of the "find the removable allocations" task. **This document measures; it changes no
behaviour.** Every row is bytes allocated per operation, measured on the calling thread with
`GC.GetAllocatedBytesForCurrentThread()` (loopback rows: `GC.GetTotalAllocatedBytes(precise: true)`
in the server process). JIT and NativeAOT are reported separately and never merged.

## Method

- Probe: two throwaway console apps outside the tree (`_wt/pn-alloc-survey/`), built JIT
  (`-p:PublishAot=false`) and published NativeAOT (`-p:PublishAot=true -r win-x64`). The same source
  runs in both modes; internals visibility comes from the assembly name (`PicoNode.Web.Tests`,
  `PicoJsonRpc.Tests`), which those projects already name in `InternalsVisibleTo` — **no product
  file is touched** by the survey.
- Per row: 200 warm-up calls outside the window, then 3 rounds × N calls, allocations summed over
  rounds (a stray GC/JIT event in one round cannot drag the number), then 3 independent process runs.
  Medians and ranges below are across the three runs; every row's rounds agreed to the byte unless a
  range is shown.
- Transports that complete synchronously are used for the CPU-side rows, and the probe **throws** if
  an operation suspends — a per-thread counter across a thread hop would be a lie.
- The loopback rows are the exception: two processes (server measured, client drives), 200 warm-up
  requests then 500 measured keep-alive GETs, so the async state machines a real socket forces are
  inside the number.
- JIT/AOT class split: `[不可删]` = part of the value the caller receives (object graph, header
  strings, wire bytes); `[多余]` = intermediate copy / wrapper / boxing / throwaway object.
- Machine: 16 cores, .NET 11.0.0, win-x64. `baseline.kvp.array8` and `baseline.int.array16` read 0 B
  under AOT (and 49.64/88 under JIT) because both compilers stack-allocate the array — those two
  baselines are not measurable and are excluded from the tables.

## PicoNode.Http

| hot path | JIT B/op (range) | AOT B/op | class | mechanism |
|---|---|---|---|---|
| `HttpRequestLineParser.TryParse` (GET + query) | 136 (—) | 136 | `[不可删]` ×3 | `target`/`path`/`queryString` strings, `HttpRequestLineParser.cs:57,58,60`; `method` is interned (`LookupKnownMethod`) |
| `HttpHeaderParser.ParseHeaders`, 5 headers | 560 (—) | 560 | `[不可删]` | `HttpRequestHeaders` storage 296 (`HttpRequestHeaders.cs:47-48`: `KeyValuePair[8]` + `int[16]`; capacity 8 for a 5-header request leaves 48 B slack) + 5 value strings ~264 via `Encoding.ASCII.GetString` (`HttpHeaderParser.cs:171`). Known names are borrowed constants → no name strings |
| `HttpRequestParser.Parse`, GET, 5 headers | 856 (—) | 856 | `[不可删]` 776 / **`[多余]` 80** | = line 136 + headers 560 + `HttpRequest` 144 + lookup face 32 + alignment. **80 B is garbage**: `HttpRequest.Headers` initialiser `new Dictionary<string,string>(OrdinalIgnoreCase)` (`HttpRequest.cs:46-47`) is replaced by `Headers = headers.Lookup` on every parse path (`HttpBodyParser.cs:36,79`) — measured `baseline.dictionary.string.ctor` = 80 |
| `Parse`, POST + 256 B body | 960 (—) | 960 | `[不可删]` | 856 + `ReadOnlySequenceStream` (`HttpBodyParser.cs:87`); `Body` stays lazy |
| `Parse`, chunked, 2 × 128 B | 1432 (—) | 1432 | `[多余]` ~600 / `[不可删]` body 256 | +576 over POST: `new ArrayBufferWriter<byte>()` 320 (`HttpBodyParser.cs:101`) + `WrittenSpan.ToArray()` 280 (`HttpBodyParser.cs:186`) + `new MemoryStream(body)` 88 (`HttpBodyParser.cs:198`) — the writer and its copy are pure intermediates, and the non-chunked path already proves a `ReadOnlySequence`-backed stream works |
| `HttpResponseSerializer.Serialize`, 2 headers, 256 B body | 440 (—) | 440 | **`[多余]` 136** / `[不可删]` 304 | `ArrayBufferWriter<byte>` wrapper 40 (`HttpResponseSerializer.cs:31`, its array is the returned header bytes) + two `BufferSegment` linked-list nodes 96 (`HttpResponseSerializer.cs:44-46`) to stitch headers + body |
| `Serialize(..., omitBody: true)` | 344 (—) | 344 | mixed | body delta 440−344 = **96 B for the two `BufferSegment`s** |
| `Serialize`, 0 headers, 0 body | 272 (—) | 272 | `[多余]` 40 | the writer wrapper alone; the 232 B array is the status line/`Content-Length` being returned |
| `SerializeChunkedHeaders` | 408 (—) | 408 | mixed | same writer, one extra header, fixed 256 B capacity |
| `Http2FrameCodec.TryReadFrame` (WINDOW_UPDATE) | 56 (—) | 56 | `[不可删]` | the returned `Http2Frame` object; payload is a view of the input (no copy) |
| `Http2FrameCodec.WriteFrame` | 0 | 0 | — | at floor |
| `Http2FrameCodec.EncodeFrame` | 40 (—) | 40 | `[不可删]` | the returned frame bytes |
| `HpackEncoder.Encode`, 4 headers | 761.49 (—) | 761.49 | **`[多余]` ~312 + per-string buffers** | `new ArrayBufferWriter<byte>()` (`HpackEncoder.cs:61`) + `WrittenMemory.ToArray()` (`:63`) + one `new byte[(bits+7)/8]` per Huffman-encoded literal (`HuffmanCodec.cs:341`) |
| `HpackDecoder.Decode`, 4 headers | 928 (—) | 928 | mostly `[不可删]` | `out List<(string,string)>` is the returned header list + one `Encoding.ASCII.GetString` per field (`HpackDecoder.cs:252`) |
| `WebSocketFrameCodec.TryReadFrame`, 64 B masked | 128 (—) | 128 | `[不可删]` | the returned `WebSocketFrame`; payload is a `Slice` (no copy, `:155`) |
| `WebSocketFrameCodec.WriteFrame` | 0 | 0 | — | at floor |
| `WebSocketFrameCodec.EncodeFrame`, 64 B | 96 (—) | 96 | `[不可删]` | the returned frame bytes |
| `HttpRouter.HandleAsync`, exact match | 0 | 0 | — | at floor (`RouteTable.TryMatch` uses `GetAlternateLookup<ReadOnlySpan<char>>`) |
| HTTP/1 request end-to-end, synchronous transport | 1296 (—) | 1296 | 1200 / **96+** | exactly parse 856 + serialize 440: the protocol plumbing adds nothing on a transport that never suspends |
| HTTP/1 request end-to-end, **real loopback socket** | 1512.11 (1512.00–1515.87) | 1555.23 (1512.00–1555.42) | **`[多余]` ≈ 216** | 1512 − 1296: two suspensions per request, ≈108 B each — `Http1ConnectionProcessor.HandleRequestAsync` (`Http1ConnectionProcessor.cs:132`) and `SendResponseAsync` (`:466`), both `async ValueTask` awaiting the socket write. This is the same shape the echo path already fixed |

## PicoWeb

| hot path | JIT B/op (range) | AOT B/op | class | mechanism |
|---|---|---|---|---|
| `WebContext.Create` | 104 (—) | 104 | `[不可删]` | the request's context object |
| `context.Items` first access | 184 (—) | 184 | **`[多余]` 80** when used | `Items` lazily allocates a `Dictionary<string,object?>` (`WebContext.cs:74`); opt-in by consumer, but a single key costs a whole dictionary |
| pipeline, exact route, 0 middleware | 1400 (—) | 1400 | 1296 + 104 | = protocol 1296 + context 104: the pipeline itself allocates 0 |
| pipeline, exact route, 3 middleware | 1400 (—) | 1400 | — | middleware compose at `Build()` (`WebApp.cs:120-128`), **0 B per request** |
| pipeline, parameterised route `{id}` | 1824 (—) | 1824 | **`[多余]`-shaped 424** | `RadixTree` materialises a `Dictionary<string,string>` of route values per request (`WebRouter.cs:118`) — part of the public `RouteValues` contract, but 424 B for one `{id}` |
| `WebResults.Json(200, 37 B json)` | 640 (—) | 640 | **`[多余]` ~528** / `[不可删]` 112 | `HttpResponse` object 48 + the **throwaway** default `Headers = new()` (`HttpResponse.cs:22`, 160) + the real `HttpHeaderCollection` with one header **368** (`HttpHeaderCollection.cs:4-5`: `List` + `Dictionary` + `KeyValuePair[4]` + buckets + entries, all allocated for a single header) + the UTF-8 body 64 |
| SSE `WriteJsonAsync` per event | 0 | 0 | — | at floor (already guarded by `SseConnectionTests`) |
| PicoDI scope create + dispose (real `SvcContainer`) | 296 (—) | 296 | `[不可删]` | the per-request DI scope itself; owned by PicoDI, not by PicoWeb |
| PicoWeb request end-to-end, **real loopback socket** | 2096.00 (2096.00–2096.11) | 2096.00 (2096.00–2139.42) | — | = protocol 1512 + context 104 + response ~480 (the response's default-headers garbage is partly eliminated by the JIT in this shape, hence 480 not 640) |

## What the numbers say

1. **Nothing here is 100x away.** HTTP/1 per request is 1296 B (JIT = AOT), of which ~1200 is the
   request/response object graph and the header strings a caller receives. The removable part is
   ~4-16 % of a request; the loopback async boxes add another ~216 B.
2. **PicoJsonRpc's encode path is the one real "order of magnitude" opportunity**: 848 B of 1672
   (51 %) per frame is our own intermediate -- a writer, a copy out of it, a UTF-8 copy of the
   payload, and then `NdjsonFramer` copying the whole frame again.
3. **`HttpHeaderCollection` is the biggest single removable block on the response side**: 368 B for
   one header (a `List` + a `Dictionary` + three arrays), plus 160 B of throwaway default headers per
   response built with a collection expression. A JSON response costs 640 B of which 112 is payload.
4. **Already at the floor and not to be touched**: exact-route matching, the middleware chain, SSE
   per event, HTTP/2 and WebSocket frame *writing*, and the HPACK/HTTP/2 read views.
5. **JIT and AOT agree on every structural allocation.** The only differences are a 96 B payload
   branch inside `JsonRpcWire.Encode` (JIT pays it, AOT does not) and the two stack-allocating
   baselines. Tiering neither hides nor adds a removable allocation.

## Ranked candidates for step 2 (predicted, not yet measured)

| # | change | pre-registered prediction | why it is (or is not) clean |
|---|---|---|---|
| 1 | `NdjsonFramer.Encode` + `JsonRpcWire.Encode`: one writer instead of `ArrayBufferWriter` + `ToArray`; append the NDJSON terminator to that same buffer instead of allocating a second array; write the payload's UTF-8 straight into the writer instead of transcoding to a `byte[]` first | `NdjsonFramer.Encode` 1672 -> <= 800 B/frame (JIT), 1576 -> <= 760 (AOT): **>= 52 % lower**. Floor = the ~456 B inside PicoJetson's `JsonWriter` + the returned frame bytes (264) | no lifetime problem: the returned array is the result, the writer is local, and the wire bytes do not move (the fixture `wire-v1.ndjson` must stay byte-identical) |
| 2 | `HttpHeaderCollection`: allocate the entry array on first `Add` instead of in the constructor, start it at 2 slots, and build the `Dictionary` index only on the first `TryGetValue` (linear scan below ~4 entries) | one-header response 368 -> <= 160 B (**-57 %**); `WebResults.Json` 640 -> <= 420 (**-34 %**); loopback PicoWeb request 2096 -> <= 1750 (**-17 %**, above the band) | no public-API change (`IReadOnlyList` + `TryGetValue` semantics unchanged); enumeration order is the array order either way |
| — | `HttpRequest.Headers` default `new Dictionary(...)` (80 B, replaced on every parse) | 856 -> 776 (**-9 %**) -- **below the 15 % band: not a candidate on its own** | trivial, but not worth a measurement round by itself |
| — | chunked body: `MemoryStream(body)` -> the existing `ReadOnlySequenceStream` (88 B) | 1432 -> 1344 (**-6 %**) -- **below the band** | the `ToArray()` copy (280 B) cannot go without a buffer-release protocol: `Body`/`BodyStream` outlive the parse, and `ArrayBufferWriter` cannot surrender its array |
| — | `HttpResponseSerializer`'s two `BufferSegment`s (96 B, -22 % of `Serialize`) | **rejected as a win**: removing them means copying the body into the header buffer, and the exact-sized array that would take (232 + body -> 512, 536 B) costs *more* than the two nodes unless the buffer is rented -- which needs a release protocol `Serialize`'s return type cannot express | measured, not assumed: 344 (`omitBody`) + 96 (segments) vs a 536 B single array |

## Step 2 — what the two candidates actually measured

The table above is the registration (written before any code changed). This section is what the
implementations cost, on the same machine and the same probe, three independent processes per row,
JIT and NativeAOT published separately. `<15 %` is the no-result band this repository uses; every
row below clears it unless it says otherwise.

### Candidate 1 — `NdjsonFramer.Encode` + `JsonRpcWire.Encode`

One growable buffer per frame (`JsonFrameBuffer`, `ArrayPool`-backed, copied out once and returned),
the NDJSON terminator written into the last byte of that same output array, and the payload's UTF-8
in a stack/pool scratch span instead of a heap array.

| | before | after | delta | pre-registered |
|---|---|---|---|---|
| `rpc.ndjson.encode.request.300b`, JIT | 1672.00 | **392.00** | −76.6 % | ≤ 800 — **hit** |
| `rpc.ndjson.encode.request.300b`, AOT | 1576.00 | **296.00** | −81.2 % | ≤ 760 — **hit** |
| `rpc.wire.encode.request.300b` (no terminator), JIT | 1408.00 | **392.00** | −72.2 % | — |
| `rpc.wire.encode.request.300b`, AOT | 1312.00 | **296.00** | −77.4 % | — |

Where the 1576 went, measured one piece at a time rather than inferred from the total:

| piece | AOT bytes |
|---|---|
| `ArrayBufferWriter` object + its 256-byte array | 312 |
| a **second** array: the root `{` is committed at depth 0 (the writer's `CommitBare` flushes it), so the next `GetSpan(256)` sees 255 free bytes, asks for 256 and the buffer grows to 512 | 536 |
| `Encoding.UTF8.GetBytes` of the payload text, purely to parse it once | 200 |
| `WrittenSpan.ToArray()` | 264 |
| `NdjsonFramer` copying that into an array one byte longer | 264 |

296 after = the 264-byte returned frame (237 bytes + header) + the 32-byte buffer object. The 96 B
that separates JIT (392) from AOT (296) is the payload branch this path already paid before the
change — 1672 − 1576 = 96 then, 392 − 296 = 96 now — so it is not something the change introduced.

The first cut of this was **wrong in a way only a large frame exposed**: `IBufferWriter.Write` calls
`GetSpan()` with no size hint once the span it was handed is consumed, and an empty answer is a hard
`ArgumentOutOfRangeException(nameof(writer))` rather than a retry. The guard short-circuited on a 0
hint, so a 513-byte frame threw while a 236-byte one was fine.

### Candidate 2 — `HttpHeaderCollection`

Entry array on the first `Add` (two slots), index built on the first lookup of a collection with at
least four entries.

| | before | after | delta | pre-registered |
|---|---|---|---|---|
| one-header collection | 368.00 | **96.00** | −73.9 % | ≤ 160 — **hit** |
| `WebResults.Json(200, 37 B)` | 640.00 | **264.00** | −58.8 % | ≤ 420 — **hit** |
| loopback PicoWeb GET, JIT | 2096.00 | **1720.00** | −17.9 % | ≤ 1750 — **hit** |
| loopback PicoWeb GET, AOT | 2096.00 (2096.00–2139.42) | **1720.00–1796.24** (median 1720.19, n = 7) | −17.9 % at the median, −14.3 % at the worst | ≤ 1750 — **at the ceiling, inside the row's own spread** |

The rows that explain the rest, and the cost of the threshold:

| | JIT bytes | AOT bytes |
|---|---|---|
| empty collection (the object alone) | 40.00 | 0 (ILC stack-allocates it: not measurable) |
| one header | 96.00 | 96.00 |
| three headers (array doubled to 4 slots, still no dictionary) | 184.00 | 184.00 |
| five headers + a lookup (index built) | 664.00 | 664.00 |

`web.results.json` decomposes exactly: 104 (the `HttpResponse` object) + 96 (the one-header
collection) + 64 (the UTF-8 body) = 264. `HttpResponse.Headers`' default `new()` was itself 112 B of
throwaway (a `List` + a `Dictionary` for an empty collection) and is now 40.

**The loopback AOT row needs its spread, not a single number — this section first reported it wrong.**
It said `1763.42` because three runs happened to agree; seven independent processes give 1720.00,
1720.00, 1720.00, 1720.19, 1720.19, 1763.42, 1796.24 (median 1720.19, mode 1720.00, spread 76 B).
That is not this change's noise: the baseline row in the registration above was itself a range
(2096.00–2139.42) for the same reason — the async state machines a real socket forces suspend a
different number of times per run, and every suspension that happens is a box. So the honest
statement is that the AOT row sits **at** the ≤ 1750 ceiling — at the median and in five of seven
runs, −17.9 % at the median and −14.3 % at the worst — and that the row's resolution (±76 B) is
several times anybody's margin: 13.4 B is not a quantity this row can measure, in either direction.
The JIT row is the one to quote: 1720.00 in every run, before and after the version-counter work
below.

Why AOT sits higher at all is unchanged from the registration: the AOT protocol side measures 1555
against 1512 on JIT (its own suspension boxes, not this work), so the same 376 B response-side saving
lands higher. The registered arithmetic (`2096 − (368 − 112) = 1840`) was also pessimistic about the
response itself, which lost 376 B rather than 256.

**What candidate 2 moved, and what it deliberately did not.** Two details of this class are
caller-visible contracts rather than storage choices, and both survive the rewrite:

- **`GetValues` throws `InvalidOperationException` when the collection is modified while its iterator
  is in flight.** The list-backed implementation inherited that from `List<T>.Enumerator`'s version
  check. An index-based iterator left alone enumerates a collection that grew underneath it and
  returns different values — a change from "fails loudly" to "quietly different", which no allocation
  win is allowed to make. It is kept with one `int` counter bumped in `Add` and compared once per
  step: **zero allocation**, and the object stays in the same size class (16-byte header + `_entries`
  + `_index` + `_count` + `_version` = 40 B, exactly what the empty-collection row measures), so **no
  row above moved** — re-measured after the counter was added, not assumed. Pinned by
  `GetValues_throws_when_the_collection_is_modified_mid_enumeration` and mutation-proven twice:
  deleting the check and deleting the increment each turn that test red with the other 24 green.
- **The `int` indexer keeps `List<T>`'s `ArgumentOutOfRangeException`**, not an array's
  `IndexOutOfRangeException`, for the same reason: callers can catch the type.

Enumeration order, `IReadOnlyList`, `Count` and `TryGetValue` are unchanged.

### Not touched, as registered

`HttpResponseSerializer`'s two `BufferSegment`s, `HttpRequest`'s default dictionary, the chunked
body's `MemoryStream`, exact-route matching, the middleware chain, SSE per event, HTTP/2 and WebSocket
frame writing, and the HPACK/HTTP-2 read views — all unchanged, all still measured in the tables
above at their original numbers.
