using System;
using System.Collections.Generic;

/// <summary>
/// Pooled visited-set and queue for the short breadth-first searches AI code runs many times per
/// turn. Rent with a using declaration so the buffers return to the pool on every exit path:
/// <code>using var bfs = BfsScratch.Rent();</code>
/// Nested searches are safe; each rent hands out its own buffers.
/// </summary>
public readonly struct BfsScratch : IDisposable
{
    private const int MaxPooled = 8;
    private static readonly Stack<HashSet<int>> visitedPool = new Stack<HashSet<int>>();
    private static readonly Stack<Queue<(int tile, int dist)>> queuePool = new Stack<Queue<(int tile, int dist)>>();

    public readonly HashSet<int> Visited;
    public readonly Queue<(int tile, int dist)> Queue;

    private BfsScratch(HashSet<int> visited, Queue<(int tile, int dist)> queue)
    {
        Visited = visited;
        Queue = queue;
    }

    public static BfsScratch Rent()
    {
        var visited = visitedPool.Count > 0 ? visitedPool.Pop() : new HashSet<int>();
        var queue = queuePool.Count > 0 ? queuePool.Pop() : new Queue<(int tile, int dist)>();
        return new BfsScratch(visited, queue);
    }

    public void Dispose()
    {
        if (Visited == null) return;
        Visited.Clear();
        Queue.Clear();
        if (visitedPool.Count >= MaxPooled) return;
        visitedPool.Push(Visited);
        queuePool.Push(Queue);
    }
}
