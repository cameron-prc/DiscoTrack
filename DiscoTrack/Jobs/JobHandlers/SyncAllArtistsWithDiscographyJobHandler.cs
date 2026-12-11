using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.Discography;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncAllArtistsWithDiscographyJobHandler(
	ICatalogue catalogue,
	IJobStore jobStore,
	IDiscographySource discographySource,
	JobSettings settings,
	TimeProvider timeProvider,
	ILogger<SyncAllArtistsWithDiscographyJobHandler> logger) : IJobHandler<SyncAllArtistsWithDiscographyRequest>, IJobHandler<SyncDueArtistsWithDiscographyRequest>
{
	public Task Handle(SyncAllArtistsWithDiscographyRequest request, CancellationToken cancellationToken)
	{
		return QueueSyncs(onlyDue: false, cancellationToken);
	}

	public Task Handle(SyncDueArtistsWithDiscographyRequest request, CancellationToken cancellationToken)
	{
		return QueueSyncs(onlyDue: true, cancellationToken);
	}

	/// <summary>
	/// Queues a discography sync for each tracked artist, or only for those whose last sync is old enough.
	/// Each runs, fails and is tried again on its own.
	/// </summary>
	private async Task QueueSyncs(bool onlyDue, CancellationToken cancellationToken)
	{
		var trackedArtists = (await catalogue.GetArtists(cancellationToken))
				.Where(artist => artist.Tracked)
				.ToList();
		var artists = onlyDue
			? trackedArtists.Where(IsDue).ToList()
			: trackedArtists;

		foreach (var artist in artists)
		{
			await jobStore.Enqueue(new SyncArtistWithDiscographyRequest(artist.Id), JobPriority.Bulk, cancellationToken);
		}

		logger.LogInformation("Discography sync queued for {Artists} of {TrackedArtists} tracked artists", artists.Count, trackedArtists.Count);
	}

	// Due when the artist has never been synced with the discography, or was last synced longer ago than the allowed age
	private bool IsDue(Artist artist)
	{
		return !artist.LastScannedAt.TryGetValue(discographySource.ArtistProvider, out var scannedAt)
			|| scannedAt <= timeProvider.GetUtcNow() - settings.ArtistDiscographyMaxAge;
	}
}

/// <summary>Queues a discography sync for every tracked artist.</summary>
[Job(JobType.SyncAllArtistsWithDiscography)]
public record SyncAllArtistsWithDiscographyRequest;

/// <summary>Queues a discography sync for each tracked artist whose last sync is old enough.</summary>
[Job(JobType.SyncDueArtistsWithDiscography)]
public record SyncDueArtistsWithDiscographyRequest;
