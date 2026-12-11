using System.Diagnostics;

namespace Bojalib.Graphs;

/// <summary>
/// A rectangular grid of cells, each connected to its 4 orthogonal or all 8 surrounding neighbors. Node
/// <c>y * Width + x</c> is the cell at (x, y). Every edge has weight 1.
/// </summary>
/// <remarks>
/// For walls, terrain costs or one-way cells, wrap it in your own <see cref="IGraph"/> or
/// <see cref="IWeightedGraph{TWeight}"/> (a <see langword="ref struct"/> can hold the cost map as a span) and filter
/// or weight the neighbors it returns.
/// </remarks>
[DebuggerDisplay("{Width}×{Height}, Diagonal = {Diagonal}")]
public readonly struct GridGraph : IGraph, IWeightedGraph<int>, IEquatable<GridGraph>
{
    /// <summary>Creates a grid of <paramref name="width"/> × <paramref name="height"/> cells.</summary>
    /// <param name="width">The number of columns.</param>
    /// <param name="height">The number of rows.</param>
    /// <param name="diagonal"><see langword="true"/> to connect diagonal neighbors too (king moves).</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative, or the grid has more than
    /// <see cref="int.MaxValue"/> cells.</exception>
    public GridGraph(int width, int height, bool diagonal = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)width * height, int.MaxValue, nameof(width));
        Width = width;
        Height = height;
        Diagonal = diagonal;
    }

    /// <summary>Gets the number of columns.</summary>
    public int Width { get; }

    /// <summary>Gets the number of rows.</summary>
    public int Height { get; }

    /// <summary>Gets whether diagonal neighbors are connected.</summary>
    public bool Diagonal { get; }

    /// <inheritdoc cref="IGraph.NodeCount"/>
    public int NodeCount => Width * Height;

    /// <inheritdoc cref="IGraph.MaxDegree"/>
    public int MaxDegree => Diagonal ? 8 : 4;

    /// <summary>Gets the node of the cell at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <returns><c>y * Width + x</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The cell is outside the grid.</exception>
    public int IndexOf(int x, int y)
    {
        if ((uint)x >= (uint)Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        if ((uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }

        return y * Width + x;
    }

    /// <summary>Gets the cell of a node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Its column and row.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is outside the grid.</exception>
    public (int X, int Y) PositionOf(int node)
    {
        CheckNode(node);
        (int y, int x) = Math.DivRem(node, Width);
        return (x, y);
    }

    /// <summary>Gets the number of steps between two cells on an empty grid: the Chebyshev distance with diagonal
    /// moves, the Manhattan distance without.</summary>
    /// <param name="from">One node.</param>
    /// <param name="to">The other node.</param>
    /// <returns>The step count.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A node is outside the grid.</exception>
    public int Distance(int from, int to)
    {
        (int ax, int ay) = PositionOf(from);
        (int bx, int by) = PositionOf(to);
        int dx = Math.Abs(ax - bx);
        int dy = Math.Abs(ay - by);
        return Diagonal ? Math.Max(dx, dy) : dx + dy;
    }

    /// <summary>Gets an A* heuristic that estimates the remaining steps to <paramref name="target"/> with
    /// <see cref="Distance"/>. It is admissible whenever every step costs at least 1.</summary>
    /// <param name="target">The target node.</param>
    /// <returns>The heuristic.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="target"/> is outside the grid.</exception>
    public GridDistance DistanceTo(int target)
    {
        CheckNode(target);
        return new GridDistance(this, target);
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetNeighbors(int node, Span<int> buffer)
    {
        Span<int> neighbors = buffer;
        (int x, int y) = PositionOf(node);
        int width = Width;
        bool left = x > 0, right = x < width - 1, up = y > 0, down = y < Height - 1;
        int count = 0;
        if (up)
        {
            neighbors[count++] = node - width;
        }

        if (right)
        {
            neighbors[count++] = node + 1;
        }

        if (down)
        {
            neighbors[count++] = node + width;
        }

        if (left)
        {
            neighbors[count++] = node - 1;
        }

        if (Diagonal)
        {
            if (up && right)
            {
                neighbors[count++] = node - width + 1;
            }

            if (down && right)
            {
                neighbors[count++] = node + width + 1;
            }

            if (down && left)
            {
                neighbors[count++] = node + width - 1;
            }

            if (up && left)
            {
                neighbors[count++] = node - width - 1;
            }
        }

        return neighbors[..count];
    }

    /// <inheritdoc/>
    public ReadOnlySpan<Edge<int>> GetEdges(int node, Span<Edge<int>> buffer)
    {
        ReadOnlySpan<int> neighbors = GetNeighbors(node, stackalloc int[8]);
        for (int i = 0; i < neighbors.Length; i++)
        {
            buffer[i] = new Edge<int>(neighbors[i], 1);
        }

        return buffer[..neighbors.Length];
    }

    /// <inheritdoc/>
    public bool Equals(GridGraph other) => Width == other.Width && Height == other.Height && Diagonal == other.Diagonal;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GridGraph other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Width, Height, Diagonal);

    /// <summary>Compares two grids by dimensions and connectivity.</summary>
    /// <param name="left">One grid.</param>
    /// <param name="right">The other grid.</param>
    /// <returns><see langword="true"/> if they are the same graph.</returns>
    public static bool operator ==(GridGraph left, GridGraph right) => left.Equals(right);

    /// <summary>Compares two grids by dimensions and connectivity.</summary>
    /// <param name="left">One grid.</param>
    /// <param name="right">The other grid.</param>
    /// <returns><see langword="true"/> if they are different graphs.</returns>
    public static bool operator !=(GridGraph left, GridGraph right) => !left.Equals(right);

    private void CheckNode(int node)
    {
        if ((uint)node >= (uint)NodeCount)
        {
            throw new ArgumentOutOfRangeException(nameof(node));
        }
    }
}

/// <summary>The <see cref="GridGraph.Distance"/> to a fixed target, as an A* heuristic.</summary>
public readonly struct GridDistance : IHeuristic<int>, IEquatable<GridDistance>
{
    private readonly GridGraph _grid;

    internal GridDistance(GridGraph grid, int target)
    {
        _grid = grid;
        Target = target;
    }

    /// <summary>Gets the target node.</summary>
    public int Target { get; }

    /// <inheritdoc/>
    public int Estimate(int node) => _grid.Distance(node, Target);

    /// <inheritdoc/>
    public bool Equals(GridDistance other) => _grid == other._grid && Target == other.Target;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GridDistance other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_grid, Target);

    /// <summary>Compares two heuristics.</summary>
    /// <param name="left">One heuristic.</param>
    /// <param name="right">The other heuristic.</param>
    /// <returns><see langword="true"/> if they are equal.</returns>
    public static bool operator ==(GridDistance left, GridDistance right) => left.Equals(right);

    /// <summary>Compares two heuristics.</summary>
    /// <param name="left">One heuristic.</param>
    /// <param name="right">The other heuristic.</param>
    /// <returns><see langword="true"/> if they differ.</returns>
    public static bool operator !=(GridDistance left, GridDistance right) => !left.Equals(right);
}
