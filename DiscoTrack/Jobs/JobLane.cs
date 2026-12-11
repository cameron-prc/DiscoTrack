using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs;

public class JobLane(
	JobLaneName name,
	IReadOnlyCollection<JobType> jobTypes,
	IJobQueue jobQueue,
	IServiceScopeFactory scopeFactory,
	TimeProvider timeProvider,
	ILogger<JobLane> logger) : IJobLane
{
	// With nothing due, the queue is still looked at this often
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	// How long to hold off after the queue itself could not be read or written
	private static readonly TimeSpan QueueFailureWait = TimeSpan.FromSeconds(10);

	private readonly Lock _pauseLock = new();
	private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

	public JobLaneName Name { get; } = name;

	public IReadOnlyCollection<JobType> JobTypes { get; } = jobTypes;

	public void Pause(DateTimeOffset until)
	{
		lock (_pauseLock)
		{
			_pausedUntil = until > _pausedUntil ? until : _pausedUntil;
		}
	}

	// One pass failing, such as the queue not being readable, does not end the lane
	public async Task Run(CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				await RunNextOrWait(stoppingToken);
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				logger.LogError(exception, "The {Lane} lane could not read or write the job queue", Name);
				await Task.Delay(QueueFailureWait, timeProvider, stoppingToken);
			}
		}
	}

	private async Task RunNextOrWait(CancellationToken stoppingToken)
	{
		var workAddedSeen = jobQueue.WorkAdded;
		var now = timeProvider.GetUtcNow();
		var pausedUntil = PausedUntil(now);
		var job = pausedUntil is null ? await jobQueue.TakeNext(JobTypes, now.UtcDateTime, stoppingToken) : null;

		if (job is not null)
		{
			await Run(job, stoppingToken);

			return;
		}

		// Wake for whichever comes first: new work, the pause ending, or the wait of one of the lane's jobs being over
		var wakeAt = pausedUntil?.UtcDateTime ?? await jobQueue.NextDue(JobTypes, now.UtcDateTime, stoppingToken);
		var wait = wakeAt is { } at ? at - now.UtcDateTime : LongestWait;

		await jobQueue.WaitForWork(workAddedSeen, wait < LongestWait ? wait : LongestWait, stoppingToken);
	}

	private DateTimeOffset? PausedUntil(DateTimeOffset now)
	{
		lock (_pauseLock)
		{
			return _pausedUntil > now ? _pausedUntil : null;
		}
	}

	// Each job gets a scope of its own, so nothing one job read or built is left for the next.
	// The runner stores how the job ended; anything it lets out is a failure of the queue itself.
	private async Task Run(Job job, CancellationToken stoppingToken)
	{
		await using var scope = scopeFactory.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IJobRunner>().Run(job, stoppingToken);
	}
}
