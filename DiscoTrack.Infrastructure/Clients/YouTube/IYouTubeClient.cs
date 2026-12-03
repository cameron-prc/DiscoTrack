using DiscoTrack.Infrastructure.Clients.YouTube.Models;

namespace DiscoTrack.Infrastructure.Clients.YouTube;

public interface IYouTubeClient
{
	/// <summary>Null when YouTube has no such playlist, or it is private to someone else.</summary>
	Task<Playlist?> GetPlaylist(string playlistId, CancellationToken ct);
	Task<PlaylistItemPage> GetPlaylistItems(string playlistId, int limit, string? pageToken, CancellationToken ct);
}
