using System.Net;
using DiscoTrack.Infrastructure.Clients.YouTube;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Tests.Clients.YouTube;

public class GoogleAccountsClientTests
{
	private const string TokenBody = """
		{
		  "access_token": "access-1",
		  "token_type": "Bearer",
		  "scope": "https://www.googleapis.com/auth/youtube.readonly",
		  "expires_in": 3599,
		  "refresh_token": "refresh-1"
		}
		""";

	private static readonly YouTubeOptions YouTubeOptions = new()
	{
		ClientId = "client-id",
		ClientSecret = "client-secret",
		RedirectUri = "https://disco.example/oauth/youtube/callback",
		TokenUrl = "https://accounts.test/token",
	};

	private readonly StubHttpHandler _http = new();
	private string? _form;

	// The client disposes the request once it has the response, so the form is read while the request is live
	private void WhenTokenIsRequested(string body)
	{
		_http.When(
			request =>
			{
				_form = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
				return request.RequestUri!.AbsolutePath == "/token";
			},
			body);
	}

	private GoogleAccountsClient Client()
	{
		return new(new HttpClient(_http), Options.Create(YouTubeOptions));
	}

	[Fact]
	public async Task ExchangeCode_posts_the_code_and_redirect_address_with_the_client_credentials_in_the_form()
	{
		WhenTokenIsRequested(TokenBody);

		await Client().ExchangeCode("the-code", CancellationToken.None);

		var request = _http.Requests.Single();
		Assert.Equal(HttpMethod.Post, request.Method);
		Assert.Equal("https://accounts.test/token", request.RequestUri!.AbsoluteUri);
		Assert.Null(request.Headers.Authorization);
		Assert.Equal(
			"grant_type=authorization_code&code=the-code&redirect_uri=https%3A%2F%2Fdisco.example%2Foauth%2Fyoutube%2Fcallback&client_id=client-id&client_secret=client-secret",
			_form);
	}

	[Fact]
	public async Task ExchangeCode_returns_the_tokens_as_deserialised()
	{
		_http.WhenPathContains("token", TokenBody);

		var response = await Client().ExchangeCode("the-code", CancellationToken.None);

		Assert.Equal("access-1", response.AccessToken);
		Assert.Equal("refresh-1", response.RefreshToken);
		Assert.Equal(3599, response.ExpiresIn);
		Assert.Equal("https://www.googleapis.com/auth/youtube.readonly", response.Scope);
	}

	[Fact]
	public async Task RefreshToken_posts_the_refresh_token_and_allows_a_response_without_a_new_one()
	{
		WhenTokenIsRequested("""{ "access_token": "access-2", "token_type": "Bearer", "expires_in": 3599 }""");

		var response = await Client().RefreshToken("refresh-1", CancellationToken.None);

		Assert.Equal("grant_type=refresh_token&refresh_token=refresh-1&client_id=client-id&client_secret=client-secret", _form);
		Assert.Equal("access-2", response.AccessToken);
		Assert.Null(response.RefreshToken);
	}

	[Fact]
	public async Task Any_call_throws_with_the_error_description_when_the_status_is_not_successful()
	{
		_http.WhenPathContains("token", """{ "error": "invalid_grant", "error_description": "Bad Request" }""", HttpStatusCode.BadRequest);

		var ex = await Assert.ThrowsAsync<YouTubeException>(() => Client().ExchangeCode("used-code", CancellationToken.None));

		Assert.Equal("Bad Request", ex.Message);
	}

	[Fact]
	public async Task Any_call_throws_with_the_status_when_the_error_body_is_not_json()
	{
		_http.WhenPathContains("token", "<html>Bad Gateway</html>", HttpStatusCode.BadGateway);

		var ex = await Assert.ThrowsAsync<YouTubeException>(() => Client().RefreshToken("refresh-1", CancellationToken.None));

		Assert.Equal("Google returned status 502 with no message.", ex.Message);
	}
}
