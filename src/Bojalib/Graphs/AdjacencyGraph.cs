using System.Diagnostics;

namespace Bojalib.Graphs;

/// <summary>
/// An immutable graph stored as an edge list grouped by source node (compressed sparse rows): one array of edges
/// and one array of offsets, so it is compact and fast to traverse.
/// </summary>
/// <remarks>Edges leaving a node keep the order they were given in. Parallel edges and self-loops are kept.</remarks>
/// <typeparam name="TWeight">The edge weight type. Use any type (for example <see cref="int"/> with weight 1) when
/// only <see cref="IGraph"/> is needed.</typeparam>
[DebuggerDisplay("NodeCount = {NodeCount}, EdgeCount = {EdgeCount}")]
public sealed class AdjacencyGraph<TWeight> : IWeightedGraph<TWeight>, IGraph
{
    private readonly int[] _offsets;
    private readonly Edge<TWeight>[] _edges;

    /// <summary>Builds a graph from its edges, in O(nodes + edges).</summary>
    /// <param name="nodeCount">The number of nodes.</param>
    /// <param name="edges">The edges.</param>
    /// <param name="undirected"><see langword="true"/> to add each edge in both directions.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nodeCount"/> is negative, or an edge has an
    /// endpoint outside [0, <paramref name="nodeCount"/>).</exception>
    public AdjacencyGraph(int nodeCount, ReadOnlySpan<(int From, int To, TWeight Weight)> edges, bool undirected = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nodeCount);
        int[] offsets = new int[nodeCount + 1];
        foreach ((int from, int to, _) in edges)
        {
            if ((uint)from >= (uint)nodeCount || (uint)to >= (uint)nodeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(edges), $"Edge ({from}, {to}) has an endpoint outside [0, {nodeCount}).");
            }

            offsets[from + 1]++;
            if (undirected)
            {
                offsets[to + 1]++;
            }
        }

        int maxDegree = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            maxDegree = Math.Max(maxDegree, offsets[i + 1]);
            offsets[i + 1] += offsets[i];
        }

        var result = new Edge<TWeight>[offsets[nodeCount]];
        int[] next = offsets[..^1];
        foreach ((int from, int to, TWeight weight) in edges)
        {
            result[next[from]++] = new Edge<TWeight>(to, weight);
            if (undirected)
            {
                result[next[to]++] = new Edge<TWeight>(from, weight);
            }
        }

        _offsets = offsets;
        _edges = result;
        MaxDegree = maxDegree;
    }

    /// <summary>Gets the number of nodes.</summary>
    public int NodeCount => _offsets.Length - 1;

    /// <summary>Gets the number of stored (directed) edges; an undirected graph stores each edge twice.</summary>
    public int EdgeCount => _edges.Length;

    /// <summary>Gets the largest number of edges leaving one node.</summary>
    public int MaxDegree { get; }

    /// <summary>Gets the edges leaving <paramref name="node"/>, without copying.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The edges, in the order they were given.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is outside [0, NodeCount).</exception>
    public ReadOnlySpan<Edge<TWeight>> EdgesFrom(int node)
    {
        if ((uint)node >= (uint)NodeCount)
        {
            throw new ArgumentOutOfRangeException(nameof(node));
        }

        int start = _offsets[node];
        return _edges.AsSpan(start, _offsets[node + 1] - start);
    }

    /// <inheritdoc/>
    /// <remarks>Returns the stored edges (<see cref="EdgesFrom"/>) without copying them into
    /// <paramref name="buffer"/>.</remarks>
    public ReadOnlySpan<Edge<TWeight>> GetEdges(int node, Span<Edge<TWeight>> buffer) => EdgesFrom(node);

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetNeighbors(int node, Span<int> buffer)
    {
        ReadOnlySpan<Edge<TWeight>> from = EdgesFrom(node);
        Span<int> neighbors = buffer[..from.Length];
        for (int i = 0; i < from.Length; i++)
        {
            neighbors[i] = from[i].Target;
        }

        return neighbors;
    }
}
