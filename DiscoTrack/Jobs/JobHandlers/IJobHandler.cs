namespace DiscoTrack.Jobs.JobHandlers;

/// <summary>Does the work of a job. Registered under each job type it handles.</summary>
public interface IJobHandler
{
	Task Execute(Job job, CancellationToken ct);
}
