using DiscoTrack.Playlists.SyncPlaylists;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncPlaylistsJobHandler(ISyncPlaylistsService syncPlaylists, IJobStore jobStore, ILogger<SyncPlaylistsJobHandler> logger) : IJobHandler<SyncPlaylistsRequest>
{
	/// <summary>Refreshes what describes the tracked playlists, then queues a copy of each one that has changed. Each copy runs, fails and is tried again on its own.</summary>
	public async Task Handle(SyncPlaylistsRequest request, CancellationToken cancellationToken)
	{
		var result = await syncPlaylists.Run(cancellationToken);

		if (result.IsLeft)
		{
			var errors = result.GetLeft.Select(error => error.ToString() ?? error.GetType().Name).ToList();

			foreach (var error in errors)
			{
				logger.LogError("Playlists sync failed: {Error}", error);
			}

			throw new JobRetryException($"Playlists sync failed with {errors.Count} errors", errors);
		}

		var response = result.GetRight;
		var changedPlaylists = response.Playlists
			.Where(playlist => playlist.RemovedAt is null && playlist.HasChangedSinceImport)
			.ToList();

		foreach (var playlist in changedPlaylists)
		{
			await jobStore.Enqueue(new SyncPlaylistRequest(playlist.Id), JobPriority.Bulk, cancellationToken);
		}

		logger.LogInformation(
			"Playlists sync refreshed {Playlists} tracked playlists, {RemovedPlaylists} of them newly gone from the provider. A copy is queued for the {ChangedPlaylists} that have changed",
			response.Playlists.Count,
			response.RemovedPlaylists.Count,
			changedPlaylists.Count);
	}
}

/// <summary>A refresh of the tracked playlists, which queues a copy of each one that has changed.</summary>
[Job(JobType.SyncPlaylists)]
public record SyncPlaylistsRequest;
