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
	// With nothing due, the queue and the schedules are still looked at this often
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	// How long to hold off after the queue itself could not be read or written
	private static readonly TimeSpan QueueFailureWait = TimeSpan.FromSeconds(10);

	/// <summary>
	/// Runs each lane on its own: one job at a time within a lane, the highest priority first, while the other lanes carry on.
	/// Alongside them, queues the scheduled jobs as they come due.
	/// </summary>
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await FailJobsLeftRunning(stoppingToken);

			var lanes = Enum.GetValues<JobLane>().Select(lane => Repeat(() => RunNextOrWait(lane, stoppingToken), stoppingToken));

			await Task.WhenAll(lanes.Append(Repeat(() => QueueSchedulesThenWait(stoppingToken), stoppingToken)));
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

	// One pass failing, such as the queue not being readable, does not end the loop
	private async Task Repeat(Func<Task> pass, CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				await pass();
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				logger.LogError(exception, "The job queue could not be read or written");
				await Task.Delay(QueueFailureWait, timeProvider, stoppingToken);
			}
		}
	}

	private async Task RunNextOrWait(JobLane lane, CancellationToken stoppingToken)
	{
		var workAddedSeen = jobQueue.WorkAdded;
		var now = timeProvider.GetUtcNow();
		var types = lanePauses.JobTypesIn(lane);
		var pausedUntil = lanePauses.PausedUntil(lane, now);
		var job = pausedUntil is null ? await jobQueue.TakeNext(types, now.UtcDateTime, stoppingToken) : null;

		if (job is not null)
		{
			await Run(job, stoppingToken);

			return;
		}

		// Wake for whichever comes first: new work, the lane's pause ending, or the wait of one of its jobs being over
		var wakeAt = pausedUntil?.UtcDateTime ?? await jobQueue.NextDue(types, now.UtcDateTime, stoppingToken);
		var wait = wakeAt is { } at ? at - now.UtcDateTime : LongestWait;

		await jobQueue.WaitForWork(workAddedSeen, wait < LongestWait ? wait : LongestWait, stoppingToken);
	}

	// The scheduler only queues, so this never waits on a job
	private async Task QueueSchedulesThenWait(CancellationToken stoppingToken)
	{
		var nextDueAt = await jobScheduler.EnqueueDue(stoppingToken);
		var wait = nextDueAt is { } dueAt ? dueAt - timeProvider.GetUtcNow() : LongestWait;

		await Task.Delay(TimeSpan.FromTicks(Math.Clamp(wait.Ticks, 0, LongestWait.Ticks)), timeProvider, stoppingToken);
	}

	// The runner stores how the job ended. Anything it lets out is a failure of the queue itself.
	private async Task Run(Job job, CancellationToken stoppingToken)
	{
		await using var scope = scopeFactory.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IJobRunner>().Run(job, stoppingToken);
	}
}
