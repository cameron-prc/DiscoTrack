namespace DiscoTrack.Jobs;

public interface IJobQueue
{
	/// <summary>
	/// Adds the job. When a job of the same type and target is already pending or running, nothing is added:
	/// that job takes the higher of the two priorities.
	/// </summary>
	Task Enqueue(Job job, CancellationToken ct);

	/// <summary>
	/// Takes the pending job of the given types to run next and marks it running: the highest priority, then the oldest,
	/// leaving out jobs whose wait is not over. Null when there is none.
	/// </summary>
	Task<Job?> TakeNext(IReadOnlyCollection<JobType> types, DateTime now, CancellationToken ct);

	/// <summary>Stores how the job ended and, when the work is to be tried again, queues the job that tries it.</summary>
	Task Save(Job job, Job? retry, CancellationToken ct);

	/// <summary>The soonest time after now that the wait of a pending job of the given types is over.</summary>
	Task<DateTime?> NextDue(IReadOnlyCollection<JobType> types, DateTime now, CancellationToken ct);

	/// <summary>How many times work has been added. Read before looking for work, then handed to <see cref="WaitForWork"/>.</summary>
	long WorkAdded { get; }

	/// <summary>
	/// Returns once work has been added since the count was read, or the given time has passed.
	/// Work added between the count being read and this call is not missed.
	/// </summary>
	Task WaitForWork(long workAddedSeen, TimeSpan atMost, CancellationToken ct);

	/// <summary>Removes the completed and failed jobs that ended before the time. Returns how many jobs went.</summary>
	Task<int> RemoveEndedBefore(DateTime endedBefore, CancellationToken ct);

	/// <summary>The job with the id, or null when there is none.</summary>
	Task<Job?> Get(Guid jobId, CancellationToken ct);

	/// <summary>Every job that is a try at the same work, first to last.</summary>
	Task<IReadOnlyList<Job>> GetRuns(Guid baseId, CancellationToken ct);

	/// <summary>The jobs running now.</summary>
	Task<IReadOnlyList<Job>> GetRunning(CancellationToken ct);

	/// <summary>For each type with jobs waiting: how many, and the given number that run next.</summary>
	Task<IReadOnlyList<PendingJobs>> GetPending(int next, CancellationToken ct);

	/// <summary>The failed jobs whose work has not been queued again since, newest first.</summary>
	Task<IReadOnlyList<Job>> GetFailed(int limit, CancellationToken ct);

	/// <summary>The completed jobs that work on everything rather than one thing, newest first.</summary>
	Task<IReadOnlyList<Job>> GetRecentlyCompleted(int limit, CancellationToken ct);

	/// <summary>When each scheduled job type was last queued. Kept so a restart does not queue everything again or wait a full interval.</summary>
	Task<IReadOnlyDictionary<JobType, DateTimeOffset>> GetLastScheduledRuns(CancellationToken ct);

	/// <summary>Stores when the scheduled job type was last queued, in place of the time already held for it.</summary>
	Task SaveLastScheduledRun(JobType jobType, DateTimeOffset ranAt, CancellationToken ct);
}

/// <summary>How many jobs of a type are waiting, with the ones that run next.</summary>
public record PendingJobs(JobType Type, int Count, IReadOnlyList<Job> Next);
