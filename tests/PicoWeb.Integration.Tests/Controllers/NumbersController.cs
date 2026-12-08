using PicoJetson;
using PicoNode.Web;

namespace PicoWeb.Integration.Tests.Controllers;

// The runtime half of the re-spelling (task sg-bytes): this controller exists so the generated
// 404 path and the generated JSON path are exercised over a real socket, not only asserted as
// text. Both are idioms the byte-size work hoisted into shared helpers, so "the text changed and
// it still compiles" is not enough — the status code and the body bytes have to be the same ones
// the old spelling produced.
public class NumbersController
{
    // GET /api/numbers/value/{id} — an `int` route parameter, so the generated handler runs the
    // parse guard: `42` parses (200), `img.png` does not (404, never a FormatException -> 500).
    public HtmlResult GetValue(int id) => new HtmlResult($"<h1>value {id}</h1>");

    // GET /api/numbers/dto — a non-IWebResult return, so the generated handler serialises it
    // through PicoJetson and answers 200 with a JSON body.
    public NumberDto GetDto() => new NumberDto { Id = 7, Label = "seven" };
}

[PicoJsonSerializable]
public sealed class NumberDto
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
}
