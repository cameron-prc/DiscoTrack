using System.Net;
using DiscoTrack.Jobs;

namespace DiscoTrack.Infrastructure.Clients.Spotify;

public class SpotifyRateLimitHandler(ILanePauses lanePauses, TimeProvider timeProvider) : DelegatingHandler
{
	// How long the Spotify jobs wait when Spotify does not say for how long
	private static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);

	/// <summary>Pauses the Spotify jobs for as long as Spotify asks when it says there have been too many requests.</summary>
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
	{
		var response = await base.SendAsync(request, ct);

		if (response.StatusCode == HttpStatusCode.TooManyRequests)
		{
			lanePauses.Pause(JobLane.Spotify, timeProvider.GetUtcNow() + (response.Headers.RetryAfter?.Delta ?? DefaultPause));
		}

		return response;
	}
}
