using BenchmarkDotNet.Attributes;
using Bojalib.Graphs;

namespace Bojalib.Benchmarks;

/// <summary>
/// Shortest paths over a stored <see cref="AdjacencyGraph{TWeight}"/>: 1M nodes, each with <see cref="Degree"/> edges
/// to nearby nodes (within ±512, like a road network numbered along the map), weights 1–9. Unlike a grid, the graph
/// already holds its edges, so this measures how much reading them through <see cref="IWeightedGraph{TWeight}"/> costs.
/// </summary>
[MemoryDiagnoser]
public class AdjacencyGraphBenchmarks
{
    private const int Nodes = 1_000_000;
    private AdjacencyGraph<int> _ints = null!;
    private AdjacencyGraph<double> _doubles = null!;
    private int[] _intDistances = [];
    private double[] _doubleDistances = [];

    [Params(4, 16)]
    public int Degree { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        var ints = new (int, int, int)[Nodes * Degree];
        var doubles = new (int, int, double)[ints.Length];
        for (int node = 0, e = 0; node < Nodes; node++)
        {
            for (int i = 0; i < Degree; i++, e++)
            {
                int to = Math.Clamp(node + random.Next(-512, 513), 0, Nodes - 1);
                int weight = random.Next(1, 10);
                ints[e] = (node, to, weight);
                doubles[e] = (node, to, weight);
            }
        }

        _ints = new AdjacencyGraph<int>(Nodes, ints);
        _doubles = new AdjacencyGraph<double>(Nodes, doubles);
        _intDistances = new int[Nodes];
        _doubleDistances = new double[Nodes];
    }

    [Benchmark]
    public int DijkstraInt()
    {
        ShortestPaths.Dijkstra(_ints, [0], _intDistances);
        return _intDistances[^1];
    }

    [Benchmark]
    public double DijkstraDouble()
    {
        ShortestPaths.Dijkstra(_doubles, [0], _doubleDistances);
        return _doubleDistances[^1];
    }

    [Benchmark]
    public int Dial()
    {
        ShortestPaths.Dial(_ints, 9, [0], _intDistances);
        return _intDistances[^1];
    }
}
