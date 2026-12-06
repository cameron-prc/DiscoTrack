namespace DiscoTrack.Schedules;

public interface IScheduler
{
	/// <summary>The schedules that are on, with when each last ran.</summary>
	Task<IReadOnlyList<Schedule>> GetSchedules(CancellationToken ct);

	/// <summary>Queues the job of every schedule that is due. Returns when the next one comes due, or null when no schedule is on.</summary>
	Task<DateTimeOffset?> EnqueueDue(CancellationToken ct);
}
