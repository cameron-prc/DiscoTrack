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
	ILogger<SyncAllArtistsWithDiscographyJobHandler> logger) : IJobHandler
{
	/// <summary>
	/// Queues a discography sync for each tracked artist, or for a due artists job only those whose last sync is old enough.
	/// Each runs, fails and is tried again on its own.
	/// </summary>
	public async Task Execute(Job job, CancellationToken cancellationToken)
	{
		var onlyDue = job.Type == JobType.SyncDueArtistsWithDiscography;
		var trackedArtists = (await catalogue.GetArtists(cancellationToken))
				.Where(artist => artist.Tracked)
				.ToList();
		var artists = onlyDue
			? trackedArtists.Where(IsDue).ToList()
			: trackedArtists;

		foreach (var artist in artists)
		{
			await jobStore.Enqueue(new Job(JobType.SyncArtistWithDiscography, artist.Id, JobPriority.Bulk), cancellationToken);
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
