using DiscoTrack.Catalogue;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncAllArtistsWithDiscographyJobHandler(
	ICatalogue catalogue,
	IJobQueue jobQueue,
	ILogger<SyncAllArtistsWithDiscographyJobHandler> logger) : ISyncAllArtistsWithDiscographyJobHandler
{
	/// <summary>Queues a discography sync for each tracked artist. Each runs, fails and is tried again on its own.</summary>
	public async Task Execute(CancellationToken cancellationToken)
	{
		var artists = (await catalogue.GetArtists(cancellationToken))
				.Where(artist => artist.Tracked)
				.ToList();

		foreach (var artist in artists)
		{
			await jobQueue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artist.Id, JobPriority.Bulk), cancellationToken);
		}

		logger.LogInformation("Discography sync queued for {Artists} tracked artists", artists.Count);
	}
}
