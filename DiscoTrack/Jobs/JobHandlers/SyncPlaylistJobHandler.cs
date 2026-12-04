using DiscoTrack.Playlists;
using DiscoTrack.Playlists.ImportPlaylist;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncPlaylistJobHandler(IImportPlaylistService importPlaylist, ILogger<SyncPlaylistJobHandler> logger) : ISyncPlaylistJobHandler
{
	public async Task Execute(PlaylistId playlistId, CancellationToken cancellationToken)
	{
		var result = await importPlaylist.Run(playlistId, onlyWhenChanged: false, cancellationToken);

		if (result.IsLeft)
		{
			foreach (var error in result.GetLeft)
			{
				logger.LogError("Playlist {PlaylistId} sync failed: {Error}", playlistId, error);
			}

			var message = $"Playlist {playlistId} sync failed with {result.GetLeft.Count} errors";

			// A playlist that is not there will not appear later; anything else may pass
			throw result.GetLeft.Any(error => error is UnableToFindPlaylistError)
				? new JobFailedException(message)
				: new JobRetryException(message);
		}

		var response = result.GetRight;

		logger.LogInformation(
			"Playlist {Playlist} sync completed. {Items} items, {ResolvedItems} resolved to catalogue tracks, {UnresolvedItems} not resolved, {CreatedAlbums} albums created",
			response.Playlist,
			response.Items,
			response.ResolvedItems,
			response.UnresolvedItems,
			response.CreatedAlbums.Count);
	}
}
