using Bojalib.Graphs;
using CsCheck;

namespace Bojalib.Tests.Graphs;

public class ShortestPathsTests
{
    private const long Infinity = long.MaxValue / 4;

    private static readonly Gen<(int N, (int From, int To, int Weight)[] Edges)> GraphGen =
        Gen.Int[1, 25].SelectMany(n => Gen.Select(Gen.Int[0, n - 1], Gen.Int[0, n - 1], Gen.Int[0, 9]).Array[0, 4 * n]
            .Select(edges => (n, edges)));

    // Floyd–Warshall over the same edges: the reference every search is checked against.
    private static long[,] AllPairs(int n, (int From, int To, int Weight)[] edges, bool unit = false)
    {
        var d = new long[n, n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                d[i, j] = i == j ? 0 : Infinity;
            }
        }

        foreach ((int from, int to, int weight) in edges)
        {
            d[from, to] = Math.Min(d[from, to], unit ? 1 : weight);
        }

        for (int k = 0; k < n; k++)
        {
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    d[i, j] = Math.Min(d[i, j], d[i, k] + d[k, j]);
                }
            }
        }

        return d;
    }

    private static long Expected(long[,] d, int[] sources, int[]? starts, int v)
    {
        long best = Infinity;
        for (int i = 0; i < sources.Length; i++)
        {
            best = Math.Min(best, (starts?[i] ?? 0) + d[sources[i], v]);
        }

        return best;
    }

    // Each reached non-source node must be reached over a real edge that is tight for the distances.
    private static void CheckPredecessors(int n, (int From, int To, int Weight)[] edges, int[] sources, int[]? starts, Span<int> distances, Span<int> predecessors, bool unit = false)
    {
        for (int v = 0; v < n; v++)
        {
            int p = predecessors[v];
            if (distances[v] == int.MaxValue)
            {
                p.Should().Be(-1);
                continue;
            }

            if (p == v)
            {
                int index = Array.IndexOf(sources, v);
                index.Should().BeGreaterThanOrEqualTo(0);
                int start = int.MaxValue;
                for (int i = 0; i < sources.Length; i++)
                {
                    if (sources[i] == v)
                    {
                        start = Math.Min(start, starts?[i] ?? 0);
                    }
                }

                distances[v].Should().Be(start);
                continue;
            }

            int dv = distances[v];
            int dp = distances[p];
            edges.Should().Contain(e => e.From == p && e.To == v && dp + (unit ? 1 : e.Weight) == dv);
            ShortestPaths.PathTo(predecessors, v)[^1].Should().Be(v);
        }
    }

    private static Gen<int[]> Sources(int n) => Gen.Int[0, n - 1].Array[1, 4];

    [Test]
    public void BreadthFirst_RandomGraphs_MatchFloydWarshall()
    {
        GraphGen.SelectMany(g => Sources(g.N).Select(s => (g.N, g.Edges, s))).Sample(t =>
        {
            (int n, var edges, int[] sources) = t;
            var graph = new AdjacencyGraph<int>(n, edges);
            var d = AllPairs(n, edges, unit: true);
            int[] distances = new int[n];
            int[] predecessors = new int[n];

            int reached = ShortestPaths.BreadthFirst(graph, sources, distances, predecessors);

            for (int v = 0; v < n; v++)
            {
                long expected = Expected(d, sources, null, v);
                distances[v].Should().Be(expected >= Infinity ? int.MaxValue : (int)expected);
            }

            reached.Should().Be(distances.Count(x => x != int.MaxValue));
            CheckPredecessors(n, edges, sources, null, distances, predecessors, unit: true);
        }, iter: TestScale.Iterations(400));
    }

    [Test]
    public void DijkstraAndDial_RandomGraphs_MatchFloydWarshall()
    {
        GraphGen.SelectMany(g => Sources(g.N).SelectMany(s => Gen.Int[0, 30].Array[s.Length].Select(starts => (g.N, g.Edges, s, starts))))
            .Sample(t =>
            {
                (int n, var edges, int[] sources, int[] starts) = t;
                var graph = new AdjacencyGraph<int>(n, edges);
                var d = AllPairs(n, edges);
                foreach (int[]? start in new[] { null, starts })
                {
                    int[] dijkstra = new int[n], dial = new int[n], dijkstraPredecessors = new int[n], dialPredecessors = new int[n];
                    int a, b;
                    if (start is null)
                    {
                        a = ShortestPaths.Dijkstra(graph, sources, dijkstra, dijkstraPredecessors);
                        b = ShortestPaths.Dial(graph, 9, sources, dial, dialPredecessors);
                    }
                    else
                    {
                        (int, int)[] pairs = [.. sources.Zip(start)];
                        a = ShortestPaths.Dijkstra(graph, pairs, dijkstra, dijkstraPredecessors);
                        b = ShortestPaths.Dial(graph, 9, pairs, dial, dialPredecessors);
                    }

                    for (int v = 0; v < n; v++)
                    {
                        long expected = Expected(d, sources, start, v);
                        int want = expected >= Infinity ? int.MaxValue : (int)expected;
                        dijkstra[v].Should().Be(want);
                        dial[v].Should().Be(want);
                    }

                    int reachable = dijkstra.Count(x => x != int.MaxValue);
                    a.Should().Be(reachable);
                    b.Should().Be(reachable);
                    CheckPredecessors(n, edges, sources, start, dijkstra, dijkstraPredecessors);
                    CheckPredecessors(n, edges, sources, start, dial, dialPredecessors);
                }
            }, iter: TestScale.Iterations(400));
    }

    [Test]
    public void Dijkstra_DoubleWeights_MatchFloydWarshall()
    {
        GraphGen.Sample(t =>
        {
            (int n, var edges) = t;
            var graph = new AdjacencyGraph<double>(n, [.. edges.Select(e => (e.From, e.To, e.Weight / 4.0))]);
            var d = AllPairs(n, edges);
            double[] distances = new double[n];

            ShortestPaths.Dijkstra(graph, [0], distances);

            for (int v = 0; v < n; v++)
            {
                distances[v].Should().Be(d[0, v] >= Infinity ? double.MaxValue : d[0, v] / 4.0);
            }
        }, iter: TestScale.Iterations(200));
    }

    [Test]
    public void TryFindPath_RandomGraphs_FindsShortestPath()
    {
        GraphGen.SelectMany(g => Gen.Select(Gen.Int[0, g.N - 1], Gen.Int[0, g.N - 1]).Select(st => (g.N, g.Edges, st.Item1, st.Item2)))
            .Sample(t =>
            {
                (int n, var edges, int source, int target) = t;
                var graph = new AdjacencyGraph<int>(n, edges);
                long expected = AllPairs(n, edges)[source, target];

                bool found = ShortestPaths.TryFindPath(graph, source, target, out int[]? path, out int distance);

                found.Should().Be(expected < Infinity);
                if (!found)
                {
                    path.Should().BeNull();
                    distance.Should().Be(int.MaxValue);
                    return;
                }

                distance.Should().Be((int)expected);
                path![0].Should().Be(source);
                path[^1].Should().Be(target);
                int length = 0;
                for (int i = 1; i < path.Length; i++)
                {
                    length += edges.Where(e => e.From == path[i - 1] && e.To == path[i]).Min(e => e.Weight);
                }

                length.Should().Be(distance);
            }, iter: TestScale.Iterations(400));
    }

    [Test]
    public void TryFindPath_GridWithWallsAndHeuristic_MatchesDijkstra()
    {
        Gen.Select(Gen.Int[1, 14], Gen.Int[1, 14], Gen.Bool).SelectMany(t =>
                Gen.Int[-2, 6].Array[t.Item1 * t.Item2].SelectMany(cost =>
                    Gen.Select(Gen.Int[0, t.Item1 * t.Item2 - 1], Gen.Int[0, t.Item1 * t.Item2 - 1])
                        .Select(st => (Grid: new GridGraph(t.Item1, t.Item2, t.Item3), Cost: cost, Source: st.Item1, Target: st.Item2))))
            .Sample(t =>
            {
                // Negative cost = wall; entering a cell costs at least 1, so the grid distance is admissible.
                int[] cost = [.. t.Cost.Select(c => c < 0 ? -1 : c + 1)];
                cost[t.Source] = Math.Max(cost[t.Source], 1);
                var graph = new CostGrid(t.Grid, cost);
                int[] distances = new int[t.Grid.NodeCount];
                ShortestPaths.Dijkstra(graph, [t.Source], distances);

                bool found = ShortestPaths.TryFindPath(graph, t.Source, t.Target, t.Grid.DistanceTo(t.Target), out int[]? path, out int distance);

                distance.Should().Be(distances[t.Target]);
                found.Should().Be(distances[t.Target] != int.MaxValue);
                if (found)
                {
                    path![0].Should().Be(t.Source);
                    path[^1].Should().Be(t.Target);
                    path.Skip(1).Sum(v => cost[v]).Should().Be(distance);
                    path.Zip(path.Skip(1)).Should().OnlyContain(p => t.Grid.Distance(p.First, p.Second) == 1);
                }
            }, iter: TestScale.Iterations(300));
    }

    [Test]
    public void BreadthFirst_LargeGrid_MatchesClosedForm()
    {
        var grid = new GridGraph(300, 200, diagonal: true);
        int[] distances = new int[grid.NodeCount];
        int source = grid.IndexOf(17, 150);

        ShortestPaths.BreadthFirst(grid, [source], distances).Should().Be(grid.NodeCount);

        for (int v = 0; v < grid.NodeCount; v++)
        {
            distances[v].Should().Be(grid.Distance(source, v));
        }

        int[] weighted = new int[grid.NodeCount];
        ShortestPaths.Dial(grid, 1, [source], weighted);
        weighted.Should().Equal(distances);
        ShortestPaths.Dijkstra(grid, [source], weighted);
        weighted.Should().Equal(distances);
    }

    [Test]
    public void Searches_IgnoreSpanTailsAndAcceptOversizedSpans()
    {
        var grid = new GridGraph(3, 1);
        int[] distances = [9, 9, 9, 42];
        int[] predecessors = [9, 9, 9, 42];

        ShortestPaths.BreadthFirst(grid, [0, 0], distances, predecessors).Should().Be(3);

        distances.Should().Equal(0, 1, 2, 42);
        predecessors.Should().Equal(0, 0, 1, 42);
        ShortestPaths.PathTo(predecessors, 2).Should().Equal(0, 1, 2);
    }

    [Test]
    public void Searches_NoSourcesOrEmptyGraph_ReachNothing()
    {
        var graph = new AdjacencyGraph<int>(3, []);
        int[] distances = new int[3];
        int[] predecessors = new int[3];

        ShortestPaths.BreadthFirst(graph, [], distances, predecessors).Should().Be(0);
        ShortestPaths.Dijkstra(graph, ReadOnlySpan<int>.Empty, distances, predecessors).Should().Be(0);
        ShortestPaths.Dial(graph, 0, ReadOnlySpan<(int, int)>.Empty, distances, predecessors).Should().Be(0);
        distances.Should().OnlyContain(d => d == int.MaxValue);
        ShortestPaths.PathTo(predecessors, 1).Should().BeEmpty();

        var empty = new AdjacencyGraph<int>(0, []);
        ShortestPaths.BreadthFirst(empty, [], []).Should().Be(0);
        ShortestPaths.Dial(empty, 3, ReadOnlySpan<int>.Empty, []).Should().Be(0);
    }

    [Test]
    public void Dial_ZeroWeightsAndFarApartStarts_Work()
    {
        // 0 -0-> 1 -0-> 2 -5-> 3; source 3 starts at 1000, far beyond maxWeight.
        var graph = new AdjacencyGraph<int>(5, [(0, 1, 0), (1, 2, 0), (2, 3, 5), (3, 4, 1)]);
        int[] distances = new int[5];

        ShortestPaths.Dial(graph, 5, [(3, 1000), (0, 7)], distances).Should().Be(5);

        distances.Should().Equal(7, 7, 7, 12, 13);
        ShortestPaths.Dial(graph, 5, [(0, 7), (3, 1000)], distances);
        distances.Should().Equal(7, 7, 7, 12, 13);
        ShortestPaths.Dial(graph, 5, [(3, 3), (0, 7)], distances);
        distances.Should().Equal(7, 7, 7, 3, 4);
    }

    [Test]
    public void Searches_InvalidArguments_Throw()
    {
        var graph = new AdjacencyGraph<int>(3, [(0, 1, 1)]);
        int[] three = new int[3];

        FluentActions.Invoking(() => ShortestPaths.BreadthFirst(graph, [0], new int[2])).Should().Throw<ArgumentException>().WithParameterName("distances");
        FluentActions.Invoking(() => ShortestPaths.BreadthFirst(graph, [0], three, new int[2])).Should().Throw<ArgumentException>().WithParameterName("predecessors");
        FluentActions.Invoking(() => ShortestPaths.BreadthFirst(graph, [3], three)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("sources");
        FluentActions.Invoking(() => ShortestPaths.Dijkstra(graph, [-1], three)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, 1, [5], three)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => ShortestPaths.Dijkstra(graph, [(3, 0)], three)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("sources");
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, 1, [(3, 0)], three)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("sources");
        FluentActions.Invoking(() => ShortestPaths.Dijkstra(graph, [(0, -1)], three)).Should().Throw<ArgumentException>().WithParameterName("sources");
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, 1, [(0, -1)], three)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("sources");
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, -1, [0], three)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("maxWeight");
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, int.MaxValue, [0], three)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("maxWeight");
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, 0, [0], three)).Should().Throw<ArgumentException>().WithParameterName("graph");
        FluentActions.Invoking(() => ShortestPaths.TryFindPath(graph, 3, 0, out _, out int _)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("source");
        FluentActions.Invoking(() => ShortestPaths.TryFindPath(graph, 0, -1, out _, out int _)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("target");
    }

    [Test]
    public void Searches_NegativeOrNaNWeights_Throw()
    {
        var negative = new AdjacencyGraph<int>(2, [(0, 1, -1)]);
        var nan = new AdjacencyGraph<double>(2, [(0, 1, double.NaN)]);
        int[] distances = new int[2];

        FluentActions.Invoking(() => ShortestPaths.Dijkstra(negative, [0], distances)).Should().Throw<ArgumentException>().WithParameterName("graph");
        FluentActions.Invoking(() => ShortestPaths.Dial(negative, 3, [0], distances)).Should().Throw<ArgumentException>().WithParameterName("graph");
        FluentActions.Invoking(() => ShortestPaths.TryFindPath(negative, 0, 1, out _, out int _)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ShortestPaths.Dijkstra(nan, [0], new double[2])).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ShortestPaths.Dijkstra(nan, [(0, double.NaN)], new double[2])).Should().Throw<ArgumentException>();
    }

    [Test]
    public void Searches_IntegerOverflow_Throws()
    {
        var graph = new AdjacencyGraph<int>(3, [(0, 1, int.MaxValue / 2 + 1), (1, 2, int.MaxValue / 2 + 1)]);

        FluentActions.Invoking(() => ShortestPaths.Dijkstra(graph, [0], new int[3])).Should().Throw<OverflowException>();
        FluentActions.Invoking(() => ShortestPaths.TryFindPath(graph, 0, 2, out _, out int _)).Should().Throw<OverflowException>();
        FluentActions.Invoking(() => ShortestPaths.Dial(graph, int.MaxValue / 2 + 1, [(0, int.MaxValue - 1)], new int[3])).Should().Throw<OverflowException>();
    }

    [Test]
    public void Searches_MisbehavingGraph_Throw()
    {
        int[] distances = new int[2];
        var negative = new BadGraph(MaxDegree: -1);
        FluentActions.Invoking(() => ShortestPaths.BreadthFirst(negative, [0], distances)).Should().Throw<ArgumentException>().WithParameterName("graph");
        FluentActions.Invoking(() => ShortestPaths.Dijkstra(negative, [0], distances)).Should().Throw<ArgumentException>().WithParameterName("graph");
        FluentActions.Invoking(() => ShortestPaths.Dial(negative, 1, [0], distances)).Should().Throw<ArgumentException>().WithParameterName("graph");
        FluentActions.Invoking(() => ShortestPaths.TryFindPath(negative, 0, 1, out _, out int _)).Should().Throw<ArgumentException>().WithParameterName("graph");

        // MaxDegree only sizes the buffer: a graph may return more neighbors from its own storage.
        var many = new BadGraph(Count: 3);
        ShortestPaths.BreadthFirst(many, [0], distances).Should().Be(2);
        distances[1].Should().Be(1);
        ShortestPaths.Dijkstra(many, [0], distances).Should().Be(2);
        distances[1].Should().Be(1);

        // A neighbor outside the graph is caught even when the distances span is longer than NodeCount.
        int[] longer = new int[5];
        foreach (var graph in new[] { new BadGraph(Target: 2), new BadGraph(Target: -1) })
        {
            FluentActions.Invoking(() => ShortestPaths.BreadthFirst(graph, [0], longer)).Should().Throw<IndexOutOfRangeException>();
            FluentActions.Invoking(() => ShortestPaths.Dijkstra(graph, [0], longer)).Should().Throw<IndexOutOfRangeException>();
            FluentActions.Invoking(() => ShortestPaths.Dial(graph, 1, [0], longer)).Should().Throw<IndexOutOfRangeException>();
            FluentActions.Invoking(() => ShortestPaths.TryFindPath(graph, 0, 1, out _, out int _)).Should().Throw<IndexOutOfRangeException>();
        }
    }

    [Test]
    public void PathTo_BrokenPredecessors_Throws()
    {
        FluentActions.Invoking(() => ShortestPaths.PathTo([1, 0], 0)).Should().Throw<ArgumentException>().WithParameterName("predecessors");
        FluentActions.Invoking(() => ShortestPaths.PathTo([5, 1], 0)).Should().Throw<ArgumentException>().WithParameterName("predecessors");
        FluentActions.Invoking(() => ShortestPaths.PathTo([0], 1)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("target");
        ShortestPaths.PathTo([0, 0, 1], 2).Should().Equal(0, 1, 2);
    }

    /// <summary>A grid whose cells cost <c>cost[v]</c> to enter; negative cells are walls.</summary>
    private readonly ref struct CostGrid(GridGraph grid, ReadOnlySpan<int> cost) : IWeightedGraph<int>
    {
        private readonly GridGraph _grid = grid;
        private readonly ReadOnlySpan<int> _cost = cost;

        public int NodeCount => _grid.NodeCount;

        public int MaxDegree => _grid.MaxDegree;

        public ReadOnlySpan<Edge<int>> GetEdges(int node, Span<Edge<int>> edges)
        {
            if (_cost[node] < 0)
            {
                return [];
            }

            int written = 0;
            foreach (int to in _grid.GetNeighbors(node, stackalloc int[8]))
            {
                if (_cost[to] >= 0)
                {
                    edges[written++] = new Edge<int>(to, _cost[to]);
                }
            }

            return edges[..written];
        }
    }

    private sealed record BadGraph(int MaxDegree = 1, int Count = 1, int Target = 1) : IGraph, IWeightedGraph<int>
    {
        public int NodeCount => 2;

        // Count neighbors, all equal to Target: in the buffer when they fit, else in the graph's own array.
        public ReadOnlySpan<int> GetNeighbors(int node, Span<int> buffer) => Fill(buffer, Target);

        public ReadOnlySpan<Edge<int>> GetEdges(int node, Span<Edge<int>> buffer) => Fill(buffer, new Edge<int>(Target, 1));

        private ReadOnlySpan<T> Fill<T>(Span<T> buffer, T value)
        {
            Span<T> result = Count <= buffer.Length ? buffer[..Count] : new T[Count];
            result.Fill(value);
            return result;
        }
    }
}
