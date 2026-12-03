using System.Text.RegularExpressions;
using DiscoTrack.ExternalIds;
using DiscoTrack.Infrastructure.Clients.YouTube;
using DiscoTrack.Playlists;
using DiscoTrack.Providers;

namespace DiscoTrack.Infrastructure.Playlists;

public partial class YouTubePlaylistSource(IYouTubeClient client) : IPlaylistSource
{
	// The most YouTube returns per page
	private const int ItemPageSize = 50;
	private const string Video = "youtube#video";

	// YouTube makes a channel named "Artist - Topic" for an artist's own recordings
	private const string TopicSuffix = " - Topic";

	// A link to the playlist or to a video playing from it: the id is the "list" value
	[GeneratedRegex(@"^https?://(?:www\.|m\.|music\.)?(?:youtube\.com|youtu\.be)/[^\s]*[?&]list=(?<id>[A-Za-z0-9_-]{13,})(?:[&#].*)?$")]
	private static partial Regex PlaylistLink();

	// The id alone. Playlist ids start with a few known letter pairs, which keeps other providers' ids out
	[GeneratedRegex(@"^(?<id>(?:PL|OL|UU|FL|LL|RD)[A-Za-z0-9_-]{11,})$")]
	private static partial Regex PlaylistId();

	public Provider PlaylistProvider
	{
		get { return Provider.YouTubePlaylist; }
	}

	public ExternalId? FindPlaylistId(string reference)
	{
		var text = reference.Trim();
		var match = PlaylistLink().Match(text);

		if (!match.Success)
		{
			match = PlaylistId().Match(text);
		}

		return match.Success ? new YouTubePlaylistId(match.Groups["id"].Value) : null;
	}

	// YouTube gives no dependable marker for a playlist's contents, so there is no snapshot id and the playlist is copied on every update
	public async Task<ProviderPlaylist?> GetPlaylist(ExternalId playlistId, CancellationToken ct)
	{
		var playlist = await client.GetPlaylist(Value(playlistId), ct);

		return playlist is null
			? null
			: new ProviderPlaylist(
				new YouTubePlaylistId(playlist.Id),
				playlist.Snippet?.Title ?? playlist.Id,
				string.IsNullOrEmpty(playlist.Snippet?.Description) ? null : playlist.Snippet.Description,
				playlist.Snippet?.ChannelTitle,
				null,
				playlist.ContentDetails?.ItemCount ?? 0);
	}

	public async Task<IReadOnlyList<PlaylistItem>> GetItems(ExternalId playlistId, CancellationToken ct)
	{
		var id = Value(playlistId);
		var videos = new List<Clients.YouTube.Models.PlaylistItemSnippet>();
		string? pageToken = null;

		do
		{
			var page = await client.GetPlaylistItems(id, ItemPageSize, pageToken, ct);

			// A deleted or private video is still listed, with no uploader
			videos.AddRange(page.Items
				.Select(item => item.Snippet)
				.OfType<Clients.YouTube.Models.PlaylistItemSnippet>()
				.Where(snippet => snippet.ResourceId is { Kind: Video, VideoId: not null } && snippet.VideoOwnerChannelId is not null));
			pageToken = page.NextPageToken;
		}
		while (pageToken is not null);

		return videos
			.Select((video, index) => new PlaylistItem(index + 1, video.PublishedAt, ToProviderTrack(video)))
			.ToList();
	}

	// A video's uploader is only known to be the artist when it is the artist's topic channel; otherwise it is carried by name alone
	private static ProviderTrack ToProviderTrack(Clients.YouTube.Models.PlaylistItemSnippet video)
	{
		var uploader = video.VideoOwnerChannelTitle ?? "";
		var artist = uploader.EndsWith(TopicSuffix, StringComparison.Ordinal)
			? new ProviderArtist(new YouTubeChannelId(video.VideoOwnerChannelId!), uploader[..^TopicSuffix.Length])
			: new ProviderArtist(null, uploader);

		return new ProviderTrack
		{
			Id = new YouTubeVideoId(video.ResourceId!.VideoId!),
			Title = video.Title ?? "",
			Artists = uploader.Length == 0 ? [] : [artist],
		};
	}

	private static string Value(ExternalId playlistId)
	{
		return playlistId is YouTubePlaylistId youTubePlaylistId
			? youTubePlaylistId.Value
			: throw new ArgumentException($"{playlistId.Provider} is not a YouTube playlist id", nameof(playlistId));
	}
}
