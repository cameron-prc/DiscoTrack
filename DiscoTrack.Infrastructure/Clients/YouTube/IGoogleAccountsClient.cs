using DiscoTrack.Infrastructure.Clients.YouTube.Responses;

namespace DiscoTrack.Infrastructure.Clients.YouTube;

public interface IGoogleAccountsClient
{
	Task<TokenResponse> ExchangeCode(string code, CancellationToken ct);
	Task<TokenResponse> RefreshToken(string refreshToken, CancellationToken ct);
}
