using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Playlists;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class JobRunnerTests
{
	private readonly Mock<ISyncLibraryHandler> _handler = new();
	private readonly Mock<ISyncAlbumWithDiscographyJobHandler> _discographyHandler = new();
	private readonly Mock<ISyncArtistWithDiscographyJobHandler> _artistDiscographyHandler = new();
	private readonly Mock<ISyncAllArtistsWithDiscographyJobHandler> _allArtistsDiscographyHandler = new();
	private readonly Mock<ISyncListenHistoryJobHandler> _listenHistoryHandler = new();
	private readonly Mock<ISyncPlaylistsJobHandler> _playlistsHandler = new();
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<ISyncPlaylistJobHandler> _playlistHandler = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly Mock<IJobAttempts> _attempts = new();
	private readonly Mock<ITrimJobHistoryJobHandler> _trimHandler = new();
	private readonly JobSettings _settings = new() { TimeLimit = TimeSpan.Zero };
	private readonly List<JobAttempt> _recorded = [];

	public JobRunnerTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_attempts.Setup(attempts => attempts.Save(It.IsAny<JobAttempt>(), It.IsAny<CancellationToken>()))
			.Callback((JobAttempt attempt, CancellationToken _) => _recorded.Add(attempt))
			.Returns(Task.CompletedTask);
	}

	private JobRunner Runner()
	{
		return new JobRunner(_handler.Object, _discographyHandler.Object, _artistDiscographyHandler.Object, _allArtistsDiscographyHandler.Object, _listenHistoryHandler.Object, _playlistsHandler.Object, _playlistHandler.Object, _trimHandler.Object, _attempts.Object, _settings, _time.Object, NullLogger<JobRunner>.Instance);
	}

	[Fact]
	public async Task Runs_the_sync_discography_album_handler_with_the_jobs_album_id()
	{
		var albumId = AlbumId.New();
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncAlbumWithDiscography, albumId), cts.Token);

		_discographyHandler.Verify(h => h.Execute(albumId, cts.Token), Times.Once);
		_handler.Verify(h => h.Execute(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fails_a_sync_discography_album_job_that_has_no_album_id()
	{
		var job = new Job(JobType.SyncAlbumWithDiscography);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		_discographyHandler.Verify(h => h.Execute(It.IsAny<AlbumId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_discography_artist_handler_with_the_jobs_artist_id()
	{
		var artistId = ArtistId.New();
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncArtistWithDiscography, artistId), cts.Token);

		_artistDiscographyHandler.Verify(h => h.Execute(artistId, cts.Token), Times.Once);
		_discographyHandler.Verify(h => h.Execute(It.IsAny<AlbumId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fails_a_sync_discography_artist_job_that_has_no_artist_id()
	{
		var job = new Job(JobType.SyncArtistWithDiscography);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		_artistDiscographyHandler.Verify(h => h.Execute(It.IsAny<ArtistId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_all_artists_handler_for_a_sync_all_artists_job()
	{
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncAllArtistsWithDiscography), cts.Token);

		_allArtistsDiscographyHandler.Verify(h => h.Execute(false, cts.Token), Times.Once);
		_artistDiscographyHandler.Verify(h => h.Execute(It.IsAny<ArtistId>(), It.IsAny<CancellationToken>()), Times.Never);
		_handler.Verify(h => h.Execute(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_all_artists_handler_for_due_artists_only_for_a_sync_due_artists_job()
	{
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncDueArtistsWithDiscography), cts.Token);

		_allArtistsDiscographyHandler.Verify(h => h.Execute(true, cts.Token), Times.Once);
		_allArtistsDiscographyHandler.Verify(h => h.Execute(false, It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_listen_history_handler_for_a_sync_listen_history_job()
	{
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncListenHistory), cts.Token);

		_listenHistoryHandler.Verify(h => h.Execute(cts.Token), Times.Once);
		_handler.Verify(h => h.Execute(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_playlists_handler_for_a_sync_playlists_job()
	{
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncPlaylists), cts.Token);

		_playlistsHandler.Verify(h => h.Execute(cts.Token), Times.Once);
		_handler.Verify(h => h.Execute(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_playlist_handler_with_the_jobs_playlist_id()
	{
		var playlist = new Playlist { ExternalId = new SpotifyPlaylistId("pl-road-trip"), Name = "Road Trip" };
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncPlaylist, playlist), cts.Token);

		_playlistHandler.Verify(h => h.Execute(playlist.Id, cts.Token), Times.Once);
		_playlistsHandler.Verify(h => h.Execute(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fails_a_sync_playlist_job_that_has_no_playlist_id()
	{
		var job = new Job(JobType.SyncPlaylist);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		_playlistHandler.Verify(h => h.Execute(It.IsAny<PlaylistId>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_sync_library_handler_for_a_sync_library_job()
	{
		await Runner().Start(new Job(JobType.SyncLibrary), CancellationToken.None);

		_handler.Verify(h => h.Execute(It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task Passes_the_cancellation_token_to_the_handler()
	{
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.SyncLibrary), cts.Token);

		_handler.Verify(h => h.Execute(cts.Token), Times.Once);
	}

	[Fact]
	public async Task Job_is_running_while_the_handler_executes()
	{
		var job = new Job(JobType.SyncLibrary);
		JobStatus? statusDuringExecute = null;
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.Callback(() => statusDuringExecute = job.Status)
			.Returns(Task.CompletedTask);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Running, statusDuringExecute);
		Assert.NotNull(job.StartedAt);
	}

	[Fact]
	public async Task Completes_the_job_when_the_handler_succeeds()
	{
		var job = new Job(JobType.SyncLibrary);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Completed, job.Status);
		Assert.NotNull(job.FinishedAt);
	}

	[Fact]
	public async Task Fails_the_job_and_swallows_the_exception_when_the_handler_throws()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new InvalidOperationException("boom"));

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.NotNull(job.FinishedAt);
	}

	[Fact]
	public async Task Puts_the_job_back_without_counting_the_attempt_when_the_token_is_cancelled_during_the_handler()
	{
		var job = new Job(JobType.SyncLibrary);
		using var cts = new CancellationTokenSource();
		_handler
			.Setup(h => h.Execute(cts.Token))
			.Callback(cts.Cancel)
			.ThrowsAsync(new OperationCanceledException(cts.Token));

		await Runner().Start(job, cts.Token);

		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(0, job.Attempts);
		Assert.Null(job.NotBefore);
	}

	[Fact]
	public async Task Counts_each_start_as_an_attempt()
	{
		var job = new Job(JobType.SyncLibrary);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(1, job.Attempts);
	}

	[Fact]
	public async Task Puts_the_job_back_to_run_later_when_the_handler_asks_for_another_try()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new JobRetryException("Library sync failed with 1 errors"));

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(1, job.Attempts);
		Assert.Equal(Now.UtcDateTime + JobRetryPolicy.DelayAfter(1), job.NotBefore);
		Assert.Equal("Library sync failed with 1 errors", job.LastError);
	}

	[Fact]
	public async Task Waits_longer_after_each_failed_attempt()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new JobRetryException("not connected"));

		await Runner().Start(job, CancellationToken.None);
		var first = job.NotBefore;
		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(2, job.Attempts);
		Assert.True(job.NotBefore > first);
	}

	[Fact]
	public async Task Fails_the_job_once_the_last_attempt_still_asks_for_another_try()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new JobRetryException("not connected"));

		for (var attempt = 1; attempt <= JobRetryPolicy.MaxAttempts; attempt++)
		{
			await Runner().Start(job, CancellationToken.None);
		}

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(JobRetryPolicy.MaxAttempts, job.Attempts);
		Assert.Equal("not connected", job.LastError);
	}

	[Fact]
	public async Task Fails_the_job_at_once_with_the_reason_when_the_handler_fails_for_good()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new JobFailedException("the album is not in the catalogue"));

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal("the album is not in the catalogue", job.LastError);
		Assert.Null(job.NotBefore);
	}

	[Fact]
	public async Task Fails_the_job_when_the_handler_throws_cancellation_without_the_token_being_cancelled()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new OperationCanceledException());

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
	}

	[Fact]
	public async Task Records_a_completed_attempt_with_its_times_and_no_errors()
	{
		var job = new Job(JobType.SyncLibrary);

		await Runner().Start(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal((job.Id, 1, JobAttemptOutcome.Completed), (attempt.JobId, attempt.Number, attempt.Outcome));
		Assert.Equal((job.StartedAt, job.FinishedAt), (attempt.StartedAt, attempt.FinishedAt));
		Assert.Empty(attempt.Errors);
	}

	[Fact]
	public async Task Records_each_error_of_an_attempt_that_failed_for_good()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new JobFailedException("Sync failed with 2 errors", ["The artist is not in the catalogue", "An album could not be saved: database is locked"]));

		await Runner().Start(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal((1, JobAttemptOutcome.Failed), (attempt.Number, attempt.Outcome));
		Assert.Equal(["The artist is not in the catalogue", "An album could not be saved: database is locked"], attempt.Errors);
		Assert.Equal("The artist is not in the catalogue; An album could not be saved: database is locked", job.LastError);
	}

	[Fact]
	public async Task Records_every_attempt_of_a_job_that_is_tried_again_under_its_own_number()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.SetupSequence(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new JobRetryException("Library sync failed with 1 errors", ["Albums could not be read from the library: not connected"]))
			.Returns(Task.CompletedTask);

		await Runner().Start(job, CancellationToken.None);
		await Runner().Start(job, CancellationToken.None);

		Assert.Equal([(1, JobAttemptOutcome.WillRetry), (2, JobAttemptOutcome.Completed)], _recorded.Select(attempt => (attempt.Number, attempt.Outcome)));
		Assert.Equal(["Albums could not be read from the library: not connected"], _recorded[0].Errors);
	}

	[Fact]
	public async Task Records_the_message_of_an_unexpected_exception_as_the_attempts_error()
	{
		var job = new Job(JobType.SyncLibrary);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.ThrowsAsync(new InvalidOperationException("database is locked"));

		await Runner().Start(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal(JobAttemptOutcome.Failed, attempt.Outcome);
		Assert.Equal(["database is locked"], attempt.Errors);
	}

	[Fact]
	public async Task Records_an_attempt_stopped_part_way_under_the_number_the_next_attempt_takes()
	{
		var job = new Job(JobType.SyncLibrary);
		using var cts = new CancellationTokenSource();
		_handler
			.SetupSequence(h => h.Execute(It.IsAny<CancellationToken>()))
			.Returns(() =>
			{
				cts.Cancel();

				return Task.FromCanceled(cts.Token);
			})
			.Returns(Task.CompletedTask);

		await Runner().Start(job, cts.Token);
		await Runner().Start(job, CancellationToken.None);

		Assert.Equal([(1, JobAttemptOutcome.Interrupted), (1, JobAttemptOutcome.Completed)], _recorded.Select(attempt => (attempt.Number, attempt.Outcome)));
	}

	[Fact]
	public async Task Ends_the_job_as_it_went_when_the_attempt_cannot_be_recorded()
	{
		var job = new Job(JobType.SyncLibrary);
		_attempts.Setup(attempts => attempts.Save(It.IsAny<JobAttempt>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(new InvalidOperationException("database is locked"));

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Completed, job.Status);
	}

	[Fact]
	public async Task Runs_the_trim_job_history_handler_for_a_trim_job_history_job()
	{
		using var cts = new CancellationTokenSource();

		await Runner().Start(new Job(JobType.TrimJobHistory), cts.Token);

		_trimHandler.Verify(h => h.Execute(cts.Token), Times.Once);
	}

	[Fact]
	public async Task Stops_a_job_that_runs_past_the_time_limit_and_puts_it_back_to_run_later()
	{
		var job = new Job(JobType.SyncLibrary);
		_settings.TimeLimit = TimeSpan.FromMilliseconds(50);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.Returns((CancellationToken ct) => Task.Delay(Timeout.Infinite, ct));

		await Runner().Start(job, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(Now.UtcDateTime + JobRetryPolicy.DelayAfter(1), job.NotBefore);
		Assert.Equal("The job ran longer than 00:00:00.0500000 and was stopped", job.LastError);
		var attempt = Assert.Single(_recorded);
		Assert.Equal(JobAttemptOutcome.WillRetry, attempt.Outcome);
		Assert.Equal(["The job ran longer than 00:00:00.0500000 and was stopped"], attempt.Errors);
	}

	[Fact]
	public async Task Lets_a_job_that_ends_within_the_time_limit_complete()
	{
		var job = new Job(JobType.SyncLibrary);
		_settings.TimeLimit = TimeSpan.FromMinutes(1);

		await Runner().Start(job, CancellationToken.None);

		Assert.Equal(JobStatus.Completed, job.Status);
	}

	[Fact]
	public async Task A_job_stopped_by_shut_down_is_not_taken_for_one_that_ran_past_the_time_limit()
	{
		var job = new Job(JobType.SyncLibrary);
		using var cts = new CancellationTokenSource();
		_settings.TimeLimit = TimeSpan.FromMinutes(1);
		_handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.Returns((CancellationToken ct) =>
			{
				cts.Cancel();

				return Task.FromCanceled(ct);
			});

		await Runner().Start(job, cts.Token);

		Assert.Equal((JobStatus.Pending, 0), (job.Status, job.Attempts));
		Assert.Null(job.NotBefore);
		Assert.Equal(JobAttemptOutcome.Interrupted, Assert.Single(_recorded).Outcome);
	}
}
