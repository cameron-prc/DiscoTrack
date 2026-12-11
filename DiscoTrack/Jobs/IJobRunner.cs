namespace DiscoTrack.Jobs;

public interface IJobRunner
{
	/// <summary>Runs a job the store has handed out, then stores how it ended and queues another try when it is due one.</summary>
	Task Run(Job job, CancellationToken cancellationToken);
}
