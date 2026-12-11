using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.Discography.SyncArtistWithDiscography;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncArtistWithDiscographyJobHandler(ISyncArtistWithDiscographyService syncArtistWithDiscography, ILogger<SyncArtistWithDiscographyJobHandler> logger) : IJobHandler<SyncArtistWithDiscographyRequest>
{
	public async Task Handle(SyncArtistWithDiscographyRequest request, CancellationToken cancellationToken)
	{
		var artistId = request.ArtistId;

		var result = await syncArtistWithDiscography.Run(artistId, cancellationToken);

		if (result.IsLeft)
		{
			var errors = result.GetLeft.Select(Describe).ToList();

			foreach (var error in errors)
			{
				logger.LogError("Discography sync for artist {ArtistId} failed: {Error}", artistId, error);
			}

			var message = $"Discography sync for artist {artistId} failed with {errors.Count} errors";

			// An artist that is not there, has no match or cannot be synced will not change by waiting; anything else may pass
			throw result.GetLeft.Any(error => error is UnableToFindArtistError or UnableToFindDiscographyArtistError or UnableToSyncVariousArtistsError)
				? new JobFailedException(message, errors)
				: new JobRetryException(message, errors);
		}

		var response = result.GetRight;

		logger.LogInformation(
			"Discography sync completed for {Artist}. {SyncedAlbums} albums synced, {UnsyncedAlbums} albums not synced, {CreatedAlbums} albums created, {CreatedArtists} artists created, {SkippedAlbums} discography albums skipped",
			response.Artist,
			response.SyncedAlbums.Count,
			response.UnsyncedAlbums.Count,
			response.CreatedAlbums.Count,
			response.CreatedArtists.Count,
			response.SkippedAlbums.Count);

		if (response.AbsorbedArtist is not null)
		{
			logger.LogInformation("{AbsorbedArtist} held the same discography artist and was merged into {Artist}", response.AbsorbedArtist, response.Artist);
		}
	}

	private static string Describe(ISyncArtistWithDiscographyError error)
	{
		return error switch
		{
			UnableToConnectToCatalogueError connectToCatalogue => $"The catalogue could not be read: {connectToCatalogue.Message}",
			UnableToFindArtistError => "The artist is not in the catalogue",
			UnableToConnectToDiscographyError connectToDiscography => $"The discography could not be read: {connectToDiscography.Message}",
			UnableToFindDiscographyArtistError => "The discography has no matching artist",
			UnableToSyncVariousArtistsError => "The artist is the discography's various artists",
			UnableToSaveArtistError saveArtist => $"An artist could not be saved: {saveArtist.Message}",
			UnableToSaveAlbumError saveAlbum => $"An album could not be saved: {saveAlbum.Message}",
			CatalogueConflictError conflict => conflict.Message,
			_ => error.ToString() ?? error.GetType().Name,
		};
	}
}

/// <summary>A sync of one artist with the discography.</summary>
[Job(JobType.SyncArtistWithDiscography)]
public record SyncArtistWithDiscographyRequest(ArtistId ArtistId);
