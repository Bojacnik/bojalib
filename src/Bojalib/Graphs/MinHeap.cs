using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Bojalib.Graphs;

/// <summary>A 4-ary min-heap of (priority, node) pairs over a pooled array, for Dijkstra and A*. Stale entries are
/// left in and skipped by the caller (lazy deletion), which is faster than decrease-key on these graphs.</summary>
internal struct MinHeap<TWeight> : IDisposable
    where TWeight : INumber<TWeight>
{
    private Entry[] _items;
    private int _count;

    public MinHeap(int capacity) => _items = ArrayPool<Entry>.Shared.Rent(Math.Max(capacity, 16));

    public void Push(TWeight key, int node)
    {
        if (_count == _items.Length)
        {
            Grow();
        }

        Entry[] items = _items;
        int i = _count++;
        while (i > 0)
        {
            int parent = (i - 1) >> 2;
            Entry above = items[parent];
            if (above.Key <= key)
            {
                break;
            }

            items[i] = above;
            i = parent;
        }

        items[i] = new Entry(key, node);
    }

    public bool TryPop(out TWeight key, out int node)
    {
        if (_count == 0)
        {
            key = default!;
            node = -1;
            return false;
        }

        Entry[] items = _items;
        (key, node) = items[0];
        int count = --_count;
        if (count > 0)
        {
            Entry last = items[count];
            int i = 0;
            while (true)
            {
                int first = (i << 2) + 1;
                if (first >= count)
                {
                    break;
                }

                int best = first;
                TWeight bestKey = items[first].Key;
                int end = Math.Min(first + 4, count);
                for (int c = first + 1; c < end; c++)
                {
                    TWeight k = items[c].Key;
                    if (k < bestKey)
                    {
                        best = c;
                        bestKey = k;
                    }
                }

                if (bestKey >= last.Key)
                {
                    break;
                }

                items[i] = items[best];
                i = best;
            }

            items[i] = last;
        }

        return true;
    }

    private void Grow()
    {
        Entry[] items = ArrayPool<Entry>.Shared.Rent(_count * 2);
        _items.AsSpan(0, _count).CopyTo(items);
        Return();
        _items = items;
    }

    private readonly void Return() =>
        ArrayPool<Entry>.Shared.Return(_items, RuntimeHelpers.IsReferenceOrContainsReferences<TWeight>());

    public void Dispose()
    {
        if (_items is not null)
        {
            Return();
            _items = null!;
        }
    }

    internal readonly record struct Entry(TWeight Key, int Node);
}
