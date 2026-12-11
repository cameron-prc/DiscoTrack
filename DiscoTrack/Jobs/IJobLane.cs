namespace DiscoTrack.Jobs;

/// <summary>
/// The queue for the jobs that call one provider. A lane runs its jobs one at a time, apart from the other lanes,
/// so a provider that is slow or asks for a pause holds up only the jobs that call it.
/// </summary>
public interface IJobLane
{
	JobLaneName Name { get; }

	/// <summary>The job types the lane runs. Every job type belongs to exactly one lane.</summary>
	IReadOnlyCollection<JobType> JobTypes { get; }

	/// <summary>Stops the lane starting jobs until the given time. A pause already running longer is kept.</summary>
	void Pause(DateTimeOffset until);

	/// <summary>Runs the lane's jobs as they are queued, the highest priority first, until asked to stop.</summary>
	Task Run(CancellationToken stoppingToken);
}

public enum JobLaneName
{
	/// <summary>Jobs that call no provider that asks for pauses.</summary>
	Local,
	MusicBrainz,
	Spotify
}
