using DiscoTrack.Infrastructure.Clients.MusicBrainz.Models;

namespace DiscoTrack.Infrastructure.Clients.MusicBrainz.Responses;

internal sealed class RecordingSearchResponse
{
	public IReadOnlyList<Recording> Recordings { get; init; } = [];
}
