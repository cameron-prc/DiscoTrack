using DiscoTrack.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Infrastructure.Jobs;

public sealed class JobBackgroundService(
	IJobQueue jobQueue,
	ILanePauses lanePauses,
	IServiceScopeFactory scopeFactory,
	TimeProvider timeProvider,
	ILogger<JobBackgroundService> logger) : BackgroundService
{
	// With nothing due, the queue is still looked at this often
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	// How long to hold off after the queue itself could not be read
	private static readonly TimeSpan QueueFailureWait = TimeSpan.FromSeconds(10);

	/// <summary>Runs one job at a time: the highest priority first, skipping any lane a provider has paused.</summary>
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await jobQueue.ReleaseRunning(stoppingToken);

			while (!stoppingToken.IsCancellationRequested)
			{
				try
				{
					await RunNextOrWait(stoppingToken);
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					logger.LogError(exception, "The job queue could not be read");
					await Task.Delay(QueueFailureWait, timeProvider, stoppingToken);
				}
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
		}
	}

	private async Task RunNextOrWait(CancellationToken stoppingToken)
	{
		var now = timeProvider.GetUtcNow();
		var pauses = lanePauses.Current(now);
		var job = await jobQueue.TakeNext(pauses.Keys.ToList(), now.UtcDateTime, stoppingToken);

		if (job is not null)
		{
			await Run(job, stoppingToken);

			return;
		}

		// Wake for whichever comes first: a new job, a job due to be tried again, or a pause ending
		var nextDue = await jobQueue.NextDue(now.UtcDateTime, stoppingToken);
		var wakeTimes = pauses.Values
			.Select(until => until.UtcDateTime)
			.ToList();

		if (nextDue is { } due)
		{
			wakeTimes.Add(due);
		}

		var wait = wakeTimes.Count == 0 ? LongestWait : wakeTimes.Min() - now.UtcDateTime;

		await jobQueue.WaitForWork(wait < LongestWait ? wait : LongestWait, stoppingToken);
	}

	private async Task Run(Job job, CancellationToken stoppingToken)
	{
		try
		{
			await using var scope = scopeFactory.CreateAsyncScope();
			var runner = scope.ServiceProvider.GetRequiredService<IJobRunner>();
			await runner.Start(job, stoppingToken);
		}
		catch (Exception exception)
		{
			job.MarkAsFailed(exception.Message);
			logger.LogError(exception, "{JobType} job {JobId} escaped the runner", job.Type, job.Id);
		}

		await jobQueue.Save(job, CancellationToken.None);
	}
}
