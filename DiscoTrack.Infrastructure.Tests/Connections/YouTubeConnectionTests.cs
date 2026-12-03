using System.Web;
using DiscoTrack.Connections;
using DiscoTrack.Infrastructure.Clients.Spotify;
using DiscoTrack.Infrastructure.Clients.YouTube;
using DiscoTrack.Infrastructure.Clients.YouTube.Responses;
using DiscoTrack.Infrastructure.Connections;
using DiscoTrack.Infrastructure.Tokens;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace DiscoTrack.Infrastructure.Tests.Connections;

public class YouTubeConnectionTests
{
	private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<IGoogleAccountsClient> _client = new();
	private readonly Mock<IProviderTokenStore> _store = new();
	private readonly Mock<IPendingAuthorisations> _pending = new();
	private readonly FakeTimeProvider _time = new(Now);
	private readonly YouTubeOptions _options = new()
	{
		ClientId = "client-id",
		ClientSecret = "client-secret",
		RedirectUri = "https://disco.example/oauth/youtube/callback",
	};

	public YouTubeConnectionTests()
	{
		_pending.Setup(pending => pending.Start()).Returns("state-1");
		_pending.Setup(pending => pending.Complete("state-1")).Returns(true);
		_client.Setup(client => client.ExchangeCode("the-code", It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TokenResponse { AccessToken = "access-1", RefreshToken = "refresh-1", ExpiresIn = 3600 });
	}

	private YouTubeConnection Connection()
	{
		return new YouTubeConnection(_client.Object, _store.Object, _pending.Object, Options.Create(_options), _time, NullLogger<YouTubeConnection>.Instance);
	}

	[Fact]
	public void Name_is_the_provider_the_callback_address_carries()
	{
		Assert.Equal("YouTube", Connection().Name);
	}

	[Theory]
	[InlineData("", "client-secret", "https://disco.example/callback", false)]
	[InlineData("client-id", "", "https://disco.example/callback", false)]
	[InlineData("client-id", "client-secret", "", false)]
	[InlineData("client-id", "client-secret", "https://disco.example/callback", true)]
	public void IsConfigured_is_true_once_the_client_and_redirect_address_are_all_set(string clientId, string clientSecret, string redirectUri, bool configured)
	{
		_options.ClientId = clientId;
		_options.ClientSecret = clientSecret;
		_options.RedirectUri = redirectUri;

		Assert.Equal(configured, Connection().IsConfigured);
	}

	[Fact]
	public void StartAuthorisation_sends_the_user_to_google_for_read_access_that_lasts_with_a_new_state()
	{
		var address = new Uri(Connection().StartAuthorisation());

		var query = HttpUtility.ParseQueryString(address.Query);
		Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", address.GetLeftPart(UriPartial.Path));
		Assert.Equal("client-id", query["client_id"]);
		Assert.Equal("code", query["response_type"]);
		Assert.Equal("https://disco.example/oauth/youtube/callback", query["redirect_uri"]);
		Assert.Equal("https://www.googleapis.com/auth/youtube.readonly", query["scope"]);
		Assert.Equal("state-1", query["state"]);
		Assert.Equal(("offline", "consent"), (query["access_type"], query["prompt"]));
		Assert.DoesNotContain("client-secret", address.Query);
	}

	[Fact]
	public async Task CompleteAuthorisation_exchanges_the_code_and_saves_the_tokens_with_their_expiry()
	{
		var result = await Connection().CompleteAuthorisation("the-code", "state-1", null, CancellationToken.None);

		Assert.Equal(new ProviderConnected(Now.AddHours(1)), result.GetRight);
		_store.Verify(store => store.Save("YouTube", new ProviderToken("access-1", "refresh-1", Now.AddHours(1)), It.IsAny<CancellationToken>()), Times.Once);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("state-from-elsewhere")]
	public async Task CompleteAuthorisation_refuses_a_state_it_did_not_start_without_calling_google(string? state)
	{
		var result = await Connection().CompleteAuthorisation("the-code", state, null, CancellationToken.None);

		Assert.IsType<AuthorisationNotStartedHereError>(Assert.Single(result.GetLeft));
		_client.Verify(client => client.ExchangeCode(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
		_store.Verify(store => store.Save(It.IsAny<string>(), It.IsAny<ProviderToken>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task CompleteAuthorisation_reports_the_reason_when_the_user_denied_access()
	{
		var result = await Connection().CompleteAuthorisation(null, "state-1", "access_denied", CancellationToken.None);

		Assert.Equal(new AuthorisationDeniedError("access_denied"), Assert.Single(result.GetLeft));
		_client.Verify(client => client.ExchangeCode(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task CompleteAuthorisation_reports_a_failed_exchange_and_saves_nothing()
	{
		_client.Setup(client => client.ExchangeCode("the-code", It.IsAny<CancellationToken>())).ThrowsAsync(new YouTubeException("Bad Request"));

		var result = await Connection().CompleteAuthorisation("the-code", "state-1", null, CancellationToken.None);

		Assert.Equal(new UnableToExchangeCodeError("Bad Request"), Assert.Single(result.GetLeft));
		_store.Verify(store => store.Save(It.IsAny<string>(), It.IsAny<ProviderToken>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task CompleteAuthorisation_reports_an_exchange_that_returned_no_refresh_token()
	{
		_client.Setup(client => client.ExchangeCode("the-code", It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TokenResponse { AccessToken = "access-1", ExpiresIn = 3600 });

		var result = await Connection().CompleteAuthorisation("the-code", "state-1", null, CancellationToken.None);

		Assert.IsType<UnableToExchangeCodeError>(Assert.Single(result.GetLeft));
		_store.Verify(store => store.Save(It.IsAny<string>(), It.IsAny<ProviderToken>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task CompleteAuthorisation_reports_a_token_that_could_not_be_saved()
	{
		_store.Setup(store => store.Save("YouTube", It.IsAny<ProviderToken>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database is locked"));

		var result = await Connection().CompleteAuthorisation("the-code", "state-1", null, CancellationToken.None);

		Assert.Equal(new UnableToSaveTokenError("database is locked"), Assert.Single(result.GetLeft));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task IsConnected_follows_whether_a_token_is_stored(bool stored)
	{
		_store.Setup(store => store.Get("YouTube", It.IsAny<CancellationToken>())).ReturnsAsync(stored ? new ProviderToken("a", "r", Now) : null);

		Assert.Equal(stored, await Connection().IsConnected(CancellationToken.None));
	}

	[Fact]
	public async Task Disconnect_deletes_the_stored_token()
	{
		await Connection().Disconnect(CancellationToken.None);

		_store.Verify(store => store.Delete("YouTube", It.IsAny<CancellationToken>()), Times.Once);
	}
}
