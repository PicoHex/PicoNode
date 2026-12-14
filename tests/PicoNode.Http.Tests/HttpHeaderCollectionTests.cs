namespace PicoNode.Http.Tests;

public sealed class HttpHeaderCollectionTests
{
    // ── Empty collection ──────────────────────────────────────────

    [Test]
    public async Task Empty_collection_TryGetValue_returns_false()
    {
        var headers = new HttpHeaderCollection();

        var found = headers.TryGetValue("X-Custom", out var value);

        await Assert.That(found).IsFalse();
        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Empty_collection_indexer_returns_null()
    {
        var headers = new HttpHeaderCollection();

        var value = headers["X-Custom"];

        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Empty_collection_Count_is_zero()
    {
        var headers = new HttpHeaderCollection();

        await Assert.That(headers.Count).IsEqualTo(0);
    }

    // ── Single value ──────────────────────────────────────────────

    [Test]
    public async Task Single_value_TryGetValue_returns_correct_value()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");

        var found = headers.TryGetValue("Content-Type", out var value);

        await Assert.That(found).IsTrue();
        await Assert.That(value).IsEqualTo("text/plain");
    }

    [Test]
    public async Task Single_value_indexer_returns_correct_value()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");

        var value = headers["Content-Type"];

        await Assert.That(value).IsEqualTo("text/plain");
    }

    // ── Case-insensitivity ────────────────────────────────────────

    [Test]
    public async Task Case_insensitive_TryGetValue_lowercase_key_matches_mixed_case_header()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");

        var found = headers.TryGetValue("content-type", out var value);

        await Assert.That(found).IsTrue();
        await Assert.That(value).IsEqualTo("text/plain");
    }

    [Test]
    public async Task Case_insensitive_indexer_lowercase_key_matches_mixed_case_header()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "application/json");

        var value = headers["content-type"];

        await Assert.That(value).IsEqualTo("application/json");
    }

    // ── Duplicate headers (Set-Cookie) ────────────────────────────

    [Test]
    public async Task Duplicate_headers_GetValues_returns_all_values()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Set-Cookie", "b=2");
        headers.Add("Set-Cookie", "c=3");

        var values = headers.GetValues("Set-Cookie");

        await Assert.That(values).IsNotNull();
        var list = values.ToList();
        await Assert.That(list.Count).IsEqualTo(3);
        await Assert.That(list[0]).IsEqualTo("a=1");
        await Assert.That(list[1]).IsEqualTo("b=2");
        await Assert.That(list[2]).IsEqualTo("c=3");
    }

    [Test]
    public async Task Duplicate_headers_TryGetValue_returns_first_occurrence()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Set-Cookie", "b=2");
        headers.Add("Set-Cookie", "c=3");

        var found = headers.TryGetValue("Set-Cookie", out var value);

        await Assert.That(found).IsTrue();
        await Assert.That(value).IsEqualTo("a=1");
    }

    [Test]
    public async Task Duplicate_headers_indexer_returns_first_occurrence()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Set-Cookie", "b=2");

        var value = headers["Set-Cookie"];

        await Assert.That(value).IsEqualTo("a=1");
    }

    [Test]
    public async Task Duplicate_headers_Count_reflects_including_duplicates()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Set-Cookie", "b=2");

        await Assert.That(headers.Count).IsEqualTo(3);
    }

    // ── IReadOnlyList enumeration (preserves insertion order) ─────

    [Test]
    public async Task Enumeration_preserves_insertion_order()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");
        headers.Add("Set-Cookie", "a=1");
        headers.Add("Content-Length", "42");
        headers.Add("Set-Cookie", "b=2");

        var list = headers.ToList();

        await Assert.That(list.Count).IsEqualTo(4);
        await Assert.That(list[0].Key).IsEqualTo("Content-Type");
        await Assert.That(list[0].Value).IsEqualTo("text/plain");
        await Assert.That(list[1].Key).IsEqualTo("Set-Cookie");
        await Assert.That(list[1].Value).IsEqualTo("a=1");
        await Assert.That(list[2].Key).IsEqualTo("Content-Length");
        await Assert.That(list[2].Value).IsEqualTo("42");
        await Assert.That(list[3].Key).IsEqualTo("Set-Cookie");
        await Assert.That(list[3].Value).IsEqualTo("b=2");
    }

    [Test]
    public async Task IReadOnlyList_indexer_by_int_works()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");
        headers.Add("Content-Length", "42");

        var first = headers[0];
        var second = headers[1];

        await Assert.That(first.Key).IsEqualTo("Content-Type");
        await Assert.That(first.Value).IsEqualTo("text/plain");
        await Assert.That(second.Key).IsEqualTo("Content-Length");
        await Assert.That(second.Value).IsEqualTo("42");
    }

    // ── Constructor from IEnumerable<KVP> ─────────────────────────

    [Test]
    public async Task Constructor_from_enumerable_populates_all_headers()
    {
        var source = new[]
        {
            KeyValuePair.Create("Content-Type", "text/html"),
            KeyValuePair.Create("Content-Length", "100"),
            KeyValuePair.Create("Set-Cookie", "x=1"),
            KeyValuePair.Create("Set-Cookie", "y=2"),
        };

        var headers = new HttpHeaderCollection(source);

        await Assert.That(headers.Count).IsEqualTo(4);
        var found = headers.TryGetValue("content-type", out var ct);
        await Assert.That(found).IsTrue();
        await Assert.That(ct).IsEqualTo("text/html");
        await Assert.That(headers.GetValues("Set-Cookie").Count()).IsEqualTo(2);
    }

    // ── Missing key ───────────────────────────────────────────────

    [Test]
    public async Task Missing_key_TryGetValue_returns_false_and_null_value()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");

        var found = headers.TryGetValue("X-Missing", out var value);

        await Assert.That(found).IsFalse();
        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Missing_key_indexer_returns_null()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");

        var value = headers["Authorization"];

        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Missing_key_GetValues_returns_empty()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");

        var values = headers.GetValues("X-Missing");

        await Assert.That(values).IsNotNull();
        await Assert.That(values.Any()).IsFalse();
    }

    // ── Modified during enumeration ───────────────────────────────

    /// <summary>
    /// <see cref="HttpHeaderCollection.GetValues"/> throws when the collection is modified
    /// while its iterator is in flight — the contract the list-backed implementation had for
    /// free (<c>List&lt;T&gt;.Enumerator</c>'s version check) and which the index-based
    /// iterator has to keep by hand now that the list is gone.
    /// <para>
    /// This is the evidence that candidate 2 did not change observable behaviour: the
    /// version counter exists for exactly this, and a collection that grew under a live
    /// enumeration is a caller bug this class reports rather than hides.
    /// </para>
    /// </summary>
    [Test]
    public async Task GetValues_throws_when_the_collection_is_modified_mid_enumeration()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Set-Cookie", "a=1");
        headers.Add("X-Other", "noise");
        headers.Add("Set-Cookie", "b=2");

        var seen = new List<string>();
        await Assert
            .That(() =>
            {
                foreach (var value in headers.GetValues("Set-Cookie"))
                {
                    seen.Add(value);
                    if (seen.Count == 1)
                    {
                        headers.Add("Set-Cookie", "c=3");
                    }
                }
            })
            .Throws<InvalidOperationException>();

        // the first value was yielded before the modification, and the iterator stopped there
        await Assert.That(seen.Count).IsEqualTo(1);
        await Assert.That(seen[0]).IsEqualTo("a=1");
        // the collection itself is unharmed, and a fresh enumeration sees all three
        await Assert.That(headers.GetValues("Set-Cookie").Count()).IsEqualTo(3);
    }

    // ── Performance (smoke test, not a benchmark) ─────────────────

    [Test]
    public async Task Repeated_TryGetValue_on_populated_collection_is_stable()
    {
        var headers = new HttpHeaderCollection();
        for (var i = 0; i < 20; i++)
        {
            headers.Add($"X-Header-{i:D4}", $"value-{i}");
        }

        for (var iteration = 0; iteration < 1000; iteration++)
        {
            for (var i = 0; i < 20; i++)
            {
                var found = headers.TryGetValue($"x-header-{i:D4}", out var value);
                await Assert.That(found).IsTrue();
                await Assert.That(value).IsEqualTo($"value-{i}");
            }
        }
    }

    // ── The array's growth slack is not entries ───────────────────

    /// <summary>
    /// The entry array is allocated with slack (two slots for the first header, then
    /// doubling), so <see cref="HttpHeaderCollection.Count"/> and the array's length
    /// disagree for one- and three-header collections. Enumerating the ARRAY instead of
    /// the entries hands out the empty slots as headers with a null Key — which is not a
    /// wrong count, it is a NullReferenceException in the first consumer that reads a
    /// Key (the HTTP/2 response writer, in the suite this was found by).
    /// </summary>
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(5)]
    public async Task Enumeration_yields_entries_and_never_the_growth_slack(int count)
    {
        var headers = new HttpHeaderCollection();
        for (var i = 0; i < count; i++)
        {
            headers.Add($"X-Header-{i}", $"value-{i}");
        }

        var list = headers.ToList();

        await Assert.That(list.Count).IsEqualTo(count);
        for (var i = 0; i < count; i++)
        {
            await Assert.That(list[i].Key).IsEqualTo($"X-Header-{i}");
            await Assert.That(list[i].Value).IsEqualTo($"value-{i}");
        }
        await Assert.That(headers[^1].Key).IsEqualTo($"X-Header-{count - 1}");
    }

    /// <summary>
    /// The lookup index is built lazily and must stay authoritative once it exists: an
    /// entry added AFTER that point has to be visible to the next lookup, and a duplicate
    /// key added after it must still read back the FIRST occurrence. A stale index is
    /// silent in the obvious direction (the lookup that built it still works) and only
    /// shows up on the next key.
    /// </summary>
    [Test]
    public async Task Index_built_by_a_lookup_sees_entries_added_afterwards()
    {
        var headers = new HttpHeaderCollection();
        for (var i = 0; i < 4; i++)
        {
            headers.Add($"X-Num-{i}", $"v{i}");
        }

        // builds the index
        await Assert.That(headers.TryGetValue("x-num-0", out var first)).IsTrue();
        await Assert.That(first).IsEqualTo("v0");

        headers.Add("X-Late", "late");
        headers.Add("X-Num-0", "later");

        await Assert.That(headers.TryGetValue("x-late", out var late)).IsTrue();
        await Assert.That(late).IsEqualTo("late");
        await Assert.That(headers.TryGetValue("X-NUM-0", out var stillFirst)).IsTrue();
        await Assert.That(stillFirst).IsEqualTo("v0");
        await Assert.That(headers.Count).IsEqualTo(6);
        await Assert.That(headers.GetValues("x-num-0").Count()).IsEqualTo(2);
    }

    // ── GetEnumerator returns KVP ─────────────────────────────────

    [Test]
    public async Task GetEnumerator_yields_all_items()
    {
        var headers = new HttpHeaderCollection();
        headers.Add("Content-Type", "text/plain");
        headers.Add("Content-Length", "42");

        var count = 0;
        foreach (var kvp in headers)
        {
            count++;
            await Assert.That(kvp.Key).IsNotEmpty();
            await Assert.That(kvp.Value).IsNotEmpty();
        }

        await Assert.That(count).IsEqualTo(2);
    }
}
