using DiscoTrack.Jobs;

namespace DiscoTrack.Schedules;

/// <summary>When each scheduled job was last queued. Kept so a restart does not queue everything again or wait a full interval.</summary>
public interface IScheduleRuns
{
	Task<IReadOnlyDictionary<JobType, DateTimeOffset>> GetLastRuns(CancellationToken ct);
	Task SaveLastRun(JobType jobType, DateTimeOffset ranAt, CancellationToken ct);
}
