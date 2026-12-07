using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.ExternalIds;
using DiscoTrack.Images;
using DiscoTrack.Images.GetImage;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Images;

public class GetImageServiceTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<ICatalogue> _catalogue = new();
	private readonly Mock<IImageSource> _source = new();
	private readonly Mock<IImageCache> _cache = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly ImageSettings _settings = new() { RecheckMissingAfter = TimeSpan.FromDays(1) };
	private readonly Image _cover = new([0xFF, 0xD8, 0xFF], "image/jpeg");
	private readonly Album _lateralus = new() { Title = "Lateralus", Year = 2001, ExternalIds = [new MusicBrainzReleaseGroupId("mb-lateralus"), new SubsonicId("sub-lateralus")] };
	private readonly Artist _tool = new() { Name = "Tool", ExternalIds = [new SubsonicId("sub-tool"), new SubsonicId("sub-tool-flattened"), new MusicBrainzArtistId("mb-tool")] };

	public GetImageServiceTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_source.Setup(source => source.Provider).Returns(Provider.Subsonic);
		_catalogue.Setup(catalogue => catalogue.GetAlbum(_lateralus.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_lateralus);
		_catalogue.Setup(catalogue => catalogue.GetArtist(_tool.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_tool);
	}

	private GetImageService Service()
	{
		return new GetImageService(_catalogue.Object, _source.Object, _cache.Object, _settings, _time.Object, NullLogger<GetImageService>.Instance);
	}

	private ImageKey AlbumKey
	{
		get { return new ImageKey(ImageSubject.Album, _lateralus.Id.Value); }
	}

	private ImageKey ArtistKey
	{
		get { return new ImageKey(ImageSubject.Artist, _tool.Id.Value); }
	}

	[Fact]
	public async Task Returns_a_cached_cover_without_reading_the_catalogue_or_the_source()
	{
		_cache.Setup(cache => cache.Get(AlbumKey, It.IsAny<CancellationToken>())).ReturnsAsync(new CachedImage(_cover, Now.AddDays(-90)));

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.Same(_cover, result.GetRight);
		_catalogue.VerifyNoOtherCalls();
		_source.Verify(source => source.GetAlbumImage(It.IsAny<ExternalId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fetches_a_cover_not_held_by_the_albums_library_id_and_keeps_it()
	{
		_source.Setup(source => source.GetAlbumImage(new SubsonicId("sub-lateralus"), It.IsAny<CancellationToken>())).ReturnsAsync(_cover);

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.Same(_cover, result.GetRight);
		_cache.Verify(cache => cache.Save(AlbumKey, _cover, It.IsAny<CancellationToken>()), Times.Once);
		_source.Verify(source => source.GetAlbumImage(It.IsAny<ExternalId>(), It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task Shows_an_artist_held_under_several_library_ids_by_the_first_that_has_a_picture()
	{
		_source.Setup(source => source.GetArtistImage(new SubsonicId("sub-tool"), It.IsAny<CancellationToken>())).ReturnsAsync((Image?)null);
		_source.Setup(source => source.GetArtistImage(new SubsonicId("sub-tool-flattened"), It.IsAny<CancellationToken>())).ReturnsAsync(_cover);

		var result = await Service().GetArtistImage(_tool.Id, CancellationToken.None);

		Assert.Same(_cover, result.GetRight);
		_cache.Verify(cache => cache.Save(ArtistKey, _cover, It.IsAny<CancellationToken>()), Times.Once);
		_source.Verify(source => source.GetArtistImage(new MusicBrainzArtistId("mb-tool"), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Records_that_there_is_no_picture_when_the_source_has_none()
	{
		_source.Setup(source => source.GetAlbumImage(It.IsAny<ExternalId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Image?)null);

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.IsType<UnableToFindImageError>(Assert.Single(result.GetLeft));
		_cache.Verify(cache => cache.Save(AlbumKey, null, It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task Records_that_there_is_no_picture_for_an_album_the_library_does_not_hold_without_asking_the_source()
	{
		_lateralus.ExternalIds = [new MusicBrainzReleaseGroupId("mb-lateralus")];

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.IsType<UnableToFindImageError>(Assert.Single(result.GetLeft));
		_cache.Verify(cache => cache.Save(AlbumKey, null, It.IsAny<CancellationToken>()), Times.Once);
		_source.Verify(source => source.GetAlbumImage(It.IsAny<ExternalId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Returns_no_picture_and_records_nothing_for_an_artist_that_is_not_in_the_catalogue()
	{
		var result = await Service().GetArtistImage(ArtistId.New(), CancellationToken.None);

		Assert.IsType<UnableToFindImageError>(Assert.Single(result.GetLeft));
		_cache.Verify(cache => cache.Save(It.IsAny<ImageKey>(), It.IsAny<Image?>(), It.IsAny<CancellationToken>()), Times.Never);
		_source.Verify(source => source.GetArtistImage(It.IsAny<ExternalId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Does_not_ask_again_for_a_picture_the_source_lately_did_not_have()
	{
		_cache.Setup(cache => cache.Get(AlbumKey, It.IsAny<CancellationToken>())).ReturnsAsync(new CachedImage(null, Now.AddDays(-1).AddSeconds(1)));

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.IsType<UnableToFindImageError>(Assert.Single(result.GetLeft));
		_catalogue.VerifyNoOtherCalls();
		_cache.Verify(cache => cache.Save(It.IsAny<ImageKey>(), It.IsAny<Image?>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Asks_again_once_a_missing_picture_was_last_looked_for_long_enough_ago()
	{
		_cache.Setup(cache => cache.Get(AlbumKey, It.IsAny<CancellationToken>())).ReturnsAsync(new CachedImage(null, Now.AddDays(-1)));
		_source.Setup(source => source.GetAlbumImage(new SubsonicId("sub-lateralus"), It.IsAny<CancellationToken>())).ReturnsAsync(_cover);

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.Same(_cover, result.GetRight);
		_cache.Verify(cache => cache.Save(AlbumKey, _cover, It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task Returns_an_error_and_records_nothing_when_the_source_cannot_be_read()
	{
		_source.Setup(source => source.GetAlbumImage(It.IsAny<ExternalId>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("connection refused"));

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.Equal(new UnableToReadImageSourceError("connection refused"), Assert.Single(result.GetLeft));
		_cache.Verify(cache => cache.Save(It.IsAny<ImageKey>(), It.IsAny<Image?>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Returns_an_error_when_the_catalogue_cannot_be_read()
	{
		_catalogue.Setup(catalogue => catalogue.GetAlbum(_lateralus.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database is locked"));

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.Equal(new UnableToReadCatalogueError("database is locked"), Assert.Single(result.GetLeft));
	}

	[Fact]
	public async Task Fetches_the_picture_when_the_cache_cannot_be_read_and_returns_it_when_it_cannot_be_kept()
	{
		_cache.Setup(cache => cache.Get(It.IsAny<ImageKey>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk error"));
		_cache.Setup(cache => cache.Save(It.IsAny<ImageKey>(), It.IsAny<Image?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk full"));
		_source.Setup(source => source.GetAlbumImage(new SubsonicId("sub-lateralus"), It.IsAny<CancellationToken>())).ReturnsAsync(_cover);

		var result = await Service().GetAlbumImage(_lateralus.Id, CancellationToken.None);

		Assert.Same(_cover, result.GetRight);
	}
}
