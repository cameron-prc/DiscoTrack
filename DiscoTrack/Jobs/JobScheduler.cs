using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs;

public class JobScheduler(
	JobSettings settings,
	IJobQueue jobQueue,
	TimeProvider timeProvider,
	ILogger<JobScheduler> logger) : IJobScheduler
{
	public async Task<IReadOnlyList<JobSchedule>> GetSchedules(CancellationToken ct)
	{
		var lastRuns = await jobQueue.GetLastScheduledRuns(ct);

		return settings.Schedules
			.Where(every => every.Value > TimeSpan.Zero)
			.OrderBy(every => every.Key)
			.Select(every => new JobSchedule(every.Key, every.Value, lastRuns.TryGetValue(every.Key, out var lastRunAt) ? lastRunAt : null))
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
			await jobQueue.SaveLastScheduledRun(schedule.JobType, now, ct);
			nextDueTimes.Add(now + schedule.Every);
			logger.LogInformation("{JobType} queued on its schedule. It is next due in {Every}", schedule.JobType, schedule.Every);
		}

		return nextDueTimes.Count == 0 ? null : nextDueTimes.Min();
	}
}

/// <summary>A job queued at a steady interval, with when it was last queued.</summary>
public record JobSchedule(JobType JobType, TimeSpan Every, DateTimeOffset? LastRunAt)
{
	/// <summary>When the job is next queued. A schedule that has never run is due at once.</summary>
	public DateTimeOffset? NextDueAt
	{
		get { return LastRunAt + Every; }
	}

	public bool IsDue(DateTimeOffset now)
	{
		return NextDueAt is not { } nextDueAt || nextDueAt <= now;
	}
}
