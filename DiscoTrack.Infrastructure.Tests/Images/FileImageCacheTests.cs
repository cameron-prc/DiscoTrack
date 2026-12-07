using DiscoTrack.Images;
using DiscoTrack.Infrastructure.Images;

namespace DiscoTrack.Infrastructure.Tests.Images;

public sealed class FileImageCacheTests : IDisposable
{
	private static readonly byte[] Picture = [0xFF, 0xD8, 0xFF, 0xE0];

	private readonly string _folder = Path.Combine(Path.GetTempPath(), $"discotrack-images-{Guid.NewGuid():N}");
	private readonly FileImageCache _cache;
	private readonly ImageKey _album = new(ImageSubject.Album, Guid.NewGuid());

	public FileImageCacheTests()
	{
		_cache = new FileImageCache(new ImageSettings { Path = _folder });
	}

	public void Dispose()
	{
		if (Directory.Exists(_folder))
		{
			Directory.Delete(_folder, recursive: true);
		}
	}

	[Fact]
	public async Task A_picture_never_saved_is_not_held()
	{
		Assert.Null(await _cache.Get(_album, CancellationToken.None));
	}

	[Theory]
	[InlineData("image/jpeg")]
	[InlineData("image/png")]
	[InlineData("image/webp")]
	[InlineData("image/gif")]
	public async Task Save_round_trips_a_picture_with_its_type_and_when_it_was_saved(string contentType)
	{
		var before = DateTimeOffset.UtcNow.AddSeconds(-5);

		await _cache.Save(_album, new Image(Picture, contentType), CancellationToken.None);

		var cached = await _cache.Get(_album, CancellationToken.None);
		Assert.NotNull(cached?.Image);
		Assert.Equal(Picture, cached.Image.Content);
		Assert.Equal(contentType, cached.Image.ContentType);
		Assert.InRange(cached.CheckedAt, before, DateTimeOffset.UtcNow.AddSeconds(5));
	}

	[Fact]
	public async Task A_picture_of_a_type_not_known_is_kept_and_served_as_plain_bytes()
	{
		await _cache.Save(_album, new Image(Picture, "image/x-unknown"), CancellationToken.None);

		var cached = await _cache.Get(_album, CancellationToken.None);
		Assert.NotNull(cached?.Image);
		Assert.Equal(Picture, cached.Image.Content);
		Assert.Equal("application/octet-stream", cached.Image.ContentType);
	}

	[Fact]
	public async Task Saving_no_picture_records_that_there_was_none()
	{
		await _cache.Save(_album, null, CancellationToken.None);

		var cached = await _cache.Get(_album, CancellationToken.None);
		Assert.NotNull(cached);
		Assert.Null(cached.Image);
	}

	[Fact]
	public async Task Save_replaces_what_was_held_whatever_its_type()
	{
		byte[] newer = [0x89, 0x50, 0x4E, 0x47];
		await _cache.Save(_album, null, CancellationToken.None);
		await _cache.Save(_album, new Image(Picture, "image/jpeg"), CancellationToken.None);

		await _cache.Save(_album, new Image(newer, "image/png"), CancellationToken.None);

		var cached = await _cache.Get(_album, CancellationToken.None);
		Assert.Equal(newer, cached!.Image!.Content);
		Assert.Equal("image/png", cached.Image.ContentType);
		Assert.Single(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
	}

	[Fact]
	public async Task An_album_and_an_artist_with_the_same_id_are_kept_apart()
	{
		var artist = new ImageKey(ImageSubject.Artist, _album.Id);
		await _cache.Save(_album, new Image(Picture, "image/jpeg"), CancellationToken.None);

		Assert.Null(await _cache.Get(artist, CancellationToken.None));

		await _cache.Save(artist, null, CancellationToken.None);

		Assert.NotNull((await _cache.Get(_album, CancellationToken.None))!.Image);
		Assert.Null((await _cache.Get(artist, CancellationToken.None))!.Image);
	}
}
