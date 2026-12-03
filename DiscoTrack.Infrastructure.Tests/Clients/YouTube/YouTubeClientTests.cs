using System.Net;
using System.Web;
using DiscoTrack.Infrastructure.Clients.YouTube;

namespace DiscoTrack.Infrastructure.Tests.Clients.YouTube;

public class YouTubeClientTests
{
	private readonly StubHttpHandler _http = new();

	private YouTubeClient Client()
	{
		return new(new HttpClient(_http) { BaseAddress = new Uri("https://api.test/youtube/v3/") });
	}

	[Fact]
	public async Task GetPlaylist_asks_for_the_playlist_by_id_and_returns_it_as_deserialised()
	{
		_http.WhenPathContains("/playlists", Fixtures.Read("youtube/playlist.json"));

		var playlist = await Client().GetPlaylist("PLexampleRoadTrip0001", CancellationToken.None);

		var request = _http.Requests.Single().RequestUri!;
		var query = HttpUtility.ParseQueryString(request.Query);
		Assert.Equal("/youtube/v3/playlists", request.AbsolutePath);
		Assert.Equal(("snippet,contentDetails", "PLexampleRoadTrip0001"), (query["part"], query["id"]));
		Assert.NotNull(playlist);
		Assert.Equal(("PLexampleRoadTrip0001", "Road Trip", "For the drive north", "Example Listener"), (playlist.Id, playlist.Snippet!.Title, playlist.Snippet.Description, playlist.Snippet.ChannelTitle));
		Assert.Equal(3, playlist.ContentDetails!.ItemCount);
	}

	[Fact]
	public async Task GetPlaylist_returns_null_when_youtube_lists_no_such_playlist()
	{
		_http.WhenPathContains("/playlists", """{ "kind": "youtube#playlistListResponse", "items": [] }""");

		Assert.Null(await Client().GetPlaylist("PLexampleGone00000001", CancellationToken.None));
	}

	[Fact]
	public async Task GetPlaylistItems_asks_for_a_page_and_returns_it_as_deserialised()
	{
		_http.WhenPathContains("/playlistItems", Fixtures.Read("youtube/playlist-items.json"));

		var page = await Client().GetPlaylistItems("PLexampleRoadTrip0001", 50, "page-1", CancellationToken.None);

		var request = _http.Requests.Single().RequestUri!;
		var query = HttpUtility.ParseQueryString(request.Query);
		Assert.Equal("/youtube/v3/playlistItems", request.AbsolutePath);
		Assert.Equal(("snippet", "50", "PLexampleRoadTrip0001", "page-1"), (query["part"], query["maxResults"], query["playlistId"], query["pageToken"]));
		Assert.Equal("page-2", page.NextPageToken);
		Assert.Equal(2, page.Items.Count);
		var video = page.Items[0].Snippet!;
		Assert.Equal("Example Band - First Song (Official Video)", video.Title);
		Assert.Equal(new DateTimeOffset(2026, 7, 6, 7, 10, 5, TimeSpan.Zero), video.PublishedAt);
		Assert.Equal(("Example Records", "UCexampleRecords0000000001"), (video.VideoOwnerChannelTitle, video.VideoOwnerChannelId));
		Assert.Equal(("youtube#video", "vid00000001"), (video.ResourceId!.Kind, video.ResourceId.VideoId));
		Assert.Null(page.Items[1].Snippet!.VideoOwnerChannelId);
	}

	[Fact]
	public async Task GetPlaylistItems_sends_no_page_token_for_the_first_page()
	{
		_http.WhenPathContains("/playlistItems", """{ "items": [] }""");

		var page = await Client().GetPlaylistItems("PLexampleRoadTrip0001", 50, null, CancellationToken.None);

		Assert.Null(HttpUtility.ParseQueryString(_http.Requests.Single().RequestUri!.Query)["pageToken"]);
		Assert.Null(page.NextPageToken);
	}

	[Fact]
	public async Task Any_call_throws_with_youtubes_message_when_the_status_is_not_successful()
	{
		_http.WhenPathContains("/playlistItems", """{ "error": { "code": 403, "message": "The request cannot be completed because you have exceeded your quota." } }""", HttpStatusCode.Forbidden);

		var ex = await Assert.ThrowsAsync<YouTubeException>(() => Client().GetPlaylistItems("PLexampleRoadTrip0001", 50, null, CancellationToken.None));

		Assert.Equal("The request cannot be completed because you have exceeded your quota.", ex.Message);
	}

	[Fact]
	public async Task Any_call_throws_with_the_status_when_the_error_body_is_not_json()
	{
		_http.WhenPathContains("/playlists", "<html>Bad Gateway</html>", HttpStatusCode.BadGateway);

		var ex = await Assert.ThrowsAsync<YouTubeException>(() => Client().GetPlaylist("PLexampleRoadTrip0001", CancellationToken.None));

		Assert.Equal("YouTube returned status 502 with no message.", ex.Message);
	}
}
