using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.Common;

namespace DiscoTrack.Images.GetImage;

public interface IGetImageService
{
	Task<Either<IList<IGetImageError>, Image>> GetAlbumImage(AlbumId albumId, CancellationToken cancellationToken);
	Task<Either<IList<IGetImageError>, Image>> GetArtistImage(ArtistId artistId, CancellationToken cancellationToken);
}
