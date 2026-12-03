namespace DiscoTrack.Infrastructure.Clients.YouTube.Models;

public sealed record PlaylistItem
{
	public PlaylistItemSnippet? Snippet { get; init; }
}

public sealed record PlaylistItemSnippet
{
	public string? Title { get; init; }

	/// <summary>When the item was added to the playlist.</summary>
	public DateTimeOffset? PublishedAt { get; init; }

	/// <summary>Who uploaded the video. Absent for a video that has been deleted or made private.</summary>
	public string? VideoOwnerChannelTitle { get; init; }
	public string? VideoOwnerChannelId { get; init; }
	public PlaylistItemResource? ResourceId { get; init; }
}

public sealed record PlaylistItemResource
{
	public string? Kind { get; init; }
	public string? VideoId { get; init; }
}
