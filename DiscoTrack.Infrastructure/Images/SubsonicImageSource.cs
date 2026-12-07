using DiscoTrack.ExternalIds;
using DiscoTrack.Images;
using DiscoTrack.Infrastructure.Clients.Subsonic;

namespace DiscoTrack.Infrastructure.Images;

public class SubsonicImageSource(ISubsonicClient client, ImageSettings settings) : IImageSource
{
	// Subsonic keeps album and artist pictures under the entity's id with a prefix saying which it is
	private const string AlbumPrefix = "al-";
	private const string ArtistPrefix = "ar-";

	public Provider Provider
	{
		get { return Provider.Subsonic; }
	}

	public Task<Image?> GetAlbumImage(ExternalId albumId, CancellationToken ct)
	{
		return Get(AlbumPrefix + albumId.Value, ct);
	}

	public Task<Image?> GetArtistImage(ExternalId artistId, CancellationToken ct)
	{
		return Get(ArtistPrefix + artistId.Value, ct);
	}

	private async Task<Image?> Get(string coverArtId, CancellationToken ct)
	{
		var coverArt = await client.GetCoverArt(coverArtId, settings.Size, ct);

		return coverArt is null ? null : new Image(coverArt.Content, coverArt.ContentType);
	}
}
