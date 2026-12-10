namespace DiscoTrack.Jobs;

/// <summary>
/// The lanes jobs run in, and the pauses providers have asked for. Each lane runs one job at a time, apart from the other lanes,
/// so a provider that is slow or asks for a pause holds up only the jobs that call it.
/// </summary>
public interface ILanePauses
{
	/// <summary>The job types that run in the lane. Every job type runs in exactly one.</summary>
	IReadOnlyCollection<JobType> JobTypesIn(JobLane lane);

	/// <summary>Pauses the lane until the given time. A pause already running longer is kept.</summary>
	void Pause(JobLane lane, DateTimeOffset until);

	/// <summary>When the lane's pause ends, or null when it is not paused at the given time.</summary>
	DateTimeOffset? PausedUntil(JobLane lane, DateTimeOffset now);
}

public enum JobLane
{
	/// <summary>Jobs that call no provider that asks for pauses.</summary>
	Local,
	MusicBrainz,
	Spotify
}
