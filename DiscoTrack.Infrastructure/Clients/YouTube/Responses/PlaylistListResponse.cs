using DiscoTrack.Infrastructure.Clients.YouTube.Models;

namespace DiscoTrack.Infrastructure.Clients.YouTube.Responses;

internal sealed class PlaylistListResponse
{
	public IReadOnlyList<Playlist> Items { get; init; } = [];
}
