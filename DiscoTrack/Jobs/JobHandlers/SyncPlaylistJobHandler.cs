using DiscoTrack.Playlists;
using DiscoTrack.Playlists.ImportPlaylist;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncPlaylistJobHandler(IImportPlaylistService importPlaylist, ILogger<SyncPlaylistJobHandler> logger) : IJobHandler<SyncPlaylistRequest>
{
	public async Task Handle(SyncPlaylistRequest request, CancellationToken cancellationToken)
	{
		var playlistId = request.PlaylistId;

		var result = await importPlaylist.Run(playlistId, onlyWhenChanged: false, cancellationToken);

		if (result.IsLeft)
		{
			var errors = result.GetLeft.Select(error => error.ToString() ?? error.GetType().Name).ToList();

			foreach (var error in errors)
			{
				logger.LogError("Playlist {PlaylistId} sync failed: {Error}", playlistId, error);
			}

			var message = $"Playlist {playlistId} sync failed with {errors.Count} errors";

			// A playlist that is not there will not appear later; anything else may pass
			throw result.GetLeft.Any(error => error is UnableToFindPlaylistError)
				? new JobFailedException(message, errors)
				: new JobRetryException(message, errors);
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

/// <summary>A copy of one playlist from its provider.</summary>
[Job(JobType.SyncPlaylist)]
public record SyncPlaylistRequest(PlaylistId PlaylistId);
