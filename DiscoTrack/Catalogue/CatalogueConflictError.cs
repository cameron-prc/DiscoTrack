using DiscoTrack.Discography.SyncAlbumWithDiscography;
using DiscoTrack.Discography.SyncArtistWithDiscography;

namespace DiscoTrack.Catalogue;

/// <summary>
/// The catalogue refused a save because something else changed or removed what was being saved after it was read.
/// The message says what and why. Doing the work again is safe, so a job that ends this way is tried again.
/// </summary>
public record CatalogueConflictError(string Message) : ISyncAlbumWithDiscographyError, ISyncArtistWithDiscographyError
{
	public sealed override string ToString()
	{
		return Message;
	}
}
