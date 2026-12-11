using DiscoTrack.Albums;
using DiscoTrack.Catalogue;
using DiscoTrack.Discography.SyncAlbumWithDiscography;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncAlbumWithDiscographyJobHandler(ISyncAlbumWithDiscographyService syncAlbumWithDiscography, ILogger<SyncAlbumWithDiscographyJobHandler> logger) : IJobHandler<SyncAlbumWithDiscographyRequest>
{
	public async Task Handle(SyncAlbumWithDiscographyRequest request, CancellationToken cancellationToken)
	{
		var albumId = request.AlbumId;

		var result = await syncAlbumWithDiscography.Run(albumId, cancellationToken);

		if (result.IsLeft)
		{
			var errors = result.GetLeft.Select(Describe).ToList();

			foreach (var error in errors)
			{
				logger.LogError("Discography sync for album {AlbumId} failed: {Error}", albumId, error);
			}

			var message = $"Discography sync for album {albumId} failed with {errors.Count} errors";

			// An album that is not there or has no match will not gain one by waiting; anything else may pass
			throw result.GetLeft.Any(error => error is UnableToFindAlbumError or UnableToFindDiscographyAlbumError)
				? new JobFailedException(message, errors)
				: new JobRetryException(message, errors);
		}

		var response = result.GetRight;

		logger.LogInformation(
			"Discography sync completed for {Album}. {CreatedArtists} artists created, {UpdatedArtists} artists updated, {LinkedArtists} artists linked, {UnlinkedArtists} unlinked",
			response.Album,
			response.CreatedArtists.Count,
			response.UpdatedArtists.Count,
			response.LinkedArtists.Count,
			response.UnlinkedArtists.Count);

		if (response.Tracks is not null)
		{
			logger.LogInformation("{Album} now has {TrackCount} tracks", response.Album, response.Tracks.Count);
		}

		if (response.AbsorbedAlbum is not null)
		{
			logger.LogInformation("{AbsorbedAlbum} held the same discography album and was merged into {Album}", response.AbsorbedAlbum, response.Album);
		}
	}

	private static string Describe(ISyncAlbumWithDiscographyError error)
	{
		return error switch
		{
			UnableToConnectToCatalogueError connectToCatalogue => $"The catalogue could not be read: {connectToCatalogue.Message}",
			UnableToFindAlbumError => "The album is not in the catalogue",
			UnableToConnectToDiscographyError connectToDiscography => $"The discography could not be read: {connectToDiscography.Message}",
			UnableToFindDiscographyAlbumError => "The discography has no matching album",
			UnableToSaveArtistError saveArtist => $"An artist could not be saved: {saveArtist.Message}",
			UnableToSaveAlbumError saveAlbum => $"The album could not be saved: {saveAlbum.Message}",
			CatalogueConflictError conflict => conflict.Message,
			_ => error.ToString() ?? error.GetType().Name,
		};
	}
}

/// <summary>A sync of one album with the discography.</summary>
[Job(JobType.SyncAlbumWithDiscography)]
public record SyncAlbumWithDiscographyRequest(AlbumId AlbumId);
