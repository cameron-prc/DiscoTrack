using DiscoTrack.Infrastructure.Clients.YouTube;
using DiscoTrack.Infrastructure.Clients.YouTube.Responses;
using DiscoTrack.Infrastructure.Tokens;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace DiscoTrack.Infrastructure.Tests.Clients.YouTube;

public class YouTubeAccessTokensTests
{
	private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<IGoogleAccountsClient> _client = new();
	private readonly Mock<IProviderTokenStore> _store = new();

	private YouTubeAccessTokens Tokens()
	{
		return new YouTubeAccessTokens(_client.Object, _store.Object, new FakeTimeProvider(Now));
	}

	[Fact]
	public async Task GetAccessToken_returns_the_stored_token_while_it_is_still_valid()
	{
		_store.Setup(store => store.Get("YouTube", It.IsAny<CancellationToken>())).ReturnsAsync(new ProviderToken("access-1", "refresh-1", Now.AddMinutes(30)));

		Assert.Equal("access-1", await Tokens().GetAccessToken(CancellationToken.None));
		_client.Verify(client => client.RefreshToken(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task GetAccessToken_refreshes_a_token_about_to_expire_and_keeps_the_refresh_token_google_did_not_replace()
	{
		_store.Setup(store => store.Get("YouTube", It.IsAny<CancellationToken>())).ReturnsAsync(new ProviderToken("access-1", "refresh-1", Now.AddSeconds(30)));
		_client.Setup(client => client.RefreshToken("refresh-1", It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TokenResponse { AccessToken = "access-2", ExpiresIn = 3600 });

		Assert.Equal("access-2", await Tokens().GetAccessToken(CancellationToken.None));
		_store.Verify(store => store.Save("YouTube", new ProviderToken("access-2", "refresh-1", Now.AddHours(1)), It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task GetAccessToken_throws_when_youtube_is_not_connected()
	{
		_store.Setup(store => store.Get("YouTube", It.IsAny<CancellationToken>())).ReturnsAsync((ProviderToken?)null);

		await Assert.ThrowsAsync<YouTubeException>(() => Tokens().GetAccessToken(CancellationToken.None));
	}
}
