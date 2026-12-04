namespace Rechnungswerk.Schematron.XPath;

/// <summary>An immutable XPath sequence. A single item is stored without an array, the most common case.</summary>
internal readonly struct Sequence
{
    private readonly Item? _single;
    private readonly Item[]? _items;

    private Sequence(Item single)
    {
        _single = single;
        _items = null;
    }

    private Sequence(Item[] items)
    {
        _single = null;
        _items = items;
    }

    public static Sequence Empty => default;

    public static Sequence True { get; } = new(BooleanValue.True);

    public static Sequence False { get; } = new(BooleanValue.False);

    public int Count => _single is not null ? 1 : _items?.Length ?? 0;

    public bool IsEmpty => Count == 0;

    public Item this[int index] => _single is not null
        ? (index == 0 ? _single : throw new ArgumentOutOfRangeException(nameof(index)))
        : _items![index];

    public static Sequence Of(Item item) => new(item);

    public static Sequence Of(bool value) => value ? True : False;

    public static Sequence Of(List<Item> items) => items.Count switch
    {
        0 => Empty,
        1 => new Sequence(items[0]),
        _ => new Sequence(items.ToArray()),
    };

    public static Sequence Of(Item[] items) => items.Length switch
    {
        0 => Empty,
        1 => new Sequence(items[0]),
        _ => new Sequence(items),
    };

    public Enumerator GetEnumerator() => new(this);

    public List<Item> ToList()
    {
        var list = new List<Item>(Count);
        foreach (var item in this)
        {
            list.Add(item);
        }

        return list;
    }

    public struct Enumerator
    {
        private readonly Sequence _sequence;
        private int _index;

        public Enumerator(Sequence sequence)
        {
            _sequence = sequence;
            _index = -1;
        }

        public readonly Item Current => _sequence[_index];

        public bool MoveNext() => ++_index < _sequence.Count;
    }
}
