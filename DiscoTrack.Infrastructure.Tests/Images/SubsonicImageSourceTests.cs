using DiscoTrack.ExternalIds;
using DiscoTrack.Images;
using DiscoTrack.Infrastructure.Clients.Subsonic;
using DiscoTrack.Infrastructure.Clients.Subsonic.Models;
using DiscoTrack.Infrastructure.Images;
using Moq;

namespace DiscoTrack.Infrastructure.Tests.Images;

public class SubsonicImageSourceTests
{
	private static readonly byte[] Picture = [0xFF, 0xD8, 0xFF];

	private readonly Mock<ISubsonicClient> _client = new();
	private readonly ImageSettings _settings = new() { Size = 300 };

	private SubsonicImageSource Source()
	{
		return new SubsonicImageSource(_client.Object, _settings);
	}

	[Fact]
	public void Reads_pictures_by_subsonic_ids()
	{
		Assert.Equal(Provider.Subsonic, Source().Provider);
	}

	[Fact]
	public async Task GetAlbumImage_asks_for_the_albums_cover_at_the_configured_size()
	{
		using var cts = new CancellationTokenSource();
		_client.Setup(client => client.GetCoverArt("al-2Yk8cVdTZbyZNQJ2w8JkZm", 300, cts.Token)).ReturnsAsync(new CoverArt(Picture, "image/jpeg"));

		var image = await Source().GetAlbumImage(new SubsonicId("2Yk8cVdTZbyZNQJ2w8JkZm"), cts.Token);

		Assert.NotNull(image);
		Assert.Equal((Picture, "image/jpeg"), (image.Content, image.ContentType));
	}

	[Fact]
	public async Task GetArtistImage_asks_for_the_artists_picture_at_the_configured_size()
	{
		using var cts = new CancellationTokenSource();
		_client.Setup(client => client.GetCoverArt("ar-3BCOoHVnn287SKIxXFdoZy", 300, cts.Token)).ReturnsAsync(new CoverArt(Picture, "image/png"));

		var image = await Source().GetArtistImage(new SubsonicId("3BCOoHVnn287SKIxXFdoZy"), cts.Token);

		Assert.NotNull(image);
		Assert.Equal((Picture, "image/png"), (image.Content, image.ContentType));
	}

	[Fact]
	public async Task Returns_null_when_subsonic_has_no_picture()
	{
		_client.Setup(client => client.GetCoverArt(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync((CoverArt?)null);

		Assert.Null(await Source().GetAlbumImage(new SubsonicId("1"), CancellationToken.None));
		Assert.Null(await Source().GetArtistImage(new SubsonicId("1"), CancellationToken.None));
	}
}
