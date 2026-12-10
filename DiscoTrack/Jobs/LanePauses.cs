using System.Collections.Concurrent;

namespace DiscoTrack.Jobs;

public class LanePauses : ILanePauses
{
	private readonly ConcurrentDictionary<JobLane, DateTimeOffset> _pauses = new();

	public IReadOnlyCollection<JobType> JobTypesIn(JobLane lane)
	{
		return Enum.GetValues<JobType>()
			.Where(type => LaneOf(type) == lane)
			.ToList();
	}

	public void Pause(JobLane lane, DateTimeOffset until)
	{
		_pauses.AddOrUpdate(lane, until, (_, current) => current > until ? current : until);
	}

	public DateTimeOffset? PausedUntil(JobLane lane, DateTimeOffset now)
	{
		return _pauses.TryGetValue(lane, out var until) && until > now ? until : null;
	}

	// Every job type is listed, so a new one has to say which lane it runs in
	private static JobLane LaneOf(JobType type)
	{
		return type switch
		{
			JobType.SyncAlbumWithDiscography => JobLane.MusicBrainz,
			JobType.SyncArtistWithDiscography => JobLane.MusicBrainz,
			JobType.SyncListenHistory => JobLane.Spotify,
			JobType.SyncPlaylists => JobLane.Spotify,
			JobType.SyncPlaylist => JobLane.Spotify,
			JobType.SyncLibrary => JobLane.Local,
			JobType.SyncAllArtistsWithDiscography => JobLane.Local,
			JobType.SyncDueArtistsWithDiscography => JobLane.Local,
			JobType.TrimJobHistory => JobLane.Local,
		};
	}
}
