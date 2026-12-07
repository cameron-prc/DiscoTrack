namespace DiscoTrack.Images;

/// <summary>What the cache holds for a picture. No image means the source was asked and had none.</summary>
public record CachedImage(Image? Image, DateTimeOffset CheckedAt);
