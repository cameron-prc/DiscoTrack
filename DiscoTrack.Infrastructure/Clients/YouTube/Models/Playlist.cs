namespace DiscoTrack.Infrastructure.Clients.YouTube.Models;

public sealed record Playlist
{
	public required string Id { get; init; }
	public PlaylistSnippet? Snippet { get; init; }
	public PlaylistContentDetails? ContentDetails { get; init; }
}

public sealed record PlaylistSnippet
{
	public string? Title { get; init; }
	public string? Description { get; init; }

	/// <summary>The channel that owns the playlist.</summary>
	public string? ChannelTitle { get; init; }
}

public sealed record PlaylistContentDetails
{
	public int ItemCount { get; init; }
}
