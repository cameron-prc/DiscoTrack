
namespace DiscoTrack.Jobs;

/// <summary>A job queued at a steady interval, with when it was last queued.</summary>
public record JobSchedule(JobType JobType, TimeSpan Every, DateTimeOffset? LastRunAt)
{
	/// <summary>When the job is next queued. A schedule that has never run is due at once.</summary>
	public DateTimeOffset? NextDueAt
	{
		get { return LastRunAt + Every; }
	}

	public bool IsDue(DateTimeOffset now)
	{
		return NextDueAt is not { } nextDueAt || nextDueAt <= now;
	}
}
