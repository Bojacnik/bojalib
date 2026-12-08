namespace Bojalib.Graphs;

/// <summary>
/// An unweighted graph whose nodes are the integers 0 … <see cref="NodeCount"/> − 1, described by a function that
/// lists the neighbors of a node rather than by stored edges.
/// </summary>
/// <remarks>
/// Implement it on a <see langword="struct"/> (or a <see langword="ref struct"/> that holds spans, such as a cost
/// map) and pass it to <see cref="ShortestPaths"/>: the algorithms are generic over the graph type, so the calls are
/// direct and can be inlined. Grids, game boards and state spaces never need to be turned into an edge list.
/// </remarks>
public interface IGraph
{
    /// <summary>Gets the number of nodes.</summary>
    int NodeCount { get; }

    /// <summary>Gets an upper bound on the number of neighbors of any node: the length of the buffer passed to
    /// <see cref="GetNeighbors"/>.</summary>
    int MaxDegree { get; }

    /// <summary>Writes the nodes reachable from <paramref name="node"/> in one step.</summary>
    /// <param name="node">A node in [0, <see cref="NodeCount"/>).</param>
    /// <param name="neighbors">A buffer of <see cref="MaxDegree"/> elements.</param>
    /// <returns>How many neighbors were written to the start of <paramref name="neighbors"/>.</returns>
    int GetNeighbors(int node, Span<int> neighbors);
}

/// <summary>
/// A weighted graph whose nodes are the integers 0 … <see cref="NodeCount"/> − 1, described by a function that
/// lists the outgoing edges of a node rather than by stored edges.
/// </summary>
/// <remarks>See <see cref="IGraph"/> for how to implement it efficiently. Weights must not be negative.</remarks>
/// <typeparam name="TWeight">The edge weight type, such as <see cref="int"/> or <see cref="double"/>.</typeparam>
public interface IWeightedGraph<TWeight>
{
    /// <summary>Gets the number of nodes.</summary>
    int NodeCount { get; }

    /// <summary>Gets an upper bound on the number of edges leaving any node: the length of the buffer passed to
    /// <see cref="GetEdges"/>.</summary>
    int MaxDegree { get; }

    /// <summary>Writes the edges leaving <paramref name="node"/>.</summary>
    /// <param name="node">A node in [0, <see cref="NodeCount"/>).</param>
    /// <param name="edges">A buffer of <see cref="MaxDegree"/> elements.</param>
    /// <returns>How many edges were written to the start of <paramref name="edges"/>.</returns>
    int GetEdges(int node, Span<Edge<TWeight>> edges);
}

/// <summary>An edge to <paramref name="Target"/> that costs <paramref name="Weight"/> to cross.</summary>
/// <param name="Target">The node the edge leads to.</param>
/// <param name="Weight">The cost of crossing the edge; must not be negative.</param>
/// <typeparam name="TWeight">The weight type.</typeparam>
public readonly record struct Edge<TWeight>(int Target, TWeight Weight);

/// <summary>An estimate of the remaining distance from a node to a fixed target, for A*
/// (<see cref="ShortestPaths.TryFindPath{TGraph, TWeight, THeuristic}(TGraph, int, int, THeuristic, out int[], out TWeight)"/>).</summary>
/// <remarks>The estimate must never exceed the true distance (be <em>admissible</em>), or the path found may not
/// be the shortest. Zero is always admissible.</remarks>
/// <typeparam name="TWeight">The edge weight type.</typeparam>
public interface IHeuristic<TWeight>
{
    /// <summary>Estimates the distance from <paramref name="node"/> to the target.</summary>
    /// <param name="node">The node.</param>
    /// <returns>A lower bound on the distance.</returns>
    TWeight Estimate(int node);
}
