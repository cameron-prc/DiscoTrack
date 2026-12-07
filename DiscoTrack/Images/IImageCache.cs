namespace DiscoTrack.Images;

/// <summary>Pictures already fetched, kept so the source is asked once.</summary>
public interface IImageCache
{
	/// <summary>What is held for the picture, or null when the source has not been asked.</summary>
	Task<CachedImage?> Get(ImageKey key, CancellationToken ct);

	/// <summary>Stores the picture in place of what was held. Null records that the source had none.</summary>
	Task Save(ImageKey key, Image? image, CancellationToken ct);
}
