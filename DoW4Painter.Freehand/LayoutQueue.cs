namespace DoW4Painter.Freehand;

/// <summary>
/// Work for a worker thread, asked for and handed over on the main thread (big zones' surface layouts, so the game doesn't
/// stand still): one job runs, one waits behind it; a newer one takes the waiting one's place, so a stamp dragged over
/// a big model never piles jobs up. A job already asked for isn't asked for twice. The work must touch no Unity object.
/// </summary>
internal sealed class LayoutQueue<T>
{
  sealed class Job
  {
    public string Key = "";
    public Func<CancellationToken, T> Work = null!;
    public Task<T>? Task;
    public readonly CancellationTokenSource Stop = new();
    public readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();
    public Action? Then;
  }

  Job? _running, _next, _asked;

  internal bool Busy => _running != null;
  /// <summary>Something is to happen when a job is done (WhenReady).</summary>
  internal bool Awaited => _running?.Then != null || _next?.Then != null;
  /// <summary>Seconds since the job running was asked for.</summary>
  internal double Seconds => _running?.Watch.Elapsed.TotalSeconds ?? 0;

  /// <summary>The job is running or waiting; WhenReady then means it.</summary>
  internal bool Has(string key)
  {
    var job = _running?.Key == key ? _running : _next?.Key == key ? _next : null;
    if (job != null)
    {
      _asked = job;
    }
    return job != null;
  }

  internal void Ask(string key, Func<CancellationToken, T> work)
  {
    if (Has(key))
    {
      return;
    }
    _asked = new Job { Key = key, Work = work };
    if (_running == null)
    {
      Start(_asked);
    }
    else
    {
      _next = _asked;
    }
  }

  void Start(Job job)
  {
    _running = job;
    var stop = job.Stop.Token;
    var work = job.Work;
    job.Task = Task.Run(() =>
    {
      T result = default!;
      SurfaceLayout.GivingWay(() => result = work(stop));
      return result;
    });
  }

  /// <summary>What to do on the main thread once the job asked for last is done, instead of what was to be done then;
  /// <paramref name="alone"/>: also instead of what waits for the other job.</summary>
  internal void WhenReady(Action then, bool alone)
  {
    foreach (var job in new[] { _running, _next })
    {
      if (job != null && (job == _asked || alone))
      {
        job.Then = job == _asked ? then : null;
      }
    }
  }

  /// <summary>Nobody waits any more: the job running goes on (its result is kept), the one behind it is let go. True when
  /// something was awaited.</summary>
  internal bool Drop()
  {
    var had = Awaited;
    if (_running != null)
    {
      _running.Then = null;
    }
    _next = null;
    return had;
  }

  /// <summary>Everything stopped (the worker notices within a moment; nothing waits for it).</summary>
  internal bool Stop()
  {
    var had = Drop();
    _running?.Stop.Cancel();
    _running = null;
    return had;
  }

  /// <summary>Every frame: a job that is done is handed to <paramref name="take"/>, the next starts, then what waited for
  /// it runs (it may ask for more).</summary>
  internal void Tick(Action<string, Task<T>> take)
  {
    if (_running is not { Task.IsCompleted: true } done)
    {
      return;
    }
    _running = null;
    if (_next is { } next)
    {
      _next = null;
      Start(next);
    }
    take(done.Key, done.Task!);
    done.Then?.Invoke();
  }
}
