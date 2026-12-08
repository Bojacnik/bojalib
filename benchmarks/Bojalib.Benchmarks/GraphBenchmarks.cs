using BenchmarkDotNet.Attributes;
using Bojalib.Graphs;

namespace Bojalib.Benchmarks;

/// <summary>
/// Shortest paths on an 8-connected grid where entering a cell costs 1–9 and about 20% of cells are walls: a
/// typical game map. The baseline is the Dijkstra most people would write with <see cref="PriorityQueue{TElement, TPriority}"/>.
/// <c>Size = 11</c> is a small board searched over and over (as a game AI does), 1000 a large map.
/// </summary>
[MemoryDiagnoser]
public class GraphBenchmarks
{
    private int[] _cost = [];
    private int[] _distances = [];
    private GridGraph _grid;

    [Params(11, 1000)]
    public int Size { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        _grid = new GridGraph(Size, Size, diagonal: true);
        _cost = [.. Enumerable.Range(0, _grid.NodeCount).Select(_ => random.Next(5) == 0 ? -1 : random.Next(1, 10))];
        _cost[0] = 1;
        _cost[^1] = 1;
        _distances = new int[_grid.NodeCount];
    }

    [Benchmark(Baseline = true)]
    public int PriorityQueueDijkstra()
    {
        int[] distances = _distances;
        Array.Fill(distances, int.MaxValue);
        var queue = new PriorityQueue<int, int>();
        distances[0] = 0;
        queue.Enqueue(0, 0);
        Span<int> neighbors = stackalloc int[8];
        while (queue.TryDequeue(out int node, out int distance))
        {
            if (distance > distances[node])
            {
                continue;
            }

            int count = _grid.GetNeighbors(node, neighbors);
            for (int i = 0; i < count; i++)
            {
                int to = neighbors[i];
                int cost = _cost[to];
                if (cost >= 0 && distance + cost < distances[to])
                {
                    distances[to] = distance + cost;
                    queue.Enqueue(to, distance + cost);
                }
            }
        }

        return distances[^1];
    }

    /// <summary>The same textbook Dijkstra, reading the graph through <see cref="IWeightedGraph{TWeight}"/> like
    /// <see cref="ShortestPaths"/> does: separates the cost of the algorithm from the cost of the graph interface.</summary>
    [Benchmark]
    public int PriorityQueueDijkstraOverInterface()
    {
        var graph = new CostGrid(_grid, _cost);
        int[] distances = _distances;
        Array.Fill(distances, int.MaxValue);
        var queue = new PriorityQueue<int, int>();
        distances[0] = 0;
        queue.Enqueue(0, 0);
        Span<Edge<int>> edges = stackalloc Edge<int>[8];
        while (queue.TryDequeue(out int node, out int distance))
        {
            if (distance > distances[node])
            {
                continue;
            }

            int count = graph.GetEdges(node, edges);
            for (int i = 0; i < count; i++)
            {
                (int to, int cost) = edges[i];
                if (distance + cost < distances[to])
                {
                    distances[to] = distance + cost;
                    queue.Enqueue(to, distance + cost);
                }
            }
        }

        return distances[^1];
    }

    [Benchmark]
    public int Dijkstra()
    {
        ShortestPaths.Dijkstra(new CostGrid(_grid, _cost), [0], _distances);
        return _distances[^1];
    }

    [Benchmark]
    public int Dial()
    {
        ShortestPaths.Dial(new CostGrid(_grid, _cost), 9, [0], _distances);
        return _distances[^1];
    }

    [Benchmark]
    public int AStarCornerToCorner()
    {
        var graph = new CostGrid(_grid, _cost);
        ShortestPaths.TryFindPath(graph, 0, _grid.NodeCount - 1, _grid.DistanceTo(_grid.NodeCount - 1), out _, out int distance);
        return distance;
    }

    [Benchmark]
    public int BreadthFirstIgnoringCosts()
    {
        ShortestPaths.BreadthFirst(_grid, [0], _distances);
        return _distances[^1];
    }

    private readonly ref struct CostGrid(GridGraph grid, ReadOnlySpan<int> cost) : IWeightedGraph<int>
    {
        private readonly GridGraph _grid = grid;
        private readonly ReadOnlySpan<int> _cost = cost;

        public int NodeCount => _grid.NodeCount;

        public int MaxDegree => 8;

        public int GetEdges(int node, Span<Edge<int>> edges)
        {
            Span<int> neighbors = stackalloc int[8];
            int count = _grid.GetNeighbors(node, neighbors);
            int written = 0;
            for (int i = 0; i < count; i++)
            {
                int to = neighbors[i];
                int cost = _cost[to];
                if (cost >= 0)
                {
                    edges[written++] = new Edge<int>(to, cost);
                }
            }

            return written;
        }
    }
}
