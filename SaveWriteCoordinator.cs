using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Serializes writes that target the same save file, while allowing different files to write
/// concurrently. JSON serialization remains on the main thread by callers; disk writes run here.
/// </summary>
public static class SaveWriteCoordinator
{
    private sealed class WriteQueue
    {
        public Task Tail = Task.CompletedTask;
    }

    private static readonly Dictionary<string, WriteQueue> queues =
        new Dictionary<string, WriteQueue>(StringComparer.OrdinalIgnoreCase);
    private static readonly object gate = new object();

    public static long CoordinatedWrites;
    public static long WriteQueueMerges;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        lock (gate) queues.Clear();
        CoordinatedWrites = WriteQueueMerges = 0;
    }

    public static Task Enqueue(string path, Action write)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (write == null) throw new ArgumentNullException(nameof(write));

        lock (gate)
        {
            if (!queues.TryGetValue(path, out var queue))
                queues.Add(path, queue = new WriteQueue());
            else
                WriteQueueMerges++;

            var tail = queue.Tail;
            var result = tail.ContinueWith(_ =>
            {
                CoordinatedWrites++;
                write();
            }, TaskContinuationOptions.ExecuteSynchronously);
            queue.Tail = result;

            _ = result.ContinueWith(_ =>
            {
                lock (gate)
                    if (queues.TryGetValue(path, out var current) && ReferenceEquals(current.Tail, result))
                        queues.Remove(path);
            }, TaskContinuationOptions.ExecuteSynchronously);
            return result;
        }
    }

    public static Task EnqueueAsync(string path, Func<Task> write)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (write == null) throw new ArgumentNullException(nameof(write));

        lock (gate)
        {
            if (!queues.TryGetValue(path, out var queue))
                queues.Add(path, queue = new WriteQueue());
            else
                WriteQueueMerges++;

            var tail = queue.Tail;
            var result = tail.ContinueWith(async _ =>
            {
                CoordinatedWrites++;
                await write();
            }, TaskContinuationOptions.ExecuteSynchronously).Unwrap();
            queue.Tail = result;

            _ = result.ContinueWith(_ =>
            {
                lock (gate)
                    if (queues.TryGetValue(path, out var current) && ReferenceEquals(current.Tail, result))
                        queues.Remove(path);
            }, TaskContinuationOptions.ExecuteSynchronously);
            return result;
        }
    }
}
