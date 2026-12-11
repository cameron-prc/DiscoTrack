namespace DiscoTrack.Jobs.JobHandlers;

/// <summary>Does the work of one type of job, which it is given as the job's request.</summary>
public interface IJobHandler<TRequest>
	where TRequest : notnull
{
	Task Handle(TRequest request, CancellationToken ct);
}
