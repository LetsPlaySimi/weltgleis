using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace Weltgleis.Game;

/// <summary>
/// Work beside the main thread that uses the engine, such as reading models. It must be over before the engine goes away, but some of
/// its calls, such as getting the picture of a texture, wait for the main thread. So at the end the main thread keeps answering them.
/// </summary>
public static class Background
{
    private static readonly CancellationTokenSource End = new();
    private static readonly List<Task> Running = [];

    /// <summary>Cancelled when the game ends. Long work looks at it every now and then.</summary>
    public static CancellationToken Ending => End.Token;

    public static Task Run(Action work) => Watch(Task.Run(work, End.Token));

    public static Task<T> Run<T>(Func<T> work) => Watch(Task.Run(work, End.Token));

    private static T Watch<T>(T task) where T : Task
    {
        lock (Running)
        {
            Running.RemoveAll(t => t.IsCompleted);
            Running.Add(task);
        }
        return task;
    }

    /// <summary>Ends all work and waits for it. On the main thread, when the game ends.</summary>
    public static void Finish()
    {
        End.Cancel();
        Task[] left;
        lock (Running) left = [.. Running];
        while (!left.All(t => t.IsCompleted))
        {
            RenderingServer.ForceSync();
            Thread.Sleep(1);
        }
    }
}
