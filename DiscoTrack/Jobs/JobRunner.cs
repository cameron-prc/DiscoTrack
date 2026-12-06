using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs;

public class JobRunner : IJobRunner
{
	private readonly ISyncLibraryHandler _syncLibraryHandler;
	private readonly ISyncAlbumWithDiscographyJobHandler _syncAlbumWithDiscographyJobHandler;
	private readonly ISyncArtistWithDiscographyJobHandler _syncArtistWithDiscographyJobHandler;
	private readonly ISyncAllArtistsWithDiscographyJobHandler _syncAllArtistsWithDiscographyJobHandler;
	private readonly ISyncListenHistoryJobHandler _syncListenHistoryJobHandler;
	private readonly ISyncPlaylistsJobHandler _syncPlaylistsJobHandler;
	private readonly ISyncPlaylistJobHandler _syncPlaylistJobHandler;
	private readonly ITrimJobHistoryJobHandler _trimJobHistoryJobHandler;
	private readonly IJobAttempts _jobAttempts;
	private readonly JobSettings _settings;
	private readonly TimeProvider _timeProvider;
	private readonly ILogger<JobRunner> _logger;

	public JobRunner(ISyncLibraryHandler syncLibraryHandler, ISyncAlbumWithDiscographyJobHandler syncAlbumWithDiscographyJobHandler, ISyncArtistWithDiscographyJobHandler syncArtistWithDiscographyJobHandler, ISyncAllArtistsWithDiscographyJobHandler syncAllArtistsWithDiscographyJobHandler, ISyncListenHistoryJobHandler syncListenHistoryJobHandler, ISyncPlaylistsJobHandler syncPlaylistsJobHandler, ISyncPlaylistJobHandler syncPlaylistJobHandler, ITrimJobHistoryJobHandler trimJobHistoryJobHandler, IJobAttempts jobAttempts, JobSettings settings, TimeProvider timeProvider, ILogger<JobRunner> logger)
	{
		_trimJobHistoryJobHandler = trimJobHistoryJobHandler;
		_jobAttempts = jobAttempts;
		_settings = settings;
		_timeProvider = timeProvider;
		_syncLibraryHandler = syncLibraryHandler;
		_syncAlbumWithDiscographyJobHandler = syncAlbumWithDiscographyJobHandler;
		_syncArtistWithDiscographyJobHandler = syncArtistWithDiscographyJobHandler;
		_syncAllArtistsWithDiscographyJobHandler = syncAllArtistsWithDiscographyJobHandler;
		_syncListenHistoryJobHandler = syncListenHistoryJobHandler;
		_syncPlaylistsJobHandler = syncPlaylistsJobHandler;
		_syncPlaylistJobHandler = syncPlaylistJobHandler;
		_logger = logger;
	}

	public async Task Start(Job job, CancellationToken cancellationToken)
	{
		job.MarkAsStarted();
		_logger.LogInformation("{JobType} job {JobId} started", job.Type, job.Id);

		var number = job.Attempts;
		var startedAt = job.StartedAt ?? job.UpdatedAt;
		var outcome = JobAttemptOutcome.Completed;
		IReadOnlyList<string> errors = [];

		try
		{
			await ExecuteWithinTimeLimit(job, cancellationToken);
			job.MarkAsCompleted();
			_logger.LogInformation("{JobType} job {JobId} completed", job.Type, job.Id);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			job.MarkAsInterrupted();
			outcome = JobAttemptOutcome.Interrupted;
			_logger.LogWarning("{JobType} job {JobId} stopped part way and will start again", job.Type, job.Id);
		}
		catch (JobRetryException exception) when (job.Attempts < JobRetryPolicy.MaxAttempts)
		{
			var delay = JobRetryPolicy.DelayAfter(job.Attempts);

			outcome = JobAttemptOutcome.WillRetry;
			errors = exception.Errors;
			job.MarkForRetry(_timeProvider.GetUtcNow().UtcDateTime + delay, Summary(errors));
			_logger.LogWarning("{JobType} job {JobId} failed on attempt {Attempts} and will run again in {Delay}: {Message}", job.Type, job.Id, job.Attempts, delay, exception.Message);
		}
		catch (Exception exception)
		{
			outcome = JobAttemptOutcome.Failed;
			errors = exception is JobFailedException failed ? failed.Errors : [exception.Message];
			job.MarkAsFailed(Summary(errors));
			_logger.LogError(exception, "{JobType} job {JobId} failed after {Attempts} attempts", job.Type, job.Id, job.Attempts);
		}

		await Record(new JobAttempt(job.Id, number, startedAt, job.UpdatedAt, outcome, errors));
	}

	// The job carries what went wrong on its last attempt, so a list of jobs can say why without reading the attempts
	private static string Summary(IReadOnlyList<string> errors)
	{
		return string.Join("; ", errors);
	}

	// The record is for people to read: losing it does not change how the job ended
	private async Task Record(JobAttempt attempt)
	{
		try
		{
			await _jobAttempts.Save(attempt, CancellationToken.None);
		}
		catch (Exception exception)
		{
			_logger.LogWarning(exception, "Attempt {Number} of job {JobId} could not be recorded", attempt.Number, attempt.JobId);
		}
	}

	// A handler that hangs would hold up every job behind it, so it is stopped once the limit passes.
	// This relies on the handler giving up when its token is cancelled.
	private async Task ExecuteWithinTimeLimit(Job job, CancellationToken cancellationToken)
	{
		if (_settings.TimeLimit <= TimeSpan.Zero)
		{
			await Execute(job, cancellationToken);

			return;
		}

		using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeLimit.CancelAfter(_settings.TimeLimit);

		try
		{
			await Execute(job, timeLimit.Token);
		}
		catch (OperationCanceledException) when (timeLimit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
		{
			throw new JobRetryException($"The job ran longer than {_settings.TimeLimit} and was stopped");
		}
	}

	private Task Execute(Job job, CancellationToken cancellationToken)
	{
		return job.Type switch
		{
			JobType.SyncLibrary => _syncLibraryHandler.Execute(cancellationToken),
			JobType.SyncAlbumWithDiscography when job.AlbumId is { } albumId => _syncAlbumWithDiscographyJobHandler.Execute(albumId, cancellationToken),
			JobType.SyncAlbumWithDiscography => throw new InvalidOperationException($"{job.Type} job {job.Id} has no album id"),
			JobType.SyncArtistWithDiscography when job.ArtistId is { } artistId => _syncArtistWithDiscographyJobHandler.Execute(artistId, cancellationToken),
			JobType.SyncArtistWithDiscography => throw new InvalidOperationException($"{job.Type} job {job.Id} has no artist id"),
			JobType.SyncAllArtistsWithDiscography => _syncAllArtistsWithDiscographyJobHandler.Execute(onlyDue: false, cancellationToken),
			JobType.SyncDueArtistsWithDiscography => _syncAllArtistsWithDiscographyJobHandler.Execute(onlyDue: true, cancellationToken),
			JobType.SyncListenHistory => _syncListenHistoryJobHandler.Execute(cancellationToken),
			JobType.SyncPlaylists => _syncPlaylistsJobHandler.Execute(cancellationToken),
			JobType.SyncPlaylist when job.PlaylistId is { } playlistId => _syncPlaylistJobHandler.Execute(playlistId, cancellationToken),
			JobType.SyncPlaylist => throw new InvalidOperationException($"{job.Type} job {job.Id} has no playlist id"),
			JobType.TrimJobHistory => _trimJobHistoryJobHandler.Execute(cancellationToken),
			_ => throw new InvalidOperationException($"No handler for {job.Type} job {job.Id}"),
		};
	}
}
