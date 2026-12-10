namespace DiscoTrack.Jobs;

public interface IJobRunner
{
	/// <summary>Runs a job the queue has handed out, then stores how it ended with the record of the attempt.</summary>
	Task Run(Job job, CancellationToken cancellationToken);
}
