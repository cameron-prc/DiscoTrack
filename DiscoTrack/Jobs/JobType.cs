namespace DiscoTrack.Jobs;

public enum JobType
{
	SyncLibrary,
	SyncAlbumWithDiscography,
	SyncArtistWithDiscography,
	SyncAllArtistsWithDiscography,
	SyncDueArtistsWithDiscography,
	SyncListenHistory,
	SyncPlaylists,
	SyncPlaylist,
	TrimJobHistory
}
