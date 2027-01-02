using System;
using System.Threading;
using System.Threading.Tasks;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>
/// Longer work in the background, such as a download. It goes on while the player does something else. There is only
/// one at a time, because all of them use the same files.
/// </summary>
public sealed class Job : IProgress<BuildProgress>
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly Lock _lock = new();
    private BuildProgress _progress = new("Starting", 0, 0);
    private Task _task = Task.CompletedTask;

    private Job()
    {
    }

    /// <summary>The job that is running or was the last to run.</summary>
    public static Job? Current { get; private set; }
    public static bool IsBusy => Current is { IsRunning: true };

    public BuildProgress Progress
    {
        get
        {
            lock (_lock) return _progress;
        }
    }

    /// <summary>What to tell the player at the end, good or bad.</summary>
    public string Outcome { get; private set; } = "";
    public bool Succeeded { get; private set; }
    public bool IsRunning => !_task.IsCompleted;

    /// <param name="work">Runs in the background and returns what to tell the player.</param>
    /// <returns>Null if another job is still running.</returns>
    public static Job? Start(Func<IProgress<BuildProgress>, CancellationToken, Task<string>> work)
    {
        if (IsBusy) return null;
        var job = Current = new Job();
        job._task = Task.Run(() => job.Run(work));
        return job;
    }

    public void Cancel() => _cancel.Cancel();

    /// <summary>Stops when the game ends, so that no file is left half replaced. Does not wait long for work that cannot stop.</summary>
    public void Finish()
    {
        Cancel();
        _task.Wait(TimeSpan.FromSeconds(3));
    }

    void IProgress<BuildProgress>.Report(BuildProgress value)
    {
        lock (_lock) _progress = value;
    }

    private async Task Run(Func<IProgress<BuildProgress>, CancellationToken, Task<string>> work)
    {
        try
        {
            Outcome = await work(this, _cancel.Token);
            Succeeded = true;
        }
        catch (OperationCanceledException)
        {
            Outcome = "Stopped. What was downloaded is kept.";
        }
        catch (Exception e)
        {
            // Whatever goes wrong here must not end the game. The message is all the player can use.
            Outcome = e.Message;
        }
    }
}
