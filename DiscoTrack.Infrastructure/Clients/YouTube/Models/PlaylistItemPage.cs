namespace DiscoTrack.Infrastructure.Clients.YouTube.Models;

/// <summary>One page of a playlist's items. NextPageToken is absent on the last page.</summary>
public sealed record PlaylistItemPage
{
	public IReadOnlyList<PlaylistItem> Items { get; init; } = [];
	public string? NextPageToken { get; init; }
}
