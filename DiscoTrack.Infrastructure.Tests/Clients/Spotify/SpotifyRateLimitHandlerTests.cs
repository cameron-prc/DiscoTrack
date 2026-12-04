using System.Net;
using System.Net.Http.Headers;
using DiscoTrack.Infrastructure.Clients.Spotify;
using DiscoTrack.Jobs;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace DiscoTrack.Infrastructure.Tests.Clients.Spotify;

public class SpotifyRateLimitHandlerTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<ILanePauses> _pauses = new();

	private HttpClient Client(HttpStatusCode status, TimeSpan? retryAfter = null)
	{
		var handler = new SpotifyRateLimitHandler(_pauses.Object, new FakeTimeProvider(Now))
		{
			InnerHandler = new RespondingHandler(status, retryAfter),
		};

		return new HttpClient(handler) { BaseAddress = new Uri("https://api.test/v1/") };
	}

	[Fact]
	public async Task Send_pauses_the_spotify_jobs_for_as_long_as_spotify_asks_and_returns_the_response()
	{
		var response = await Client(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(30)).GetAsync("me/player/recently-played");

		Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
		_pauses.Verify(pauses => pauses.Pause(JobLane.Spotify, Now.AddSeconds(30)), Times.Once);
	}

	[Fact]
	public async Task Send_pauses_for_a_minute_when_spotify_does_not_say_how_long()
	{
		await Client(HttpStatusCode.TooManyRequests).GetAsync("me/player/recently-played");

		_pauses.Verify(pauses => pauses.Pause(JobLane.Spotify, Now.AddMinutes(1)), Times.Once);
	}

	[Theory]
	[InlineData(HttpStatusCode.OK)]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	public async Task Send_pauses_nothing_for_any_other_response(HttpStatusCode status)
	{
		var response = await Client(status).GetAsync("me/player/recently-played");

		Assert.Equal(status, response.StatusCode);
		_pauses.Verify(pauses => pauses.Pause(It.IsAny<JobLane>(), It.IsAny<DateTimeOffset>()), Times.Never);
	}

	private sealed class RespondingHandler(HttpStatusCode status, TimeSpan? retryAfter) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
		{
			var response = new HttpResponseMessage(status);

			if (retryAfter is { } delay)
			{
				response.Headers.RetryAfter = new RetryConditionHeaderValue(delay);
			}

			return Task.FromResult(response);
		}
	}
}
