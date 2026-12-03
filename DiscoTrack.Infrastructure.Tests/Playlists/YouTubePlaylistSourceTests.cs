using DiscoTrack.ExternalIds;
using DiscoTrack.Infrastructure.Clients.YouTube;
using DiscoTrack.Infrastructure.Clients.YouTube.Models;
using DiscoTrack.Infrastructure.Playlists;
using DiscoTrack.Playlists;
using DiscoTrack.Providers;
using Moq;
using Playlist = DiscoTrack.Infrastructure.Clients.YouTube.Models.Playlist;
using PlaylistItem = DiscoTrack.Infrastructure.Clients.YouTube.Models.PlaylistItem;

namespace DiscoTrack.Infrastructure.Tests.Playlists;

public class YouTubePlaylistSourceTests
{
	private const string PlaylistId = "PLexampleRoadTrip0001";

	private static readonly DateTimeOffset AddedAt = new(2026, 7, 6, 7, 10, 5, TimeSpan.Zero);

	private readonly Mock<IYouTubeClient> _client = new();

	private YouTubePlaylistSource Source()
	{
		return new YouTubePlaylistSource(_client.Object);
	}

	[Fact]
	public void PlaylistProvider_is_the_youtube_playlist_provider()
	{
		Assert.Equal(Provider.YouTubePlaylist, Source().PlaylistProvider);
	}

	[Theory]
	[InlineData("https://www.youtube.com/playlist?list=PLexampleRoadTrip0001")]
	[InlineData("https://youtube.com/playlist?list=PLexampleRoadTrip0001&si=0123456789abcdef")]
	[InlineData("https://music.youtube.com/playlist?list=PLexampleRoadTrip0001")]
	[InlineData("https://m.youtube.com/playlist?list=PLexampleRoadTrip0001")]
	[InlineData("https://www.youtube.com/watch?v=vid00000001&list=PLexampleRoadTrip0001&index=3")]
	[InlineData("https://youtu.be/vid00000001?list=PLexampleRoadTrip0001")]
	[InlineData("PLexampleRoadTrip0001")]
	[InlineData("  PLexampleRoadTrip0001  ")]
	public void FindPlaylistId_reads_the_id_from_a_link_or_the_id_alone(string reference)
	{
		Assert.Equal(new YouTubePlaylistId(PlaylistId), Source().FindPlaylistId(reference));
	}

	[Theory]
	[InlineData("")]
	[InlineData("Road Trip")]
	[InlineData("https://www.youtube.com/watch?v=vid00000001")]
	[InlineData("https://example.com/playlist?list=PLexampleRoadTrip0001")]
	[InlineData("https://open.spotify.com/playlist/3cEYpjA9oz9GiPac4AsH4n")]
	[InlineData("3cEYpjA9oz9GiPac4AsH4n")]
	[InlineData("PLshort")]
	public void FindPlaylistId_finds_nothing_in_anything_else(string reference)
	{
		Assert.Null(Source().FindPlaylistId(reference));
	}

	[Fact]
	public async Task GetPlaylist_maps_what_describes_the_playlist_and_gives_no_snapshot_id()
	{
		_client.Setup(client => client.GetPlaylist(PlaylistId, It.IsAny<CancellationToken>())).ReturnsAsync(new Playlist
		{
			Id = PlaylistId,
			Snippet = new PlaylistSnippet { Title = "Road Trip", Description = "", ChannelTitle = "Example Listener" },
			ContentDetails = new PlaylistContentDetails { ItemCount = 42 },
		});

		var playlist = await Source().GetPlaylist(new YouTubePlaylistId(PlaylistId), CancellationToken.None);

		Assert.Equal(new ProviderPlaylist(new YouTubePlaylistId(PlaylistId), "Road Trip", null, "Example Listener", null, 42), playlist);
	}

	[Fact]
	public async Task GetPlaylist_returns_null_when_youtube_has_no_such_playlist_and_rejects_another_providers_id()
	{
		_client.Setup(client => client.GetPlaylist("PLexampleGone00000001", It.IsAny<CancellationToken>())).ReturnsAsync((Playlist?)null);

		Assert.Null(await Source().GetPlaylist(new YouTubePlaylistId("PLexampleGone00000001"), CancellationToken.None));
		await Assert.ThrowsAsync<ArgumentException>(() => Source().GetPlaylist(new SpotifyPlaylistId("3cEYpjA9oz9GiPac4AsH4n"), CancellationToken.None));
	}

	[Fact]
	public async Task GetItems_maps_a_video_with_its_uploader_as_an_artist_known_by_name_only()
	{
		SetupItemPage(null, null, Video("vid00000001", "Example Band - First Song (Official Video)", "Example Records", "UCexampleRecords0000000001"));

		var item = Assert.Single(await Source().GetItems(new YouTubePlaylistId(PlaylistId), CancellationToken.None));

		Assert.Equal((1, (DateTimeOffset?)AddedAt), (item.Position, item.AddedAt));
		Assert.Equal(new YouTubeVideoId("vid00000001"), item.Track.Id);
		Assert.Equal("Example Band - First Song (Official Video)", item.Track.Title);
		Assert.Equal(new ProviderArtist(null, "Example Records"), Assert.Single(item.Track.Artists));
		Assert.Null(item.Track.AlbumId);
		Assert.Null(item.Track.Isrc);
	}

	[Fact]
	public async Task GetItems_takes_a_topic_channel_as_the_artist_itself()
	{
		SetupItemPage(null, null, Video("vid00000001", "First Song", "Example Band - Topic", "UCexampleBandTopic00000001"));

		var item = Assert.Single(await Source().GetItems(new YouTubePlaylistId(PlaylistId), CancellationToken.None));

		Assert.Equal(new ProviderArtist(new YouTubeChannelId("UCexampleBandTopic00000001"), "Example Band"), Assert.Single(item.Track.Artists));
	}

	[Fact]
	public async Task GetItems_leaves_out_deleted_and_private_videos_and_anything_that_is_not_a_video_and_numbers_the_rest_without_gaps()
	{
		SetupItemPage(
			null,
			null,
			Video("vid00000001", "One", "Example Records", "UCexampleRecords0000000001"),
			Video("vid00000002", "Deleted video", null, null),
			new PlaylistItem { Snippet = null },
			new PlaylistItem { Snippet = new PlaylistItemSnippet { Title = "A channel", VideoOwnerChannelId = "UCx", ResourceId = new PlaylistItemResource { Kind = "youtube#channel" } } },
			Video("vid00000003", "Two", "Example Records", "UCexampleRecords0000000001"));

		var items = await Source().GetItems(new YouTubePlaylistId(PlaylistId), CancellationToken.None);

		Assert.Equal([(1, "One"), (2, "Two")], items.Select(item => (item.Position, item.Track.Title)));
	}

	[Fact]
	public async Task GetItems_reads_every_page()
	{
		SetupItemPage(null, "page-2", Video("vid00000001", "One", "Example Records", "UCexampleRecords0000000001"));
		SetupItemPage("page-2", null, Video("vid00000002", "Two", "Example Records", "UCexampleRecords0000000001"));

		var items = await Source().GetItems(new YouTubePlaylistId(PlaylistId), CancellationToken.None);

		Assert.Equal([(1, "One"), (2, "Two")], items.Select(item => (item.Position, item.Track.Title)));
		_client.Verify(client => client.GetPlaylistItems(PlaylistId, 50, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
	}

	[Fact]
	public async Task GetItems_rejects_an_id_that_is_not_a_youtube_playlist()
	{
		await Assert.ThrowsAsync<ArgumentException>(() => Source().GetItems(new YouTubeVideoId("vid00000001"), CancellationToken.None));
	}

	private void SetupItemPage(string? pageToken, string? next, params PlaylistItem[] items)
	{
		_client.Setup(client => client.GetPlaylistItems(PlaylistId, It.IsAny<int>(), pageToken, It.IsAny<CancellationToken>()))
			.ReturnsAsync(new PlaylistItemPage { Items = items, NextPageToken = next });
	}

	private static PlaylistItem Video(string id, string title, string? uploader, string? uploaderId)
	{
		return new PlaylistItem
		{
			Snippet = new PlaylistItemSnippet
			{
				Title = title,
				PublishedAt = AddedAt,
				VideoOwnerChannelTitle = uploader,
				VideoOwnerChannelId = uploaderId,
				ResourceId = new PlaylistItemResource { Kind = "youtube#video", VideoId = id },
			},
		};
	}
}
