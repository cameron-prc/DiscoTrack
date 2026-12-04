namespace DiscoTrack.Jobs;

public interface IJobQueue
{
	/// <summary>
	/// Adds the job. When a job of the same type and target is already pending or running, nothing is added:
	/// that job takes the higher of the two priorities.
	/// </summary>
	Task Enqueue(Job job, CancellationToken ct);

	/// <summary>
	/// Takes the pending job to run next and marks it running: the highest priority, then the oldest,
	/// leaving out jobs in a paused lane and jobs still waiting to be tried again. Null when there is none.
	/// </summary>
	Task<Job?> TakeNext(IReadOnlyCollection<JobLane> pausedLanes, DateTime now, CancellationToken ct);

	/// <summary>Stores what running the job did to it.</summary>
	Task Save(Job job, CancellationToken ct);

	/// <summary>The soonest time after now that a pending job stops waiting to be tried again.</summary>
	Task<DateTime?> NextDue(DateTime now, CancellationToken ct);

	/// <summary>Returns when a job is enqueued, or once the given time has passed.</summary>
	Task WaitForWork(TimeSpan atMost, CancellationToken ct);

	/// <summary>Puts back every job marked running. Called at start up, when nothing can be running.</summary>
	Task ReleaseRunning(CancellationToken ct);

	/// <summary>The jobs changed most recently, newest first.</summary>
	Task<IReadOnlyList<Job>> GetRecent(int limit, CancellationToken ct);

	/// <summary>Puts a failed job back to run again from its first attempt.</summary>
	Task Retry(Guid jobId, CancellationToken ct);
}
