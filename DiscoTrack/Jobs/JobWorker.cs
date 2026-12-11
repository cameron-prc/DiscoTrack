using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs;

public class JobWorker(
	JobWorkerName name,
	IReadOnlyCollection<JobType> jobTypes,
	IJobStore jobStore,
	IServiceScopeFactory scopeFactory,
	TimeProvider timeProvider,
	ILogger<JobWorker> logger) : IJobWorker
{
	// With nothing due, the store is still looked at this often
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	// How long to hold off after the store itself could not be read or written
	private static readonly TimeSpan StoreFailureWait = TimeSpan.FromSeconds(10);

	private readonly Lock _pauseLock = new();
	private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

	public JobWorkerName Name { get; } = name;

	public IReadOnlyCollection<JobType> JobTypes { get; } = jobTypes;

	public void Pause(DateTimeOffset until)
	{
		lock (_pauseLock)
		{
			_pausedUntil = until > _pausedUntil ? until : _pausedUntil;
		}
	}

	// One pass failing, such as the store not being readable, does not end the worker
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
				logger.LogError(exception, "The {Worker} worker could not read or write the job store", Name);
				await Task.Delay(StoreFailureWait, timeProvider, stoppingToken);
			}
		}
	}

	private async Task RunNextOrWait(CancellationToken stoppingToken)
	{
		var workAddedSeen = jobStore.WorkAdded;
		var now = timeProvider.GetUtcNow();
		var pausedUntil = PausedUntil(now);
		var job = pausedUntil is null ? await jobStore.TakeNext(JobTypes, now.UtcDateTime, stoppingToken) : null;

		if (job is not null)
		{
			await Run(job, stoppingToken);

			return;
		}

		// Wake for whichever comes first: new work, the pause ending, or the wait of one of the worker's jobs being over
		var wakeAt = pausedUntil?.UtcDateTime ?? await jobStore.NextDue(JobTypes, now.UtcDateTime, stoppingToken);
		var wait = wakeAt is { } at ? at - now.UtcDateTime : LongestWait;

		await jobStore.WaitForWork(workAddedSeen, wait < LongestWait ? wait : LongestWait, stoppingToken);
	}

	private DateTimeOffset? PausedUntil(DateTimeOffset now)
	{
		lock (_pauseLock)
		{
			return _pausedUntil > now ? _pausedUntil : null;
		}
	}

	// Each job gets a scope of its own, so nothing one job read or built is left for the next.
	// The runner stores how the job ended; anything it lets out is a failure of the store itself.
	private async Task Run(Job job, CancellationToken stoppingToken)
	{
		await using var scope = scopeFactory.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IJobRunner>().Run(job, stoppingToken);
	}
}
