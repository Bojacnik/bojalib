using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Bojalib.Sorting;

namespace Bojalib.Graphs;

/// <summary>
/// Shortest paths over any <see cref="IGraph"/> or <see cref="IWeightedGraph{TWeight}"/>: breadth-first search,
/// Dijkstra, Dial's algorithm for small integer weights, and A*.
/// </summary>
/// <remarks>
/// <para>
/// The single-source-set searches (<see cref="BreadthFirst{TGraph}"/>, <c>Dijkstra</c>, <c>Dial</c>) write their
/// results into spans you provide and are allocation-free once the shared array pool has warmed up, so they can run
/// thousands of times per frame or per AI decision. Every search accepts several sources at once (nearest exit,
/// nearest base, distance fields).
/// </para>
/// <para>
/// Results: <c>distances[v]</c> is the length of a shortest path from the nearest source to <c>v</c>, or the weight
/// type's <c>MaxValue</c> (<see cref="int.MaxValue"/>) when <c>v</c> is unreachable. If you pass a
/// <c>predecessors</c> span, <c>predecessors[v]</c> is the node before <c>v</c> on such a path, <c>v</c> itself for a
/// source and -1 when unreachable; <see cref="PathTo"/> turns it into a path. Path lengths that reach
/// <c>MaxValue</c> count as unreachable, and integer path lengths that would overflow throw
/// <see cref="OverflowException"/>.
/// </para>
/// </remarks>
public static class ShortestPaths
{
    private const int NotLinked = int.MinValue; // never equal to -1 - bucket

    // Parameter names reported by the shared throw helpers below.
    private const string GraphName = "graph";
    private const string SourcesName = "sources";

    /// <summary>
    /// Breadth-first search: the fewest edges from the nearest of <paramref name="sources"/> to every node, in
    /// O(nodes + edges).
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <param name="graph">The graph.</param>
    /// <param name="sources">The start nodes; may repeat.</param>
    /// <param name="distances">Receives the distance of each node; at least <c>NodeCount</c> long.</param>
    /// <param name="predecessors">Optionally receives each node's predecessor; empty or at least <c>NodeCount</c> long.</param>
    /// <returns>The number of nodes reached, sources included.</returns>
    /// <exception cref="ArgumentException">A span is too short, or the graph reported an invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException">A source is outside [0, NodeCount).</exception>
    public static int BreadthFirst<TGraph>(TGraph graph, ReadOnlySpan<int> sources, Span<int> distances, Span<int> predecessors = default)
        where TGraph : IGraph, allows ref struct
    {
        int n = graph.NodeCount;
        int maxDegree = graph.MaxDegree;
        Prepare(n, maxDegree, distances, predecessors, int.MaxValue);
        distances = distances[..n]; // the bounds check on distances[target] then validates the graph's neighbors
        bool track = !predecessors.IsEmpty;
        int[] queue = ArrayPool<int>.Shared.Rent(Math.Max(n, 1));
        int[] buffer = ArrayPool<int>.Shared.Rent(Math.Max(maxDegree, 1));
        try
        {
            int tail = 0;
            foreach (int source in sources)
            {
                CheckSource(source, n);
                if (distances[source] != 0)
                {
                    distances[source] = 0;
                    if (track)
                    {
                        predecessors[source] = source;
                    }

                    queue[tail++] = source;
                }
            }

            Span<int> neighbors = buffer.AsSpan(0, maxDegree);
            for (int head = 0; head < tail; head++)
            {
                int node = queue[head];
                int next = distances[node] + 1;
                int count = CheckCount(graph.GetNeighbors(node, neighbors), maxDegree);
                for (int i = 0; i < count; i++)
                {
                    int target = neighbors[i];
                    if (distances[target] == int.MaxValue)
                    {
                        distances[target] = next;
                        if (track)
                        {
                            predecessors[target] = node;
                        }

                        queue[tail++] = target;
                    }
                }
            }

            return tail;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(buffer);
            ArrayPool<int>.Shared.Return(queue);
        }
    }

    /// <summary>
    /// Dijkstra's algorithm: the shortest weighted distance from the nearest of <paramref name="sources"/> to every
    /// node, in O((nodes + edges) log nodes).
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <typeparam name="TWeight">The weight type.</typeparam>
    /// <param name="graph">The graph; weights must not be negative.</param>
    /// <param name="sources">The start nodes, each at distance zero; may repeat.</param>
    /// <param name="distances">Receives the distance of each node; at least <c>NodeCount</c> long.</param>
    /// <param name="predecessors">Optionally receives each node's predecessor; empty or at least <c>NodeCount</c> long.</param>
    /// <returns>The number of nodes reached, sources included.</returns>
    /// <exception cref="ArgumentException">A span is too short, or the graph reported a negative or NaN weight or an
    /// invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException">A source is outside [0, NodeCount).</exception>
    /// <exception cref="OverflowException">A path length overflowed <typeparamref name="TWeight"/>.</exception>
    public static int Dijkstra<TGraph, TWeight>(TGraph graph, ReadOnlySpan<int> sources, Span<TWeight> distances, Span<int> predecessors = default)
        where TGraph : IWeightedGraph<TWeight>, allows ref struct
        where TWeight : INumber<TWeight>, IMinMaxValue<TWeight> =>
        DijkstraCore(graph, sources, default, distances, predecessors);

    /// <summary>
    /// Dijkstra's algorithm from sources that start at different distances, such as several exits with different
    /// entry costs: the shortest weighted distance to every node, in O((nodes + edges) log nodes).
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <typeparam name="TWeight">The weight type.</typeparam>
    /// <param name="graph">The graph; weights must not be negative.</param>
    /// <param name="sources">The start nodes with their start distances; a node may repeat (the smallest start
    /// distance wins).</param>
    /// <param name="distances">Receives the distance of each node; at least <c>NodeCount</c> long.</param>
    /// <param name="predecessors">Optionally receives each node's predecessor; empty or at least <c>NodeCount</c> long.</param>
    /// <returns>The number of nodes reached, sources included.</returns>
    /// <exception cref="ArgumentException">A span is too short, a start distance is negative or NaN, or the graph
    /// reported a negative or NaN weight or an invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException">A source is outside [0, NodeCount).</exception>
    /// <exception cref="OverflowException">A path length overflowed <typeparamref name="TWeight"/>.</exception>
    public static int Dijkstra<TGraph, TWeight>(TGraph graph, ReadOnlySpan<(int Node, TWeight Distance)> sources, Span<TWeight> distances, Span<int> predecessors = default)
        where TGraph : IWeightedGraph<TWeight>, allows ref struct
        where TWeight : INumber<TWeight>, IMinMaxValue<TWeight> =>
        DijkstraCore(graph, default, sources, distances, predecessors);

    // Exactly one of nodes / sources is used: plain nodes at distance zero, or nodes with start distances.
    private static int DijkstraCore<TGraph, TWeight>(TGraph graph, ReadOnlySpan<int> nodes, ReadOnlySpan<(int Node, TWeight Distance)> sources, Span<TWeight> distances, Span<int> predecessors)
        where TGraph : IWeightedGraph<TWeight>, allows ref struct
        where TWeight : INumber<TWeight>, IMinMaxValue<TWeight>
    {
        int n = graph.NodeCount;
        int maxDegree = graph.MaxDegree;
        Prepare(n, maxDegree, distances, predecessors, TWeight.MaxValue);
        distances = distances[..n]; // the bounds check on distances[target] then validates the graph's neighbors
        bool track = !predecessors.IsEmpty;
        int sourceCount = nodes.Length + sources.Length;
        Edge<TWeight>[] buffer = ArrayPool<Edge<TWeight>>.Shared.Rent(Math.Max(maxDegree, 1));
        var heap = new MinHeap<TWeight>(sourceCount);
        try
        {
            for (int i = 0; i < sourceCount; i++)
            {
                (int source, TWeight start) = nodes.IsEmpty ? sources[i] : (nodes[i], TWeight.Zero);
                CheckSource(source, n);
                CheckWeight(start, SourcesName);
                if (start < distances[source])
                {
                    distances[source] = start;
                    if (track)
                    {
                        predecessors[source] = source;
                    }

                    heap.Push(start, source);
                }
            }

            Span<Edge<TWeight>> edges = buffer.AsSpan(0, maxDegree);
            int reached = 0;
            while (heap.TryPop(out TWeight distance, out int node))
            {
                if (distance > distances[node])
                {
                    continue; // a stale entry: the node was settled at a smaller distance
                }

                reached++;
                int count = CheckCount(graph.GetEdges(node, edges), maxDegree);
                for (int i = 0; i < count; i++)
                {
                    Edge<TWeight> edge = edges[i];
                    int target = edge.Target;
                    TWeight next = Relax(distance, edge.Weight);
                    if (next < distances[target])
                    {
                        distances[target] = next;
                        if (track)
                        {
                            predecessors[target] = node;
                        }

                        heap.Push(next, target);
                    }
                }
            }

            return reached;
        }
        finally
        {
            heap.Dispose();
            ArrayPool<Edge<TWeight>>.Shared.Return(buffer, RuntimeHelpers.IsReferenceOrContainsReferences<TWeight>());
        }
    }

    /// <summary>
    /// Dial's algorithm: Dijkstra for integer weights in [0, <paramref name="maxWeight"/>], with a ring of buckets
    /// instead of a heap, in O(edges + nodes × maxWeight) and usually faster than <c>Dijkstra</c> when
    /// <paramref name="maxWeight"/> is small (terrain costs, game boards).
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <param name="graph">The graph.</param>
    /// <param name="maxWeight">The largest weight any edge may have.</param>
    /// <param name="sources">The start nodes, each at distance zero; may repeat.</param>
    /// <param name="distances">Receives the distance of each node; at least <c>NodeCount</c> long.</param>
    /// <param name="predecessors">Optionally receives each node's predecessor; empty or at least <c>NodeCount</c> long.</param>
    /// <returns>The number of nodes reached, sources included.</returns>
    /// <exception cref="ArgumentException">A span is too short, or the graph reported a weight outside
    /// [0, <paramref name="maxWeight"/>] or an invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxWeight"/> is negative or
    /// <see cref="int.MaxValue"/>, or a source is outside [0, NodeCount).</exception>
    /// <exception cref="OverflowException">A path length overflowed <see cref="int"/>.</exception>
    public static int Dial<TGraph>(TGraph graph, int maxWeight, ReadOnlySpan<int> sources, Span<int> distances, Span<int> predecessors = default)
        where TGraph : IWeightedGraph<int>, allows ref struct =>
        DialCore(graph, maxWeight, sources, default, distances, predecessors);

    /// <summary>
    /// Dial's algorithm from sources that start at different distances; see
    /// <see cref="Dial{TGraph}(TGraph, int, ReadOnlySpan{int}, Span{int}, Span{int})"/>.
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <param name="graph">The graph.</param>
    /// <param name="maxWeight">The largest weight any edge may have.</param>
    /// <param name="sources">The start nodes with their start distances, which may be larger than
    /// <paramref name="maxWeight"/>; a node may repeat (the smallest start distance wins).</param>
    /// <param name="distances">Receives the distance of each node; at least <c>NodeCount</c> long.</param>
    /// <param name="predecessors">Optionally receives each node's predecessor; empty or at least <c>NodeCount</c> long.</param>
    /// <returns>The number of nodes reached, sources included.</returns>
    /// <exception cref="ArgumentException">A span is too short, or the graph reported a weight outside
    /// [0, <paramref name="maxWeight"/>] or an invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxWeight"/> is negative or
    /// <see cref="int.MaxValue"/>, a source is outside [0, NodeCount), or a start distance is negative.</exception>
    /// <exception cref="OverflowException">A path length overflowed <see cref="int"/>.</exception>
    public static int Dial<TGraph>(TGraph graph, int maxWeight, ReadOnlySpan<(int Node, int Distance)> sources, Span<int> distances, Span<int> predecessors = default)
        where TGraph : IWeightedGraph<int>, allows ref struct =>
        DialCore(graph, maxWeight, default, sources, distances, predecessors);

    // Exactly one of nodes / sources is used, as in DijkstraCore.
    private static int DialCore<TGraph>(TGraph graph, int maxWeight, ReadOnlySpan<int> nodes, ReadOnlySpan<(int Node, int Distance)> sources, Span<int> distances, Span<int> predecessors)
        where TGraph : IWeightedGraph<int>, allows ref struct
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxWeight);
        ArgumentOutOfRangeException.ThrowIfEqual(maxWeight, int.MaxValue);
        int n = graph.NodeCount;
        int maxDegree = graph.MaxDegree;
        Prepare(n, maxDegree, distances, predecessors, int.MaxValue);
        distances = distances[..n]; // the bounds check on distances[target] then validates the graph's neighbors
        bool track = !predecessors.IsEmpty;
        // The ring is a power of two (at least maxWeight + 1) so that a bucket is a mask, not a division.
        int ring = (int)Math.Min(BitOperations.RoundUpToPowerOf2((uint)maxWeight + 1), 1u << 30);
        if (ring <= maxWeight)
        {
            ring = maxWeight + 1; // above 2^30: fall back to a plain ring (and division)
        }

        bool pow2 = (ring & (ring - 1)) == 0;
        int mask = ring - 1;
        int sourceCount = nodes.Length + sources.Length;

        // Every queued node sits in bucket distance % ring of a doubly linked list; all queued distances lie in
        // [current, current + maxWeight], so each bucket holds a single distance. Sources are added only when the
        // scan reaches their start distance, which keeps that window intact for large start distances.
        int[] head = ArrayPool<int>.Shared.Rent(ring);
        int[] next = ArrayPool<int>.Shared.Rent(Math.Max(n, 1));
        int[] previous = ArrayPool<int>.Shared.Rent(Math.Max(n, 1));
        int[] order = ArrayPool<int>.Shared.Rent(Math.Max(sourceCount, 1));
        int[] starts = ArrayPool<int>.Shared.Rent(Math.Max(sourceCount, 1));
        Edge<int>[] buffer = ArrayPool<Edge<int>>.Shared.Rent(Math.Max(maxDegree, 1));
        try
        {
            head.AsSpan(0, ring).Fill(-1);
            previous.AsSpan(0, n).Fill(NotLinked);
            for (int i = 0; i < sourceCount; i++)
            {
                (int source, int start) = nodes.IsEmpty ? sources[i] : (nodes[i], 0);
                CheckSource(source, n);
                ArgumentOutOfRangeException.ThrowIfNegative(start, SourcesName);
                order[i] = source;
                starts[i] = start;
            }

            if (!sources.IsEmpty)
            {
                QuickSort.Sort(starts.AsSpan(0, sourceCount), order.AsSpan(0, sourceCount));
            }

            Span<Edge<int>> edges = buffer.AsSpan(0, maxDegree);
            int queued = 0, reached = 0, added = 0, current = 0;
            while (true)
            {
                if (queued == 0)
                {
                    if (added == sourceCount)
                    {
                        break;
                    }

                    current = starts[added];
                }

                for (; added < sourceCount && starts[added] <= current; added++)
                {
                    int source = order[added];
                    if (starts[added] < distances[source])
                    {
                        Unlink(source, head, next, previous, ref queued);
                        distances[source] = starts[added];
                        Link(source, pow2 ? current & mask : current % ring, head, next, previous, ref queued);
                        if (track)
                        {
                            predecessors[source] = source;
                        }
                    }
                }

                int bucket = pow2 ? current & mask : current % ring;
                while (head[bucket] >= 0)
                {
                    int node = head[bucket];
                    Unlink(node, head, next, previous, ref queued);
                    reached++;
                    int count = CheckCount(graph.GetEdges(node, edges), maxDegree);
                    for (int i = 0; i < count; i++)
                    {
                        Edge<int> edge = edges[i];
                        int target = edge.Target;
                        if ((uint)edge.Weight > (uint)maxWeight)
                        {
                            ThrowWeightOutOfRange(edge.Weight, maxWeight);
                        }

                        int distance = current + edge.Weight;
                        if (distance < current)
                        {
                            ThrowOverflow();
                        }

                        if (distance < distances[target])
                        {
                            Unlink(target, head, next, previous, ref queued);
                            distances[target] = distance;
                            Link(target, pow2 ? distance & mask : distance % ring, head, next, previous, ref queued);
                            if (track)
                            {
                                predecessors[target] = node;
                            }
                        }
                    }
                }

                if (queued > 0 && current == int.MaxValue - 1)
                {
                    ThrowOverflow();
                }

                current++;
            }

            return reached;
        }
        finally
        {
            ArrayPool<Edge<int>>.Shared.Return(buffer);
            ArrayPool<int>.Shared.Return(starts);
            ArrayPool<int>.Shared.Return(order);
            ArrayPool<int>.Shared.Return(previous);
            ArrayPool<int>.Shared.Return(next);
            ArrayPool<int>.Shared.Return(head);
        }
    }

    /// <summary>
    /// A*: a shortest path from <paramref name="source"/> to <paramref name="target"/>, guided by
    /// <paramref name="heuristic"/> so that it explores far less of the graph than Dijkstra.
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <typeparam name="TWeight">The weight type.</typeparam>
    /// <typeparam name="THeuristic">The heuristic type.</typeparam>
    /// <param name="graph">The graph; weights must not be negative.</param>
    /// <param name="source">The start node.</param>
    /// <param name="target">The goal node.</param>
    /// <param name="heuristic">An admissible estimate of the distance to <paramref name="target"/>, such as
    /// <see cref="GridGraph.DistanceTo"/>; with an estimate that is too high the path may not be the shortest.</param>
    /// <param name="path">The nodes from <paramref name="source"/> to <paramref name="target"/>, both included;
    /// <see langword="null"/> if there is no path.</param>
    /// <param name="distance">The length of the path, or <c>MaxValue</c> if there is none.</param>
    /// <returns><see langword="true"/> if <paramref name="target"/> is reachable.</returns>
    /// <exception cref="ArgumentException">The graph reported a negative or NaN weight or an invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="source"/> or <paramref name="target"/> is
    /// outside [0, NodeCount).</exception>
    /// <exception cref="OverflowException">A path length overflowed <typeparamref name="TWeight"/>.</exception>
    public static bool TryFindPath<TGraph, TWeight, THeuristic>(TGraph graph, int source, int target, THeuristic heuristic, [NotNullWhen(true)] out int[]? path, out TWeight distance)
        where TGraph : IWeightedGraph<TWeight>, allows ref struct
        where TWeight : INumber<TWeight>, IMinMaxValue<TWeight>
        where THeuristic : IHeuristic<TWeight>, allows ref struct
    {
        int n = graph.NodeCount;
        int maxDegree = graph.MaxDegree;
        CheckDegree(maxDegree);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)source, (uint)n, nameof(source));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)target, (uint)n, nameof(target));
        bool references = RuntimeHelpers.IsReferenceOrContainsReferences<TWeight>();
        TWeight[] bestArray = ArrayPool<TWeight>.Shared.Rent(n);
        Span<TWeight> best = bestArray.AsSpan(0, n); // its bounds check validates the graph's neighbors
        int[] predecessors = ArrayPool<int>.Shared.Rent(n);
        TWeight[] estimates = ArrayPool<TWeight>.Shared.Rent(n); // the heuristic, computed once per node
        Edge<TWeight>[] buffer = ArrayPool<Edge<TWeight>>.Shared.Rent(Math.Max(maxDegree, 1));
        var heap = new MinHeap<TWeight>(16);
        try
        {
            best.Fill(TWeight.MaxValue);
            best[source] = TWeight.Zero;
            predecessors[source] = source;
            estimates[source] = heuristic.Estimate(source);
            heap.Push(estimates[source], source);
            Span<Edge<TWeight>> edges = buffer.AsSpan(0, maxDegree);
            while (heap.TryPop(out TWeight estimate, out int node))
            {
                TWeight known = best[node];
                if (estimate > known + estimates[node])
                {
                    continue; // stale: the node was reached more cheaply since
                }

                if (node == target)
                {
                    distance = known;
                    path = Walk(predecessors.AsSpan(0, n), target);
                    return true;
                }

                int count = CheckCount(graph.GetEdges(node, edges), maxDegree);
                for (int i = 0; i < count; i++)
                {
                    Edge<TWeight> edge = edges[i];
                    int to = edge.Target;
                    TWeight next = Relax(known, edge.Weight);
                    TWeight previous = best[to];
                    if (next < previous)
                    {
                        if (previous == TWeight.MaxValue)
                        {
                            estimates[to] = heuristic.Estimate(to);
                        }

                        best[to] = next;
                        predecessors[to] = node;
                        heap.Push(next + estimates[to], to);
                    }
                }
            }

            path = null;
            distance = TWeight.MaxValue;
            return false;
        }
        finally
        {
            heap.Dispose();
            ArrayPool<Edge<TWeight>>.Shared.Return(buffer, references);
            ArrayPool<TWeight>.Shared.Return(estimates, references);
            ArrayPool<int>.Shared.Return(predecessors);
            ArrayPool<TWeight>.Shared.Return(bestArray, references);
        }
    }

    /// <summary>
    /// A shortest path from <paramref name="source"/> to <paramref name="target"/>: Dijkstra that stops as soon as
    /// it reaches the target. Prefer the overload with a heuristic when you have one.
    /// </summary>
    /// <typeparam name="TGraph">The graph type.</typeparam>
    /// <typeparam name="TWeight">The weight type.</typeparam>
    /// <param name="graph">The graph; weights must not be negative.</param>
    /// <param name="source">The start node.</param>
    /// <param name="target">The goal node.</param>
    /// <param name="path">The nodes from <paramref name="source"/> to <paramref name="target"/>, both included;
    /// <see langword="null"/> if there is no path.</param>
    /// <param name="distance">The length of the path, or <c>MaxValue</c> if there is none.</param>
    /// <returns><see langword="true"/> if <paramref name="target"/> is reachable.</returns>
    /// <exception cref="ArgumentException">The graph reported a negative or NaN weight or an invalid degree.</exception>
    /// <exception cref="IndexOutOfRangeException">The graph returned a neighbor outside [0, NodeCount).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="source"/> or <paramref name="target"/> is
    /// outside [0, NodeCount).</exception>
    /// <exception cref="OverflowException">A path length overflowed <typeparamref name="TWeight"/>.</exception>
    public static bool TryFindPath<TGraph, TWeight>(TGraph graph, int source, int target, [NotNullWhen(true)] out int[]? path, out TWeight distance)
        where TGraph : IWeightedGraph<TWeight>, allows ref struct
        where TWeight : INumber<TWeight>, IMinMaxValue<TWeight> =>
        TryFindPath(graph, source, target, default(NoHeuristic<TWeight>), out path, out distance);

    /// <summary>Follows <paramref name="predecessors"/> (as written by a search) back from
    /// <paramref name="target"/> to its source.</summary>
    /// <param name="predecessors">The predecessors from <see cref="BreadthFirst{TGraph}"/>, <c>Dijkstra</c> or
    /// <c>Dial</c>.</param>
    /// <param name="target">The node to reach.</param>
    /// <returns>The nodes from the source to <paramref name="target"/>, both included; empty if
    /// <paramref name="target"/> was not reached.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="target"/> is outside
    /// <paramref name="predecessors"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="predecessors"/> does not lead back to a source.</exception>
    public static int[] PathTo(ReadOnlySpan<int> predecessors, int target)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)target, (uint)predecessors.Length, nameof(target));
        return predecessors[target] == -1 ? [] : Walk(predecessors, target);
    }

    private static int[] Walk(ReadOnlySpan<int> predecessors, int target)
    {
        int length = 1;
        for (int node = target; predecessors[node] != node; length++)
        {
            int previous = predecessors[node];
            if ((uint)previous >= (uint)predecessors.Length || length > predecessors.Length)
            {
                throw new ArgumentException("The predecessors do not lead back to a source.", nameof(predecessors));
            }

            node = previous;
        }

        int[] path = new int[length];
        for (int i = length - 1, node = target; i >= 0; i--, node = predecessors[node])
        {
            path[i] = node;
        }

        return path;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Link(int node, int bucket, Span<int> head, Span<int> next, Span<int> previous, ref int queued)
    {
        int first = head[bucket];
        next[node] = first;
        previous[node] = -1 - bucket; // a negative "previous" marks the bucket head
        if (first >= 0)
        {
            previous[first] = node;
        }

        head[bucket] = node;
        queued++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Unlink(int node, Span<int> head, Span<int> next, Span<int> previous, ref int queued)
    {
        int before = previous[node];
        if (before == NotLinked)
        {
            return;
        }

        int after = next[node];
        if (before >= 0)
        {
            next[before] = after;
        }
        else
        {
            head[-1 - before] = after;
        }

        if (after >= 0)
        {
            previous[after] = before;
        }

        previous[node] = NotLinked;
        queued--;
    }

    // One branch per edge: with a non-negative weight the sum never drops below the distance, so a drop means a
    // negative weight or an integer overflow, and a NaN weight fails the comparison too. Which one it was is worked
    // out only when throwing.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TWeight Relax<TWeight>(TWeight distance, TWeight weight)
        where TWeight : INumber<TWeight>
    {
        TWeight next = distance + weight;
        if (!(next >= distance))
        {
            ThrowBadRelax(weight);
        }

        return next;
    }

    [DoesNotReturn]
    private static void ThrowBadRelax<TWeight>(TWeight weight)
        where TWeight : INumber<TWeight>
    {
        CheckWeight(weight, GraphName);
        ThrowOverflow();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CheckWeight<TWeight>(TWeight weight, string name)
        where TWeight : INumber<TWeight>
    {
        if (TWeight.IsNegative(weight) || TWeight.IsNaN(weight))
        {
            ThrowNegativeWeight(name);
        }
    }

    private static void Prepare<TWeight>(int n, int maxDegree, Span<TWeight> distances, Span<int> predecessors, TWeight unreached)
    {
        CheckDegree(maxDegree);
        if (distances.Length < n)
        {
            throw new ArgumentException($"The span must hold at least NodeCount ({n}) elements.", nameof(distances));
        }

        if (!predecessors.IsEmpty && predecessors.Length < n)
        {
            throw new ArgumentException($"The span must be empty or hold at least NodeCount ({n}) elements.", nameof(predecessors));
        }

        distances[..n].Fill(unreached);
        if (!predecessors.IsEmpty)
        {
            predecessors[..n].Fill(-1);
        }
    }

    private static void CheckDegree(int maxDegree, string paramName = GraphName)
    {
        if (maxDegree < 0)
        {
            throw new ArgumentException("The graph's MaxDegree is negative.", paramName);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CheckSource(int source, int n)
    {
        if ((uint)source >= (uint)n)
        {
            ThrowSourceOutOfRange(source, n);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CheckCount(int count, int maxDegree)
    {
        if ((uint)count > (uint)maxDegree)
        {
            ThrowBadCount(count, maxDegree);
        }

        return count;
    }

    [DoesNotReturn]
    private static void ThrowSourceOutOfRange(int source, int n, string paramName = SourcesName) =>
        throw new ArgumentOutOfRangeException(paramName, source, $"A source is outside [0, {n}).");

    [DoesNotReturn]
    private static void ThrowBadCount(int count, int maxDegree, string paramName = GraphName) =>
        throw new ArgumentException($"The graph returned {count} neighbors, outside [0, MaxDegree = {maxDegree}].", paramName);

    [DoesNotReturn]
    private static void ThrowNegativeWeight(string name) =>
        throw new ArgumentException("Weights and start distances must not be negative or NaN.", name);

    [DoesNotReturn]
    private static void ThrowWeightOutOfRange(int weight, int maxWeight, string paramName = GraphName) =>
        throw new ArgumentException($"The graph returned weight {weight}, outside [0, maxWeight = {maxWeight}].", paramName);

    [DoesNotReturn]
    private static void ThrowOverflow() => throw new OverflowException("A path length overflowed the weight type.");

    private readonly struct NoHeuristic<TWeight> : IHeuristic<TWeight>
        where TWeight : INumber<TWeight>
    {
        public TWeight Estimate(int node) => TWeight.Zero;
    }
}
