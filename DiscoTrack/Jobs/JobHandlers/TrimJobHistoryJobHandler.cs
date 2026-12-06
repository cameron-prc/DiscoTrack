using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class TrimJobHistoryJobHandler(
	IJobQueue jobQueue,
	JobSettings settings,
	TimeProvider timeProvider,
	ILogger<TrimJobHistoryJobHandler> logger) : ITrimJobHistoryJobHandler
{
	/// <summary>Removes the jobs that ended longer ago than history is kept for. Jobs waiting or running are never removed.</summary>
	public async Task Execute(CancellationToken ct)
	{
		if (settings.KeepHistoryFor <= TimeSpan.Zero)
		{
			logger.LogInformation("Job history is kept for ever, so nothing was removed");

			return;
		}

		var endedBefore = timeProvider.GetUtcNow().UtcDateTime - settings.KeepHistoryFor;
		var removed = await jobQueue.RemoveEndedBefore(endedBefore, ct);

		logger.LogInformation("{RemovedJobs} jobs that ended before {EndedBefore} removed from the job history", removed, endedBefore);
	}
}
