using DiscoTrack.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Infrastructure.Jobs;

public sealed class JobBackgroundService(
	IJobQueue jobQueue,
	IJobScheduler jobScheduler,
	ILanePauses lanePauses,
	IServiceScopeFactory scopeFactory,
	TimeProvider timeProvider,
	ILogger<JobBackgroundService> logger) : BackgroundService
{
	// With nothing due, the queue is still looked at this often
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	// How long to hold off after the queue itself could not be read
	private static readonly TimeSpan QueueFailureWait = TimeSpan.FromSeconds(10);

	/// <summary>
	/// Queues the scheduled jobs that are due, then runs one job at a time: the highest priority first,
	/// skipping any lane a provider has paused.
	/// </summary>
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await FailJobsLeftRunning(stoppingToken);

			while (!stoppingToken.IsCancellationRequested)
			{
				try
				{
					await RunNextOrWait(stoppingToken);
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					logger.LogError(exception, "The job queue could not be read or written");
					await Task.Delay(QueueFailureWait, timeProvider, stoppingToken);
				}
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
		}
	}

	// Nothing can be running at start up, so a job still marked running was cut off when the app last stopped
	private async Task FailJobsLeftRunning(CancellationToken stoppingToken)
	{
		var now = timeProvider.GetUtcNow().UtcDateTime;

		foreach (var job in await jobQueue.GetRunning(stoppingToken))
		{
			await jobQueue.Save(job, job.FailAsStopped(now), stoppingToken);
			logger.LogWarning("{JobType} job {JobId} was running when the app last stopped", job.Type, job.Id);
		}
	}

	private async Task RunNextOrWait(CancellationToken stoppingToken)
	{
		var nextScheduleDue = await jobScheduler.EnqueueDue(stoppingToken);
		var now = timeProvider.GetUtcNow();
		var pauses = lanePauses.Current(now);
		var job = await jobQueue.TakeNext(pauses.Keys.ToList(), now.UtcDateTime, stoppingToken);

		if (job is not null)
		{
			await Run(job, stoppingToken);

			return;
		}

		// Wake for whichever comes first: a new job, a job due to be tried again, a schedule coming due, or a pause ending
		var nextDue = await jobQueue.NextDue(now.UtcDateTime, stoppingToken);
		var wakeTimes = pauses.Values
			.Select(until => until.UtcDateTime)
			.ToList();

		if (nextDue is { } due)
		{
			wakeTimes.Add(due);
		}

		if (nextScheduleDue is { } scheduleDue)
		{
			wakeTimes.Add(scheduleDue.UtcDateTime);
		}

		var wait = wakeTimes.Count == 0 ? LongestWait : wakeTimes.Min() - now.UtcDateTime;

		await jobQueue.WaitForWork(wait < LongestWait ? wait : LongestWait, stoppingToken);
	}

	// The runner stores how the job ended. Anything it lets out is a failure of the queue itself.
	private async Task Run(Job job, CancellationToken stoppingToken)
	{
		await using var scope = scopeFactory.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IJobRunner>().Run(job, stoppingToken);
	}
}
