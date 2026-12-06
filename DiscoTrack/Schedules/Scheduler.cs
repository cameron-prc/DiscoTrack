using DiscoTrack.Jobs;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Schedules;

public class Scheduler(
	ScheduleSettings settings,
	IScheduleRuns scheduleRuns,
	IJobQueue jobQueue,
	TimeProvider timeProvider,
	ILogger<Scheduler> logger) : IScheduler
{
	public async Task<IReadOnlyList<Schedule>> GetSchedules(CancellationToken ct)
	{
		var lastRuns = await scheduleRuns.GetLastRuns(ct);

		return Intervals()
			.Where(interval => interval.Every > TimeSpan.Zero)
			.Select(interval => new Schedule(interval.JobType, interval.Every, lastRuns.TryGetValue(interval.JobType, out var lastRunAt) ? lastRunAt : null))
			.ToList();
	}

	// The scheduler only queues: the queue drops a job whose last run is still waiting, so schedules cannot pile up
	public async Task<DateTimeOffset?> EnqueueDue(CancellationToken ct)
	{
		var now = timeProvider.GetUtcNow();
		var schedules = await GetSchedules(ct);
		var nextDueTimes = new List<DateTimeOffset>();

		foreach (var schedule in schedules)
		{
			if (!schedule.IsDue(now))
			{
				nextDueTimes.Add(schedule.NextDueAt!.Value);

				continue;
			}

			await jobQueue.Enqueue(new Job(schedule.JobType, priority: JobPriority.Scheduled), ct);
			await scheduleRuns.SaveLastRun(schedule.JobType, now, ct);
			nextDueTimes.Add(now + schedule.Every);
			logger.LogInformation("{JobType} queued on its schedule. It is next due in {Every}", schedule.JobType, schedule.Every);
		}

		return nextDueTimes.Count == 0 ? null : nextDueTimes.Min();
	}

	private IReadOnlyList<(JobType JobType, TimeSpan Every)> Intervals()
	{
		return
		[
			(JobType.SyncListenHistory, settings.ListenHistoryEvery),
			(JobType.SyncPlaylists, settings.PlaylistsEvery),
			(JobType.SyncDueArtistsWithDiscography, settings.ArtistDiscographyCheckEvery),
			(JobType.TrimJobHistory, settings.JobHistoryTrimEvery),
		];
	}
}
