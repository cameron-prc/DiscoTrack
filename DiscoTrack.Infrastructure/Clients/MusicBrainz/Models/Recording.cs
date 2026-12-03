namespace DiscoTrack.Infrastructure.Clients.MusicBrainz.Models;

public sealed record Recording
{
	public required string Id { get; init; }
	public string? Title { get; init; }

	/// <summary>Only present in search results: 0 to 100.</summary>
	public int? Score { get; init; }
	public int? Length { get; init; }
	public IReadOnlyList<ArtistCredit>? ArtistCredit { get; init; }
	public IReadOnlyList<Release>? Releases { get; init; }
	public IReadOnlyList<string>? Isrcs { get; init; }
}
