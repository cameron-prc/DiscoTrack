using DiscoTrack.Providers.ResolveProviderTracks;
using DiscoTrack.ListenHistory.SyncListenHistory;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs.JobHandlers;

public class SyncListenHistoryJobHandler(ISyncListenHistoryService syncListenHistory, IResolveProviderTracksService resolveProviderTracks, ILogger<SyncListenHistoryJobHandler> logger) : IJobHandler<SyncListenHistoryRequest>
{
	public async Task Handle(SyncListenHistoryRequest request, CancellationToken cancellationToken)
	{
		var result = await syncListenHistory.Run(cancellationToken);

		if (result.IsLeft)
		{
			var errors = result.GetLeft.Select(Describe).ToList();

			foreach (var error in errors)
			{
				logger.LogError("Listen history sync failed: {Error}", error);
			}

			throw new JobRetryException($"Listen history sync failed with {errors.Count} errors", errors);
		}

		var response = result.GetRight;

		logger.LogInformation(
			"Listen history sync completed. {AddedPlays} plays added of {FetchedPlays} fetched after {After}",
			response.AddedPlays.Count,
			response.FetchedPlays,
			response.After?.ToString("O") ?? "the beginning");

		var resolution = await resolveProviderTracks.Run(response.AddedPlays.Select(play => play.Track).ToList(), cancellationToken);

		if (resolution.IsLeft)
		{
			var errors = resolution.GetLeft.Select(error => $"The added plays could not be resolved: {error}").ToList();

			foreach (var error in errors)
			{
				logger.LogError("Listen history sync failed: {Error}", error);
			}

			throw new JobRetryException($"Listen history sync copied {response.AddedPlays.Count} plays but could not resolve them", errors);
		}

		logger.LogInformation(
			"{ResolvedPlays} added plays resolved to catalogue tracks, {UnresolvedPlays} not resolved, {CreatedAlbums} albums created",
			resolution.GetRight.ResolvedTracks.Count,
			resolution.GetRight.UnresolvedTracks.Count,
			resolution.GetRight.CreatedAlbums.Count);
	}

	private static string Describe(ISyncListenHistoryError error)
	{
		return error switch
		{
			UnableToReadListenHistoryError readListenHistory => $"The plays already copied could not be read: {readListenHistory.Message}",
			UnableToReadListenHistorySourceError readSource => $"Plays could not be read from the provider: {readSource.Message}",
			UnableToSavePlaysError savePlays => $"Plays could not be saved: {savePlays.Message}",
			_ => error.ToString() ?? error.GetType().Name,
		};
	}
}

/// <summary>A sync of the listen history from its providers.</summary>
[Job(JobType.SyncListenHistory)]
public record SyncListenHistoryRequest;
