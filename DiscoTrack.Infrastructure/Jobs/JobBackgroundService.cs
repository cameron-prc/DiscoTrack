using DiscoTrack.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Infrastructure.Jobs;

public sealed class JobBackgroundService(
	IJobStore jobStore,
	IJobScheduler jobScheduler,
	IEnumerable<IJobWorker> workers,
	TimeProvider timeProvider,
	ILogger<JobBackgroundService> logger) : BackgroundService
{
	// With no schedule due, the schedules are still looked at this often
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	// How long to hold off after the schedules could not be read or a job could not be queued
	private static readonly TimeSpan FailureWait = TimeSpan.FromSeconds(10);

	/// <summary>Starts every worker, each of which runs its own jobs, and alongside them queues the scheduled jobs as they come due.</summary>
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await FailJobsLeftRunning(stoppingToken);
			await Task.WhenAll(workers.Select(worker => worker.Run(stoppingToken)).Append(QueueSchedules(stoppingToken)));
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
		}
	}

	// Nothing can be running at start up, so a job still marked running was cut off when the app last stopped
	private async Task FailJobsLeftRunning(CancellationToken stoppingToken)
	{
		var now = timeProvider.GetUtcNow().UtcDateTime;

		foreach (var job in await jobStore.GetRunning(stoppingToken))
		{
			job.Fail([Job.StoppedError]);
			await jobStore.Save(job, JobRetryPolicy.CanRetry(job) ? JobRetryPolicy.Retry(job, now) : null, stoppingToken);
			logger.LogWarning("{JobType} job {JobId} was running when the app last stopped", job.Type, job.Id);
		}
	}

	// The scheduler only queues, so this never waits on a job
	private async Task QueueSchedules(CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				var nextDueAt = await jobScheduler.EnqueueDue(stoppingToken);
				var wait = nextDueAt is { } dueAt ? dueAt - timeProvider.GetUtcNow() : LongestWait;

				await Task.Delay(TimeSpan.FromTicks(Math.Clamp(wait.Ticks, 0, LongestWait.Ticks)), timeProvider, stoppingToken);
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				logger.LogError(exception, "Scheduled jobs could not be queued");
				await Task.Delay(FailureWait, timeProvider, stoppingToken);
			}
		}
	}
}
