namespace DiscoTrack.Jobs.JobHandlers;

public interface ISyncAllArtistsWithDiscographyJobHandler
{
	/// <summary>Queues a discography sync for the tracked artists: all of them, or only those whose last sync is old enough to be due.</summary>
	Task Execute(bool onlyDue, CancellationToken cancellationToken);
}
