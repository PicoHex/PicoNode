namespace PicoNode.Http;

/// <summary>
/// The response/upgrade header collection: insertion-ordered
/// <see cref="IReadOnlyList{T}"/> access, case-insensitive lookup, and duplicate
/// keys preserved as separate entries (first one wins on lookup).
/// <para>
/// Both stores are LAZY, because the shape this type is used in is one or two
/// headers, not a populated map. Measured on the ordinary JSON response path, a
/// one-header collection used to cost 368 bytes: a <c>List&lt;KeyValuePair&gt;</c>
/// (32) whose first <c>Add</c> allocates a four-slot array (88), and a
/// <c>Dictionary&lt;string,int&gt;</c> built in the constructor for the benefit of a
/// lookup that may never happen — the object (80), its buckets (40) and its entries
/// (96). Now the entry array is allocated on the first <c>Add</c> with two slots,
/// and the index is built on the first <em>lookup</em> of a collection big enough to
/// need one.
/// </para>
/// <para>
/// Which is why the threshold exists: below <see cref="IndexThreshold"/> entries a
/// scan of two or three keys costs less than a hash of one, and the dictionary's
/// 216 bytes buy nothing. Above it the first lookup pays for the index once and every
/// later one is a hash. Semantics do not move either way — the scan and the index
/// both answer with the FIRST matching entry, so a duplicate key (Set-Cookie) reads
/// back the same value it did, and both enumerate in insertion order.
/// </para>
/// </summary>
public sealed class HttpHeaderCollection : IReadOnlyList<KeyValuePair<string, string>>
{
    /// <summary>Slots in the first entry array. Two headers cover the ordinary
    /// response (Content-Type plus one of Content-Length / Location / Set-Cookie)
    /// without a growth step, and a third costs one doubling.</summary>
    private const int InitialCapacity = 2;

    /// <summary>Entries at which a lookup stops scanning and builds the index.</summary>
    private const int IndexThreshold = 4;

    /// <summary>The shared empty array until the first <c>Add</c> — no allocation for
    /// a collection nothing is written to (a response carrying no headers still
    /// constructs one through <see cref="HttpResponse.Headers"/>).</summary>
    private KeyValuePair<string, string>[] _entries = [];

    private int _count;

    /// <summary>Bumped by every <see cref="Add"/>, read by <see cref="GetValues"/>'s
    /// iterator — the "modified during enumeration" contract the list-backed
    /// implementation had for free and this one has to keep explicitly (see
    /// <see cref="GetValues"/>).</summary>
    private int _version;

    /// <summary>Case-insensitive key to the index of its FIRST entry; null until a
    /// lookup on a collection past <see cref="IndexThreshold"/> builds it.</summary>
    private Dictionary<string, int>? _index;

    public HttpHeaderCollection() { }

    public HttpHeaderCollection(IEnumerable<KeyValuePair<string, string>> items)
    {
        foreach (var (key, value) in items)
        {
            Add(key, value);
        }
    }

    public int Count => _count;

    public KeyValuePair<string, string> this[int index]
    {
        get
        {
            // List<T>'s own exception for the same mistake, because callers could be
            // catching it; an array would throw IndexOutOfRangeException instead.
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return _entries[index];
        }
    }

    public string? this[string key]
    {
        get
        {
            TryGetValue(key, out var value);
            return value;
        }
    }

    public void Add(string key, string value)
    {
        if (_count == _entries.Length)
            Array.Resize(ref _entries, _count == 0 ? InitialCapacity : _count * 2);
        // an index that already exists must see the new entry, and keep the FIRST
        // occurrence of a duplicate — the same rule the scan below applies
        _index?.TryAdd(key, _count);
        _entries[_count] = KeyValuePair.Create(key, value);
        _count++;
        _version++;
    }

    public void Add(KeyValuePair<string, string> item) => Add(item.Key, item.Value);

    public bool TryGetValue(string key, out string? value)
    {
        if (_index is null && _count >= IndexThreshold)
            BuildIndex();
        if (_index is { } index)
        {
            if (index.TryGetValue(key, out var idx))
            {
                value = _entries[idx].Value;
                return true;
            }
            value = null;
            return false;
        }
        for (var i = 0; i < _count; i++)
        {
            if (string.Equals(_entries[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = _entries[i].Value;
                return true;
            }
        }
        value = null;
        return false;
    }

    /// <summary>
    /// Every value stored under <paramref name="key"/>, in insertion order.
    /// <para>
    /// <b>Throws <see cref="InvalidOperationException"/> when the collection is modified
    /// while the enumeration is in flight.</b> That is not new behaviour: the list-backed
    /// implementation this one replaced inherited it from <c>List&lt;T&gt;.Enumerator</c>,
    /// which checks its own version on every <c>MoveNext</c>. Removing the list therefore
    /// means keeping the check by hand — a caller that enumerates values while adding
    /// headers used to fail loudly, and a version that quietly enumerated a collection
    /// that grew underneath it would be an observable change in this class's contract,
    /// not an implementation detail of the storage. One int compare per yielded step, no
    /// allocation.
    /// </para>
    /// </summary>
    public IEnumerable<string> GetValues(string key)
    {
        // Captured when the iterator first runs (the first MoveNext), exactly when
        // List<T>'s enumerator captured its own version — so calling GetValues() and
        // adding BEFORE enumerating stays legal, as it was.
        var version = _version;
        for (var i = 0; i < _count; i++)
        {
            if (version != _version)
                throw new InvalidOperationException(
                    "Collection was modified; enumeration operation may not execute."
                );
            if (string.Equals(_entries[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                yield return _entries[i].Value;
            }
        }
    }

    /// <summary>
    /// Enumerates the ENTRIES, not the array: the array is allowed to carry growth
    /// slack (a one-header collection has two slots) and a default slot is not a
    /// header — handing it out reads as a null Key, which is how the HTTP/2 response
    /// path found this the first time. Bounded by <see cref="Count"/>, so the slots
    /// past it stay invisible.
    /// </summary>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
    {
        for (var i = 0; i < _count; i++)
            yield return _entries[i];
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
        GetEnumerator();

    private void BuildIndex()
    {
        var index = new Dictionary<string, int>(_count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _count; i++)
            index.TryAdd(_entries[i].Key, i);
        _index = index;
    }
}
