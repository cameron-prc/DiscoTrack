using System.Collections.Concurrent;

namespace DiscoTrack.Jobs;

public class LanePauses : ILanePauses
{
	private readonly ConcurrentDictionary<JobLane, DateTimeOffset> _pauses = new();

	public void Pause(JobLane lane, DateTimeOffset until)
	{
		_pauses.AddOrUpdate(lane, until, (_, current) => current > until ? current : until);
	}

	public IReadOnlyDictionary<JobLane, DateTimeOffset> Current(DateTimeOffset now)
	{
		return _pauses
			.Where(pause => pause.Value > now)
			.ToDictionary(pause => pause.Key, pause => pause.Value);
	}
}
