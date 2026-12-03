using System.Net.Http.Json;
using System.Text.Json;
using DiscoTrack.Infrastructure.Clients.YouTube.Models;
using DiscoTrack.Infrastructure.Clients.YouTube.Responses;

namespace DiscoTrack.Infrastructure.Clients.YouTube;

public class YouTubeClient(HttpClient http) : IYouTubeClient
{
	private const string Playlists = "playlists";
	private const string PlaylistItems = "playlistItems";

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	// YouTube answers with an empty list, not an error, for a playlist it will not show
	public async Task<Playlist?> GetPlaylist(string playlistId, CancellationToken ct)
	{
		var response = await Get<PlaylistListResponse>($"{Playlists}?part=snippet,contentDetails&id={Uri.EscapeDataString(playlistId)}", ct);

		return response.Items.FirstOrDefault();
	}

	public Task<PlaylistItemPage> GetPlaylistItems(string playlistId, int limit, string? pageToken, CancellationToken ct)
	{
		var page = pageToken is null ? "" : $"&pageToken={Uri.EscapeDataString(pageToken)}";

		return Get<PlaylistItemPage>($"{PlaylistItems}?part=snippet&maxResults={limit}&playlistId={Uri.EscapeDataString(playlistId)}{page}", ct);
	}

	private async Task<T> Get<T>(string path, CancellationToken ct)
	{
		using var response = await http.GetAsync(path, ct);

		if (!response.IsSuccessStatusCode)
		{
			throw new YouTubeException(await ReadError(response, ct) ?? $"YouTube returned status {(int)response.StatusCode} with no message.");
		}

		return await response.Content.ReadFromJsonAsync<T>(Json, ct)
			?? throw new YouTubeException("Empty response from YouTube.");
	}

	private static async Task<string?> ReadError(HttpResponseMessage response, CancellationToken ct)
	{
		try
		{
			return (await response.Content.ReadFromJsonAsync<ApiError>(Json, ct))?.Error?.Message;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
