namespace DiscoTrack.Infrastructure.Clients.YouTube;

public interface IYouTubeAccessTokens
{
	/// <summary>Returns an access token that is still valid, refreshing the stored one when it is about to expire.</summary>
	Task<string> GetAccessToken(CancellationToken ct);
}
