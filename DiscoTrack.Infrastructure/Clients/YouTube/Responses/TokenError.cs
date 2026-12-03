namespace DiscoTrack.Infrastructure.Clients.YouTube.Responses;

internal sealed class TokenError
{
	public string? Error { get; init; }
	public string? ErrorDescription { get; init; }
}
