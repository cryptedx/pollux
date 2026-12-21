namespace Pollux.Core.Operations;

/// <summary>Runs transfer jobs one after another (parallel copies to one disk are slower, not faster) and keeps recent ones for display.</summary>
public sealed class Transfers
{
    private readonly object _gate = new();
    private readonly List<Pending> _pending = [];
    private readonly List<TransferJob> _jobs = [];
    private bool _pumping;
    private bool _transferring;

    /// <summary>Raised (on a worker thread) when a job is added, changes state or makes progress.</summary>
    public event Action<TransferJob>? Changed;

    public IReadOnlyList<TransferJob> Jobs
    {
        get { lock (_gate) return _jobs.ToList(); }
    }

    /// <summary>
    /// A Transfer runs, waits or still reports its end: true until the <c>finished</c> callback of the last one has
    /// returned, false once its <see cref="TransferJob.Ended"/> completes.
    /// </summary>
    public bool IsBusy
    {
        get { lock (_gate) return _transferring || _pending.Count > 0; }
    }

    /// <param name="finished">
    /// Called on the worker thread once the job has ended (also when it was cancelled before it ran), before the next job
    /// starts and while the queue still counts as busy. Whoever goes on after the end awaits <see cref="TransferJob.Ended"/>.
    /// </param>
    public TransferJob Enqueue(TransferRequest request, Func<TransferConflict, Task<ConflictDecision>> ask, Action<TransferJob>? finished = null)
    {
        var job = new TransferJob(request);
        job.ProgressChanged += () => Changed?.Invoke(job);
        job.StateChanged += () => Changed?.Invoke(job);
        lock (_gate)
        {
            _jobs.Add(job);
            _pending.Add(new(job, ask, finished));
            if (!_pumping)
            {
                _pumping = true;
                _ = Task.Run(PumpAsync);
            }
        }

        Changed?.Invoke(job);
        return job;
    }

    /// <summary>Removes finished jobs from the list.</summary>
    public void ClearFinished()
    {
        lock (_gate)
        {
            foreach (var j in _jobs.Where(j => j.IsFinished).ToList())
            {
                _jobs.Remove(j);
                j.Dispose();
            }
        }
    }

    private async Task PumpAsync()
    {
        while (true)
        {
            Pending next;
            lock (_gate)
            {
                if (_pending.Count == 0)
                {
                    _pumping = false;
                    return;
                }

                next = _pending[0];
                _pending.RemoveAt(0);
                _transferring = true;
            }

            if (next.Job.CancellationToken.IsCancellationRequested) next.Job.SetState(TransferState.Cancelled);
            else await TransferRunner.RunAsync(next.Job, next.Ask, CancellationToken.None).ConfigureAwait(false);

            next.Finished?.Invoke(next.Job);
            lock (_gate) _transferring = false;
            next.Job.MarkEnded();
        }
    }

    private sealed record Pending(TransferJob Job, Func<TransferConflict, Task<ConflictDecision>> Ask, Action<TransferJob>? Finished);
}
