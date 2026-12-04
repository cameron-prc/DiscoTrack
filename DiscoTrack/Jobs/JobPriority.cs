namespace DiscoTrack.Jobs;

/// <summary>Which pending job runs first. A higher priority always goes ahead of a lower one; within one, the oldest goes first.</summary>
public enum JobPriority
{
	/// <summary>Work another job fanned out, or a backfill.</summary>
	Bulk = 0,

	/// <summary>Work that runs on a schedule.</summary>
	Scheduled = 1,

	/// <summary>Work someone asked for and is waiting on.</summary>
	Requested = 2
}
