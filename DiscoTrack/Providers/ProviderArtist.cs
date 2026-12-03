using DiscoTrack.ExternalIds;

namespace DiscoTrack.Providers;

/// <summary>
/// An artist as a provider names it on a track. The id is absent when the provider only gives a name that may not be the artist's,
/// such as whoever uploaded a video.
/// </summary>
public record ProviderArtist(ExternalId? Id, string Name);
