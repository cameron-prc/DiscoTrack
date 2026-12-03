namespace DiscoTrack.Infrastructure.Clients.YouTube.Responses;

public sealed record TokenResponse
{
	public required string AccessToken { get; init; }

	/// <summary>Google only sends this the first time the user consents, or when consent is asked for again.</summary>
	public string? RefreshToken { get; init; }
	public int ExpiresIn { get; init; }
	public string? Scope { get; init; }
}
