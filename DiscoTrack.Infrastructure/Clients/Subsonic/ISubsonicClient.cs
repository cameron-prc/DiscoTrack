using DiscoTrack.Infrastructure.Clients.Subsonic.Models;

namespace DiscoTrack.Infrastructure.Clients.Subsonic;

public interface ISubsonicClient
{
	Task<IReadOnlyList<AlbumID3>> GetAlbumList2(AlbumListType type, int size, int offset, CancellationToken ct);
	Task<IReadOnlyList<IndexID3>> GetArtists(CancellationToken ct);
	/// <summary>The picture held under the id, scaled to the size, or null when there is none.</summary>
	Task<CoverArt?> GetCoverArt(string id, int size, CancellationToken ct);

	Task<IReadOnlyList<Child>> Search3(string query, int songCount, int songOffset, CancellationToken ct);
}
