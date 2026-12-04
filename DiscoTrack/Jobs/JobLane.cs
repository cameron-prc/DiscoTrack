using DiscoTrack.ExternalIds;

namespace DiscoTrack.Jobs;

/// <summary>Whose limits a job runs under. When a provider asks for a pause, only the jobs in its lane wait.</summary>
public enum JobLane
{
	Local,
	MusicBrainz,
	Spotify,
	YouTube
}

public static class JobLanes
{
	public static JobLane For(JobType type)
	{
		return type switch
		{
			JobType.SyncAlbumWithDiscography => JobLane.MusicBrainz,
			JobType.SyncArtistWithDiscography => JobLane.MusicBrainz,
			JobType.SyncListenHistory => JobLane.Spotify,
			_ => JobLane.Local,
		};
	}

	public static JobLane ForPlaylist(Provider playlistProvider)
	{
		return playlistProvider == Provider.YouTubePlaylist ? JobLane.YouTube : JobLane.Spotify;
	}
}
