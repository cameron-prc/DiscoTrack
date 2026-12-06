namespace DiscoTrack.Jobs;

/// <summary>The record of each time a job ran.</summary>
public interface IJobAttempts
{
	/// <summary>Stores the attempt, in place of any attempt of the job already stored under the same number.</summary>
	Task Save(JobAttempt attempt, CancellationToken ct);

	/// <summary>The job's attempts, first to last.</summary>
	Task<IReadOnlyList<JobAttempt>> GetForJob(Guid jobId, CancellationToken ct);
}
