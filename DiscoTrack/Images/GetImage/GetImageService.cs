using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.Common;
using DiscoTrack.ExternalIds;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Images.GetImage;

public class GetImageService(
	ICatalogue catalogue,
	IImageSource source,
	IImageCache cache,
	ImageSettings settings,
	TimeProvider timeProvider,
	ILogger<GetImageService> logger) : IGetImageService
{
	/// <summary>The album's cover, from the cache when it is held and otherwise fetched from the source and kept.</summary>
	public Task<Either<IList<IGetImageError>, Image>> GetAlbumImage(AlbumId albumId, CancellationToken cancellationToken)
	{
		return Get(
			new ImageKey(ImageSubject.Album, albumId.Value),
			async () => (await catalogue.GetAlbum(albumId, cancellationToken))?.ExternalIds,
			externalId => source.GetAlbumImage(externalId, cancellationToken),
			cancellationToken);
	}

	/// <summary>The artist's picture, from the cache when it is held and otherwise fetched from the source and kept.</summary>
	public Task<Either<IList<IGetImageError>, Image>> GetArtistImage(ArtistId artistId, CancellationToken cancellationToken)
	{
		return Get(
			new ImageKey(ImageSubject.Artist, artistId.Value),
			async () => (await catalogue.GetArtist(artistId, cancellationToken))?.ExternalIds,
			externalId => source.GetArtistImage(externalId, cancellationToken),
			cancellationToken);
	}

	private async Task<Either<IList<IGetImageError>, Image>> Get(
		ImageKey key,
		Func<Task<IReadOnlyList<ExternalId>?>> getExternalIds,
		Func<ExternalId, Task<Image?>> getImage,
		CancellationToken cancellationToken)
	{
		IReadOnlyList<ExternalId>? externalIds;
		Image? image = null;

		var cached = await ReadCache(key, cancellationToken);

		if (cached?.Image is not null)
		{
			return cached.Image;
		}

		// The source is not asked again for a picture it lately did not have
		if (cached is not null && cached.CheckedAt + settings.RecheckMissingAfter > timeProvider.GetUtcNow())
		{
			return new List<IGetImageError> { new UnableToFindImageError() };
		}

		try
		{
			externalIds = await getExternalIds();
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			return new List<IGetImageError> { new UnableToReadCatalogueError(exception.Message) };
		}

		// Nothing is recorded for an album or artist the catalogue does not hold: there is nothing to look for again
		if (externalIds is null)
		{
			return new List<IGetImageError> { new UnableToFindImageError() };
		}

		// An artist the library holds under several ids is shown by the first one that has a picture
		var sourceIds = externalIds
			.Where(externalId => externalId.Provider == source.Provider)
			.ToList();

		try
		{
			foreach (var sourceId in sourceIds)
			{
				image = await getImage(sourceId);

				if (image is not null)
				{
					break;
				}
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			return new List<IGetImageError> { new UnableToReadImageSourceError(exception.Message) };
		}

		await SaveToCache(key, image, cancellationToken);

		return image is null
			? new List<IGetImageError> { new UnableToFindImageError() }
			: image;
	}

	// The cache only saves asking the source: when it cannot be read the picture is fetched as if it were not held
	private async Task<CachedImage?> ReadCache(ImageKey key, CancellationToken cancellationToken)
	{
		try
		{
			return await cache.Get(key, cancellationToken);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning(exception, "Failed to read the {Subject} picture {Id} from the cache", key.Subject, key.Id);

			return null;
		}
	}

	private async Task SaveToCache(ImageKey key, Image? image, CancellationToken cancellationToken)
	{
		try
		{
			await cache.Save(key, image, cancellationToken);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning(exception, "Failed to keep the {Subject} picture {Id} in the cache", key.Subject, key.Id);
		}
	}
}
