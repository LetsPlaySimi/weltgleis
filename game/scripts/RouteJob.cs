using System;
using System.Threading;
using System.Threading.Tasks;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>The making of one route in the background. It goes on while the player drives.</summary>
public sealed class RouteJob : IProgress<BuildProgress>
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly Lock _lock = new();
    private BuildProgress _progress = new("Starting", 0, 0);

    private RouteJob()
    {
    }

    /// <summary>The job that is running or was the last to run.</summary>
    public static RouteJob? Current { get; private set; }

    public BuildProgress Progress
    {
        get
        {
            lock (_lock) return _progress;
        }
    }

    /// <summary>Ends with the finished route, or with null if it failed or was cancelled.</summary>
    public Task<RouteInfo?> Result { get; private set; } = null!;
    /// <summary>Why there is no route.</summary>
    public string? Problem { get; private set; }
    public bool IsRunning => !Result.IsCompleted;

    public static RouteJob Start(RouteBuilder builder, RouteRequest request)
    {
        var job = Current = new RouteJob();
        job.Result = Task.Run(() => job.Run(builder, request));
        return job;
    }

    public void Cancel() => _cancel.Cancel();

    void IProgress<BuildProgress>.Report(BuildProgress value)
    {
        lock (_lock) _progress = value;
    }

    private async Task<RouteInfo?> Run(RouteBuilder builder, RouteRequest request)
    {
        try
        {
            return await builder.BuildAsync(request, this, _cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Problem = "Stopped. What was downloaded is kept.";
        }
        catch (Exception e)
        {
            // Whatever goes wrong here must not end the drive. The message is all the player can use.
            Problem = e.Message;
        }
        return null;
    }
}
