using System.Net;
using DiscoTrack.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace DiscoTrack.Infrastructure.Clients.Spotify;

// The worker is missing only when the client is used without the jobs, when there is nothing to pause
public class SpotifyRateLimitHandler(TimeProvider timeProvider, [FromKeyedServices(JobWorkerName.Spotify)] IJobWorker? worker = null) : DelegatingHandler
{
	// How long the Spotify jobs wait when Spotify does not say for how long
	private static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);

	/// <summary>Pauses the Spotify jobs for as long as Spotify asks when it says there have been too many requests.</summary>
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
	{
		var response = await base.SendAsync(request, ct);

		if (response.StatusCode == HttpStatusCode.TooManyRequests)
		{
			worker?.Pause(timeProvider.GetUtcNow() + (response.Headers.RetryAfter?.Delta ?? DefaultPause));
		}

		return response;
	}
}
