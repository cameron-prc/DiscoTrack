namespace DiscoTrack.Jobs;

/// <summary>
/// The worker for the jobs that call one provider. A worker runs its jobs one at a time, apart from the other workers,
/// so a provider that is slow or asks for a pause holds up only the jobs that call it.
/// </summary>
public interface IJobWorker
{
	JobWorkerName Name { get; }

	/// <summary>The job types the worker runs. Every job type belongs to exactly one worker.</summary>
	IReadOnlyCollection<JobType> JobTypes { get; }

	/// <summary>Stops the worker starting jobs until the given time. A pause already running longer is kept.</summary>
	void Pause(DateTimeOffset until);

	/// <summary>Runs the worker's jobs as they are queued, the highest priority first, until asked to stop.</summary>
	Task Run(CancellationToken stoppingToken);
}

public enum JobWorkerName
{
	/// <summary>Jobs that call no provider that asks for pauses.</summary>
	Local,
	MusicBrainz,
	Spotify
}
