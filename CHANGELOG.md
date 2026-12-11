# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [3.0.0]

New data structures, BCL collection interfaces, more Roaring operations, and a smaller public API. The breaking
changes are all small; most code compiles against 3.0 unchanged.

### Migrating from 2.x

| 2.x | 3.0 |
|---|---|
| `BubbleSort.Sort(span)` | Removed. Use `QuickSort.Sort(span)`, or `MergeSort.Sort(span)` if you need a stable sort |
| `HeapSort.Sort(span)` | No longer public. `QuickSort` already falls back to heapsort, so its worst case is O(n log n); use `QuickSort.Sort(span)` |
| `InsertionSort.Sort(span)` | No longer public. `QuickSort` uses insertion sort for small ranges; use `MergeSort.Sort(span)` for a stable sort |
| `RoaringBitmapBuilder.Create(values)` | `RoaringBitmap.Create(values)`. Collection expressions (`RoaringBitmap ids = [1, 2, 3];`) work as before |
| `BTreeDictionary.Keys` / `.Values` returned `IEnumerable<T>` | They return `KeyCollection` / `ValueCollection`: live views with O(1) `Count`, `Contains`, `CopyTo`, positional `Keys[i]` / `Values[i]` in O(log n), and allocation-free enumeration. They still implement `IEnumerable<T>`, so code that only enumerates compiles unchanged; recompile, as the return type changed |
| `Trie.Keys` / `.Values` returned `IEnumerable<T>` | They return `KeyCollection` / `ValueCollection` (as above, without positional access) |
| Payloads saved with `ToBytes()` by 2.x (`BloomFilter`, `BinaryFuseFilter`, `HyperLogLog`, `CountMinSketch`, `TDigest`) | Not readable by 3.0: `FromBytes` throws `ArgumentException`. Rebuild the structures from their source data and save them again. `RoaringBitmap` uses the standard Roaring format and is unaffected |

### Added
- **Collections**
  - `RangeSet<T>`: canonical half-open ranges with add/remove, `Contains`, `Overlaps`, union, intersection and
    difference (#5).
  - `FenwickTree<T>`: prefix and range sums in O(log n) for any `INumber<T>`, with `LowerBound` / `UpperBound` for
    weighted sampling (#7).
  - `BTreeDictionary` and `Trie` implement `IDictionary<TKey, TValue>`; `BTreeSet` implements `ISet<T>` and
    `IReadOnlySet<T>` (`UnionWith`, `IntersectWith`, `IsSubsetOf`, … and `CopyTo`).
  - `RoaringBitmap`: in-place `UnionWith` / `IntersectWith` / `ExceptWith` / `SymmetricExceptWith` (unchanged
    containers are kept, not copied), `IntersectionCount` / `UnionCount` / `Overlaps` / `IsSubsetOf` without building
    the result, `RemoveRange`, and `RoaringBitmap.Union(...)` of many bitmaps at once.
- **Graphs** (new namespace `Bojalib.Graphs`)
  - `ShortestPaths`: breadth-first search, Dijkstra (any `INumber` weight), Dial's algorithm for small integer
    weights, and A* (`TryFindPath`, with or without a heuristic). All accept several sources, optionally with
    different start distances, write distances and predecessors into caller-provided spans, and are allocation-free;
    `PathTo` rebuilds a path.
  - The graphs are your own: `IGraph` / `IWeightedGraph<TWeight>` list a node's neighbors on demand and may be
    `ref struct`s holding spans. `GetNeighbors` / `GetEdges` return a span: either the buffer they were given or the
    graph's own storage, so a stored graph is read without copying. `GridGraph` (4- or 8-connected, with `Distance`
    and an A* heuristic) and `AdjacencyGraph<TWeight>` (compact edge-list graph) are included.
- **Text** (new namespace `Bojalib.Text`)
  - `AhoCorasick<TValue>`: compiled multi-pattern matcher reporting every (overlapping) match with its pattern and
    value, allocation-free (#4).
- **Probabilistic**
  - `CuckooFilter<T>`: set membership with deletion (#8).
  - `MinHash<T>`: Jaccard similarity from fixed-size, mergeable, serializable signatures (#9).

### Changed
- Every `ToBytes()` payload in `Bojalib.Probabilistic` starts with a 4-byte header: `B`, `J`, the structure's type
  and its format version. `FromBytes` now rejects another structure's bytes ("the data holds a HyperLogLog"),
  foreign data and newer format versions instead of loading them as garbage, and future formats can change
  without silently misreading old data. The exact bytes of each format are pinned by tests.
- Package validation now checks every build against the previous release, so unintended breaking changes fail to
  pack.

## [2.0.0]

A redesign. Bojalib is now a single package with a consistent, .NET-style API; nearly every public type changed.

### Migrating from 1.x / the `Bojalib.Core.*` packages

`Bojalib.Core.Collections`, `Bojalib.Core.Collections.Generic`, `Bojalib.Core.IO` and `Bojalib.Core.Sorting`
are deprecated — install `Bojalib` instead. Trimmed / Native AOT publishes only keep the types you use.

| 1.x | 2.0 |
|---|---|
| `Bojalib.Core.Collections.Generic` namespace | `Bojalib.Collections` |
| `Bojalib.Core.Sorting.Sorting` namespace | `Bojalib.Sorting` |
| `TrieTree<T>` (`InsertWord`, `FindWord`) | `Trie<TValue>` (indexer, `Add`, `TryGetValue`, …) |
| `Node<T>` | Removed. Use your own node type with the `Tree` traversal helpers |
| `Stack<T>`, `CustomQueue<T>` | Removed. Use `System.Collections.Generic.Stack<T>` / `Queue<T>`, or `Deque<T>` |
| `StackEmptyException`, `QueueEmptyException` | Removed with the types above |
| `Quicksort.Sort(int[])` | `QuickSort.Sort<T>(Span<T>)` — arrays still work as-is |
| `Bubblesort.Sort(int[])` | `BubbleSort.Sort<T>(Span<T>)` |
| `Bojalib.Core.IO` namespace, `Locate` | Removed: `Directory.EnumerateDirectories` / `FileSystemEnumerable` cover it |

Requires .NET 10.

### Added
- **Sorting**
  - `QuickSort` is now pattern-defeating quicksort with AVX-512 / AVX2 vectorized partitioning, inlined comparisons,
    SIMD detection of sorted/reversed input and counting sort for 8/16-bit integers — about 2× faster than
    `Span<T>.Sort()` on large random inputs. Also: keys + items overload, generic `TComparer` overload.
  - `ParallelSort`: multithreaded sample sort over `T[]` / `Memory<T>`.
  - Portable 128-bit SIMD partitioning for ARM64 (NEON) and pre-AVX2 x86.
  - `QuickSort.Sort(keys, items)`: SIMD path (stable) for `int`/`uint`/`float` keys.
  - `MergeSort` (stable, adaptive), `RadixSort` (any integer type), `StringSort` (ordinal multikey quicksort),
    `HeapSort`, `InsertionSort`.
  - `Selection.Select` / `Selection.PartialSort` (n-th element, top-k).
  - `SortedSpan.LowerBound` / `UpperBound` / `EqualRange` (branchless) and `IsSorted` (SIMD).
  - All sorts take `Span<T>` with `IComparable<T>`, `IComparer<T>` or `Comparison<T>`.
- **Collections**
  - `RoaringBitmap`: compressed `uint` sets with SIMD set operations and the standard portable Roaring format
    (byte-identical to CRoaring; run containers are read).
  - `BTreeDictionary<TKey, TValue>` / `BTreeSet<T>`: order-statistic B+trees with `GetAt`, `IndexOfKey`,
    `CountLessThan`, `RemoveAt`, floor/ceiling and range enumeration.
  - `Trie<TValue>`: a radix tree implementing `IReadOnlyDictionary<string, TValue>`, with a hash index for
    `Dictionary`-speed exact lookups; span lookups; `ignoreCase`; `ContainsPrefix`, `EnumeratePrefix`,
    `TryMatchLongestPrefix`, `EnumerateMatches` (wildcards), `EnumerateFuzzy` (edit distance); allocation-free
    enumeration.
  - `IndexedPriorityQueue<TKey, TPriority>`, `Deque<T>`, `CircularBuffer<T>`, `IntervalTree<TPoint, TValue>`,
    `DisjointSet` / `DisjointSet<T>`, `LruCache<TKey, TValue>` (single-threaded).
  - `Tree`: `DepthFirst`, `PostOrder`, `BreadthFirst`, `Leaves`, `TryFind`, `TryFindPath`, `Count`, `Height` over any
    node type, given a children function. Pooled stack/queue, no recursion.
  - Collection expressions for `Deque`, `CircularBuffer` and `BTreeSet`.
- **Probabilistic** (`Bojalib.Probabilistic`): `BloomFilter<T>` (SIMD split-block), `BinaryFuseFilter<T>`,
  `HyperLogLog<T>`, `CountMinSketch<T>`, `TDigest` (streaming quantiles), `TopK<T>` (Space-Saving heavy hitters) —
  serializable where it makes sense, with stable hashing for strings and primitives.
- Trimming and Native AOT compatible.

### Fixed
- `Stack.Push` never stored anything (the type is removed in 2.0).
- `Locate.DirectoriesRecursively` dropped nested directories and looped forever on symbolic link cycles (the type
  is removed in 2.0).
- `Quicksort` mis-sorted types whose `CompareTo` returns values other than -1/0/1.
- Sorting threw `NullReferenceException` on `null` elements; they now sort first.
- `TrieTree.FindWord` returned `default` for missing words and prefixes, indistinguishable from a stored default
  value such as the first enum member; empty-string keys were silently dropped; `with` copies shared state.
- `Node` could not be constructed and only enumerated direct children (replaced by `Tree` in 2.0).
