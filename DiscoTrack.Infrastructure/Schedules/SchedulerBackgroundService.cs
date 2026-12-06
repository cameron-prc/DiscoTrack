using DiscoTrack.Schedules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Infrastructure.Schedules;

public sealed class SchedulerBackgroundService(
	IServiceScopeFactory scopeFactory,
	TimeProvider timeProvider,
	ILogger<SchedulerBackgroundService> logger) : BackgroundService
{
	// How long to hold off after the schedules could not be read or a job could not be queued
	private static readonly TimeSpan FailureWait = TimeSpan.FromMinutes(1);

	private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

	/// <summary>Queues whatever is due, then sleeps until the next schedule comes due. Anything overdue at start up is queued at once.</summary>
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				var nextDueAt = await EnqueueDue(stoppingToken);

				if (nextDueAt is null)
				{
					logger.LogInformation("No schedule is on, so nothing will be queued on a schedule");

					return;
				}

				var wait = nextDueAt.Value - timeProvider.GetUtcNow();

				await Task.Delay(TimeSpan.FromTicks(Math.Clamp(wait.Ticks, 0, LongestWait.Ticks)), timeProvider, stoppingToken);
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
		}
	}

	private async Task<DateTimeOffset?> EnqueueDue(CancellationToken stoppingToken)
	{
		try
		{
			await using var scope = scopeFactory.CreateAsyncScope();

			return await scope.ServiceProvider.GetRequiredService<IScheduler>().EnqueueDue(stoppingToken);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogError(exception, "Scheduled jobs could not be queued");

			return timeProvider.GetUtcNow() + FailureWait;
		}
	}
}
