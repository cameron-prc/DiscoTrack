using System.Net.Http.Json;
using System.Text.Json;
using DiscoTrack.Infrastructure.Clients.YouTube.Responses;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Clients.YouTube;

public class GoogleAccountsClient(HttpClient http, IOptions<YouTubeOptions> options) : IGoogleAccountsClient
{
	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
	{
		PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
	};

	private readonly YouTubeOptions _options = options.Value;

	public Task<TokenResponse> ExchangeCode(string code, CancellationToken ct)
	{
		return PostToken(new Dictionary<string, string>
		{
			["grant_type"] = "authorization_code",
			["code"] = code,
			["redirect_uri"] = _options.RedirectUri,
		}, ct);
	}

	public Task<TokenResponse> RefreshToken(string refreshToken, CancellationToken ct)
	{
		return PostToken(new Dictionary<string, string>
		{
			["grant_type"] = "refresh_token",
			["refresh_token"] = refreshToken,
		}, ct);
	}

	// Google takes the client's credentials in the form
	private async Task<TokenResponse> PostToken(IReadOnlyDictionary<string, string> form, CancellationToken ct)
	{
		var credentials = new Dictionary<string, string> { ["client_id"] = _options.ClientId, ["client_secret"] = _options.ClientSecret };

		using var request = new HttpRequestMessage(HttpMethod.Post, _options.TokenUrl);
		request.Content = new FormUrlEncodedContent(form.Concat(credentials));

		using var response = await http.SendAsync(request, ct);

		if (!response.IsSuccessStatusCode)
		{
			throw new YouTubeException(await ReadError(response, ct) ?? $"Google returned status {(int)response.StatusCode} with no message.");
		}

		return await response.Content.ReadFromJsonAsync<TokenResponse>(Json, ct)
			?? throw new YouTubeException("Empty response from Google.");
	}

	private static async Task<string?> ReadError(HttpResponseMessage response, CancellationToken ct)
	{
		try
		{
			var error = await response.Content.ReadFromJsonAsync<TokenError>(Json, ct);

			return error?.ErrorDescription ?? error?.Error;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
