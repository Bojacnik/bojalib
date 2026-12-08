using Bojalib.Graphs;
using CsCheck;

namespace Bojalib.Tests.Graphs;

public class GraphTypesTests
{
    [Test]
    public void GridGraph_Neighbors_MatchNaiveDefinition()
    {
        Gen.Select(Gen.Int[1, 12], Gen.Int[1, 12], Gen.Bool).Sample(t =>
        {
            (int width, int height, bool diagonal) = t;
            var grid = new GridGraph(width, height, diagonal);
            grid.NodeCount.Should().Be(width * height);
            grid.MaxDegree.Should().Be(diagonal ? 8 : 4);
            Span<int> buffer = stackalloc int[8];
            Span<Edge<int>> edges = stackalloc Edge<int>[8];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int node = grid.IndexOf(x, y);
                    grid.PositionOf(node).Should().Be((x, y));
                    var expected = new List<int>();
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            bool step = (dx != 0 || dy != 0) && (diagonal || dx == 0 || dy == 0);
                            if (step && x + dx >= 0 && x + dx < width && y + dy >= 0 && y + dy < height)
                            {
                                expected.Add((y + dy) * width + x + dx);
                            }
                        }
                    }

                    int count = grid.GetNeighbors(node, buffer);
                    buffer[..count].ToArray().Should().BeEquivalentTo(expected);
                    grid.GetEdges(node, edges).Should().Be(count);
                    edges[..count].ToArray().Should().OnlyContain(e => e.Weight == 1 && expected.Contains(e.Target));
                    foreach (int other in expected)
                    {
                        grid.Distance(node, other).Should().Be(1);
                        grid.DistanceTo(other).Estimate(node).Should().Be(1);
                    }
                }
            }
        }, iter: TestScale.Iterations(100));
    }

    [Test]
    public void GridGraph_DistanceAndValidation()
    {
        var king = new GridGraph(10, 5, diagonal: true);
        var rook = new GridGraph(10, 5);
        king.Distance(king.IndexOf(0, 0), king.IndexOf(7, 3)).Should().Be(7);
        rook.Distance(rook.IndexOf(0, 0), rook.IndexOf(7, 3)).Should().Be(10);
        king.DistanceTo(5).Target.Should().Be(5);

        FluentActions.Invoking(() => new GridGraph(-1, 1)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new GridGraph(1, -1)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new GridGraph(100_000, 100_000)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => king.IndexOf(10, 0)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("x");
        FluentActions.Invoking(() => king.IndexOf(0, -1)).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("y");
        FluentActions.Invoking(() => king.PositionOf(50)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => king.DistanceTo(-1)).Should().Throw<ArgumentOutOfRangeException>();
        new GridGraph(0, 0).NodeCount.Should().Be(0);
    }

    [Test]
    public void GridGraph_Equality()
    {
        var a = new GridGraph(3, 4, true);
        var b = new GridGraph(3, 4, true);
        var c = new GridGraph(3, 4);
        (a == b).Should().BeTrue();
        (a != c).Should().BeTrue();
        a.Equals((object)b).Should().BeTrue();
        a.Equals("grid").Should().BeFalse();
        a.GetHashCode().Should().Be(b.GetHashCode());

        (a.DistanceTo(1) == b.DistanceTo(1)).Should().BeTrue();
        (a.DistanceTo(1) != a.DistanceTo(2)).Should().BeTrue();
        a.DistanceTo(1).Equals((object)b.DistanceTo(1)).Should().BeTrue();
        a.DistanceTo(1).Equals(null).Should().BeFalse();
        a.DistanceTo(1).GetHashCode().Should().Be(b.DistanceTo(1).GetHashCode());
    }

    [Test]
    public void AdjacencyGraph_GroupsEdgesBySourceInInputOrder()
    {
        var graph = new AdjacencyGraph<string>(4, [(2, 0, "a"), (0, 1, "b"), (2, 3, "c"), (0, 0, "d")]);

        graph.NodeCount.Should().Be(4);
        graph.EdgeCount.Should().Be(4);
        graph.MaxDegree.Should().Be(2);
        graph.EdgesFrom(0).ToArray().Should().Equal(new Edge<string>(1, "b"), new Edge<string>(0, "d"));
        graph.EdgesFrom(1).IsEmpty.Should().BeTrue();
        graph.EdgesFrom(2).ToArray().Should().Equal(new Edge<string>(0, "a"), new Edge<string>(3, "c"));

        Span<int> neighbors = stackalloc int[2];
        graph.GetNeighbors(2, neighbors).Should().Be(2);
        neighbors.ToArray().Should().Equal(0, 3);
        var edges = new Edge<string>[2];
        graph.GetEdges(0, edges).Should().Be(2);
        edges[1].Should().Be(new Edge<string>(0, "d"));
    }

    [Test]
    public void AdjacencyGraph_Undirected_StoresBothDirections()
    {
        var graph = new AdjacencyGraph<int>(3, [(0, 1, 5), (1, 2, 7)], undirected: true);

        graph.EdgeCount.Should().Be(4);
        graph.MaxDegree.Should().Be(2);
        graph.EdgesFrom(1).ToArray().Should().Equal(new Edge<int>(0, 5), new Edge<int>(2, 7));
        int[] distances = new int[3];
        ShortestPaths.Dijkstra(graph, [2], distances);
        distances.Should().Equal(12, 7, 0);
    }

    [Test]
    public void AdjacencyGraph_Validation()
    {
        FluentActions.Invoking(() => new AdjacencyGraph<int>(-1, [])).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new AdjacencyGraph<int>(2, [(0, 2, 1)])).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("edges");
        FluentActions.Invoking(() => new AdjacencyGraph<int>(2, [(-1, 0, 1)])).Should().Throw<ArgumentOutOfRangeException>();
        var graph = new AdjacencyGraph<int>(2, []);
        FluentActions.Invoking(() => graph.EdgesFrom(2)).Should().Throw<ArgumentOutOfRangeException>();
        graph.MaxDegree.Should().Be(0);
    }
}
