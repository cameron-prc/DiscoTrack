using System.Net;
using DiscoTrack.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Clients.MusicBrainz;

// The worker is missing only when the client is used without the jobs, when there is nothing to pause
public class MusicBrainzRateLimitHandler(
	IMusicBrainzRateLimiter rateLimiter,
	IOptions<MusicBrainzOptions> options,
	TimeProvider timeProvider,
	[FromKeyedServices(JobWorkerName.MusicBrainz)] IJobWorker? worker = null) : DelegatingHandler
{
	// How long the MusicBrainz jobs wait when the server is still busy and does not say for how long
	private static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);

	private readonly int _busyRetries = options.Value.BusyRetries;
	private readonly TimeSpan _busyRetryDelay = options.Value.BusyRetryDelay;

	/// <summary>
	/// Sends at the allowed rate. A request the server is too busy for is sent again, waiting longer each time.
	/// When it is still too busy after that, the MusicBrainz jobs are paused.
	/// </summary>
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
	{
		for (var attempt = 1; ; attempt++)
		{
			await rateLimiter.Wait(ct);

			var response = await base.SendAsync(request, ct);

			if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
			{
				return response;
			}

			if (attempt > _busyRetries)
			{
				worker?.Pause(timeProvider.GetUtcNow() + (response.Headers.RetryAfter?.Delta ?? DefaultPause));

				return response;
			}

			response.Dispose();
			await Task.Delay(_busyRetryDelay * attempt, timeProvider, ct);
		}
	}
}
