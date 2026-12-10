using DiscoTrack.Artists;
using DiscoTrack.Albums;
using DiscoTrack.Library;
using DiscoTrack.Library.SyncLibrary;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncLibraryJobHandler(SyncLibrary syncLibrary, ILogger<SyncLibraryJobHandler> logger) : IJobHandler
{
	public async Task Execute(Job job, CancellationToken cancellationToken)
	{
		var result = await syncLibrary.Run(cancellationToken);

		if (result.IsLeft)
		{
			var errors = result.GetLeft.Select(Describe).ToList();

			foreach (var error in errors)
			{
				logger.LogError("Library sync failed: {Error}", error);
			}

			throw new JobRetryException($"Library sync failed with {errors.Count} errors", errors);
		}

		var response = result.GetRight;

		logger.LogInformation(
			"Library sync completed. {ArtistCount} artists, {AlbumCount} albums and {TrackCount} tracks imported",
			response.Artists.Count,
			response.Albums.Count,
			response.Tracks.Count);

		if (response.Failures.Any())
		{
			logger.LogWarning(
				"Import failed for {FailedArtistCount} artists and {FailedAlbumCount} albums",
				response.Failures.Count(failure => failure.Entity is Artist),
				response.Failures.Count(failure => failure.Entity is Album or LibraryAlbum));
		}
	}

	private static string Describe(ISyncLibraryError error)
	{
		return error switch
		{
			FailedToReadCatalogueError readCatalogue => $"Artists and albums could not be read from the catalogue: {readCatalogue.Message}",
			FailedToReadLibraryError readLibrary => $"Albums could not be read from the library: {readLibrary.Message}",
			_ => error.ToString() ?? error.GetType().Name,
		};
	}
}
