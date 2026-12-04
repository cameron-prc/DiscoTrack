namespace DiscoTrack.Jobs;

/// <summary>The lanes a provider has asked to slow down in. No job in a paused lane starts until its pause ends.</summary>
public interface ILanePauses
{
	/// <summary>Pauses the lane until the given time. A pause already running longer is kept.</summary>
	void Pause(JobLane lane, DateTimeOffset until);

	/// <summary>The lanes still paused at the given time, with when each pause ends.</summary>
	IReadOnlyDictionary<JobLane, DateTimeOffset> Current(DateTimeOffset now);
}
