using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.Common;
using DiscoTrack.Images;
using DiscoTrack.Images.GetImage;

namespace DiscoTrack.Web;

public static class ImageEndpoints
{
	// A browser keeps a picture for a day before asking for it again
	private const string CacheControl = "private, max-age=86400";

	/// <summary>Serves album covers at /images/albums/{id} and artist pictures at /images/artists/{id}. 404 when there is none.</summary>
	public static IEndpointRouteBuilder MapImages(this IEndpointRouteBuilder endpoints)
	{
		endpoints.MapGet("/images/albums/{id:guid}", async (Guid id, IGetImageService images, HttpContext http, CancellationToken ct) =>
			ToResult(await images.GetAlbumImage(new AlbumId(id), ct), http));

		endpoints.MapGet("/images/artists/{id:guid}", async (Guid id, IGetImageService images, HttpContext http, CancellationToken ct) =>
			ToResult(await images.GetArtistImage(new ArtistId(id), ct), http));

		return endpoints;
	}

	private static IResult ToResult(Either<IList<IGetImageError>, Image> result, HttpContext http)
	{
		if (result.IsLeft)
		{
			return result.GetLeft.Any(error => error is UnableToFindImageError)
				? Results.NotFound()
				: Results.StatusCode(StatusCodes.Status502BadGateway);
		}

		http.Response.Headers.CacheControl = CacheControl;

		return Results.File(result.GetRight.Content, result.GetRight.ContentType);
	}
}
