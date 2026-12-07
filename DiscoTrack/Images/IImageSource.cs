using DiscoTrack.ExternalIds;

namespace DiscoTrack.Images;

/// <summary>Where pictures of albums and artists come from.</summary>
public interface IImageSource
{
	/// <summary>The provider whose ids the source reads pictures by.</summary>
	Provider Provider { get; }

	/// <summary>The album's cover, or null when the source has none.</summary>
	Task<Image?> GetAlbumImage(ExternalId albumId, CancellationToken ct);

	/// <summary>The artist's picture, or null when the source has none.</summary>
	Task<Image?> GetArtistImage(ExternalId artistId, CancellationToken ct);
}
