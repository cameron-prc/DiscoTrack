using DiscoTrack.ExternalIds;

namespace DiscoTrack.Discography;

/// <summary>A recording found by searching. Score is the discography's confidence from 0 to 100.</summary>
public record DiscographyRecordingMatch(
	ExternalId RecordingId,
	string Title,
	IReadOnlyList<string> ArtistNames,
	int Score,
	IReadOnlyList<DiscographyRelease> Releases);
