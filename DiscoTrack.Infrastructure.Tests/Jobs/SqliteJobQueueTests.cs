using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Infrastructure.Tests.Sqlite;
using DiscoTrack.Jobs;
using DiscoTrack.Playlists;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Tests.Jobs;

public sealed class SqliteJobQueueTests : IDisposable
{
	private static readonly IReadOnlyCollection<JobLane> NoPauses = [];
	private static readonly DateTimeOffset Morning = new(2026, 12, 4, 9, 0, 0, 123, TimeSpan.Zero);

	private readonly TestDatabase _db = new();
	private readonly SqliteJobQueue _queue;

	public SqliteJobQueueTests()
	{
		Migrator.Migrate(_db.ConnectionString);
		_queue = new SqliteJobQueue(Options.Create(new SqliteOptions { ConnectionString = _db.ConnectionString }));
	}

	public void Dispose()
	{
		_queue.Dispose();
		_db.Dispose();
	}

	private static DateTime Later
	{
		get { return DateTime.UtcNow.AddMinutes(1); }
	}

	private Task<Job?> TakeNext(params JobLane[] pausedLanes)
	{
		return _queue.TakeNext(pausedLanes, Later, CancellationToken.None);
	}

	private int StoredJobs()
	{
		using var connection = new SqliteConnection(_db.ConnectionString);
		connection.Open();
		using var command = connection.CreateCommand();
		command.CommandText = "SELECT COUNT(*) FROM Jobs";

		return Convert.ToInt32(command.ExecuteScalar());
	}

	private Task Save(Job job)
	{
		return _queue.Save(job, new JobAttempt(job.Id, Math.Max(1, job.Attempts), job.StartedAt!.Value, job.UpdatedAt, JobAttemptOutcome.Completed, []), CancellationToken.None);
	}

	// Fails the attempt for a reason that may pass, so the job waits until the given time
	private static void RetryAt(Job job, DateTime notBefore)
	{
		job.Fail(["not connected"], mayPass: true, notBefore - JobRetryPolicy.DelayAfter(job.Attempts));
	}

	private async Task<Job> Fail(Job job)
	{
		await _queue.Enqueue(job, CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.Fail(["not connected"], mayPass: false, DateTime.UtcNow);
		await Save(taken);

		return taken;
	}

	private async Task<Job> Complete(Job job)
	{
		await _queue.Enqueue(job, CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsCompleted();
		await Save(taken);

		return taken;
	}

	[Fact]
	public async Task A_fresh_queue_has_nothing_to_take_and_nothing_due()
	{
		Assert.Null(await TakeNext());
		Assert.Null(await _queue.NextDue(DateTime.UtcNow, CancellationToken.None));
		Assert.Equal(0, StoredJobs());
		Assert.Empty(await _queue.GetRunning(CancellationToken.None));
		Assert.Empty(await _queue.GetPending(5, CancellationToken.None));
		Assert.Empty(await _queue.GetFailed(10, CancellationToken.None));
		Assert.Empty(await _queue.GetRecentlyCompleted(10, CancellationToken.None));
	}

	[Fact]
	public async Task TakeNext_returns_the_job_as_enqueued_and_starts_it_counting_the_attempt()
	{
		var artistId = ArtistId.New();
		var job = new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk);
		await _queue.Enqueue(job, CancellationToken.None);

		var taken = await TakeNext();

		Assert.NotNull(taken);
		Assert.Equal(job.Id, taken.Id);
		Assert.Equal((JobType.SyncArtistWithDiscography, JobLane.MusicBrainz, JobPriority.Bulk, JobStatus.Running), (taken.Type, taken.Lane, taken.Priority, taken.Status));
		Assert.Equal(artistId, taken.ArtistId);
		Assert.Equal(1, taken.Attempts);
		Assert.Equal(job.CreatedAt, taken.CreatedAt);
		Assert.NotNull(taken.StartedAt);
	}

	[Fact]
	public async Task TakeNext_does_not_return_a_job_twice()
	{
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);

		Assert.NotNull(await TakeNext());
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task TakeNext_takes_jobs_of_one_priority_oldest_first()
	{
		var first = new Job(JobType.SyncArtistWithDiscography, ArtistId.New());
		var second = new Job(JobType.SyncArtistWithDiscography, ArtistId.New());
		await _queue.Enqueue(first, CancellationToken.None);
		await _queue.Enqueue(second, CancellationToken.None);

		Assert.Equal(first.Id, (await TakeNext())!.Id);
		Assert.Equal(second.Id, (await TakeNext())!.Id);
	}

	[Fact]
	public async Task TakeNext_takes_a_higher_priority_job_ahead_of_older_lower_priority_ones()
	{
		var bulk = new Job(JobType.SyncArtistWithDiscography, ArtistId.New(), JobPriority.Bulk);
		var scheduled = new Job(JobType.SyncListenHistory, priority: JobPriority.Scheduled);
		var requested = new Job(JobType.SyncAlbumWithDiscography, AlbumId.New());
		await _queue.Enqueue(bulk, CancellationToken.None);
		await _queue.Enqueue(scheduled, CancellationToken.None);
		await _queue.Enqueue(requested, CancellationToken.None);

		Assert.Equal(requested.Id, (await TakeNext())!.Id);
		Assert.Equal(scheduled.Id, (await TakeNext())!.Id);
		Assert.Equal(bulk.Id, (await TakeNext())!.Id);
	}

	[Fact]
	public async Task TakeNext_leaves_jobs_in_a_paused_lane_and_takes_the_next_job_in_another()
	{
		var musicBrainz = new Job(JobType.SyncArtistWithDiscography, ArtistId.New());
		var spotify = new Job(JobType.SyncListenHistory, priority: JobPriority.Bulk);
		await _queue.Enqueue(musicBrainz, CancellationToken.None);
		await _queue.Enqueue(spotify, CancellationToken.None);

		Assert.Equal(spotify.Id, (await TakeNext(JobLane.MusicBrainz))!.Id);
		Assert.Null(await TakeNext(JobLane.MusicBrainz));
		Assert.Equal(musicBrainz.Id, (await TakeNext())!.Id);
	}

	[Fact]
	public async Task A_job_put_back_for_retry_is_not_taken_until_its_time_and_does_not_hold_up_the_next_job()
	{
		var now = DateTime.UtcNow;
		var retried = new Job(JobType.SyncListenHistory);
		var next = new Job(JobType.SyncLibrary, priority: JobPriority.Bulk);
		await _queue.Enqueue(retried, CancellationToken.None);
		await _queue.Enqueue(next, CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		RetryAt(taken, now.AddMinutes(2));
		await Save(taken);

		Assert.Equal(next.Id, (await _queue.TakeNext(NoPauses, now.AddMinutes(1), CancellationToken.None))!.Id);
		Assert.Null(await _queue.TakeNext(NoPauses, now.AddMinutes(1), CancellationToken.None));
		Assert.Equal(now.AddMinutes(2), await _queue.NextDue(now.AddMinutes(1), CancellationToken.None));

		var again = await _queue.TakeNext(NoPauses, now.AddMinutes(2), CancellationToken.None);

		Assert.NotNull(again);
		Assert.Equal(retried.Id, again.Id);
		Assert.Equal((2, "not connected"), (again.Attempts, again.LastError));
	}

	[Fact]
	public async Task NextDue_ignores_jobs_whose_time_has_already_come()
	{
		var now = DateTime.UtcNow;
		await _queue.Enqueue(new Job(JobType.SyncListenHistory), CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		RetryAt(taken, now.AddMinutes(2));
		await Save(taken);

		Assert.Null(await _queue.NextDue(now.AddMinutes(2), CancellationToken.None));
	}

	[Fact]
	public async Task Save_stores_how_the_job_ended()
	{
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.Fail(["the library could not be read"], mayPass: false, DateTime.UtcNow);

		await Save(taken);

		var stored = await _queue.Get(taken.Id, CancellationToken.None);
		Assert.NotNull(stored);
		Assert.Equal((JobStatus.Failed, 1, "the library could not be read"), (stored.Status, stored.Attempts, stored.LastError));
		Assert.Equal(taken.FinishedAt, stored.FinishedAt);
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task Enqueue_does_not_queue_the_same_work_twice_while_it_is_pending_or_running()
	{
		var artistId = ArtistId.New();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);

		Assert.Equal(2, StoredJobs());

		await TakeNext();
		await TakeNext();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);

		Assert.Equal(2, StoredJobs());
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task Enqueue_queues_the_same_type_of_work_for_another_target_and_the_same_work_again_once_it_has_ended()
	{
		var artistId = ArtistId.New();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, ArtistId.New()), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsCompleted();
		await Save(taken);

		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);

		Assert.Equal(3, StoredJobs());
	}

	[Fact]
	public async Task Enqueue_raises_the_waiting_job_to_the_higher_priority_and_runs_it_now_when_asked_for_again()
	{
		var now = DateTime.UtcNow;
		var artistId = ArtistId.New();
		var bulk = new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk);
		await _queue.Enqueue(bulk, CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		RetryAt(taken, now.AddHours(1));
		await Save(taken);

		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);

		var again = await _queue.TakeNext(NoPauses, now, CancellationToken.None);
		Assert.NotNull(again);
		Assert.Equal((bulk.Id, JobPriority.Requested, 2), (again.Id, again.Priority, again.Attempts));
	}

	[Fact]
	public async Task Enqueue_does_not_lower_a_priority_or_cut_a_wait_short_for_work_of_no_higher_priority()
	{
		var now = DateTime.UtcNow;
		var artistId = ArtistId.New();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		RetryAt(taken, now.AddHours(1));
		await Save(taken);

		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk), CancellationToken.None);

		Assert.Null(await _queue.TakeNext(NoPauses, now, CancellationToken.None));
		Assert.Equal(JobPriority.Requested, Assert.Single(Assert.Single(await _queue.GetPending(5, CancellationToken.None)).Next).Priority);
	}

	[Fact]
	public async Task A_playlist_job_round_trips_its_playlist_and_lane()
	{
		var playlist = new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos" };
		await _queue.Enqueue(new Job(JobType.SyncPlaylist, playlist), CancellationToken.None);

		var taken = await TakeNext();

		Assert.NotNull(taken);
		Assert.Equal(((PlaylistId?)playlist.Id, JobLane.YouTube), (taken.PlaylistId, taken.Lane));
	}

	[Fact]
	public async Task ReleaseRunning_puts_running_jobs_back_to_be_taken_again_without_counting_the_attempt()
	{
		var job = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(job, CancellationToken.None);
		await TakeNext();

		await _queue.ReleaseRunning(CancellationToken.None);

		Assert.Equal(0, (await _queue.Get(job.Id, CancellationToken.None))!.Attempts);
		var again = await TakeNext();
		Assert.NotNull(again);
		Assert.Equal((job.Id, 1), (again.Id, again.Attempts));
	}

	[Fact]
	public async Task Get_returns_null_for_a_job_that_is_not_stored()
	{
		Assert.Null(await _queue.Get(Guid.NewGuid(), CancellationToken.None));
	}

	[Fact]
	public async Task GetRunning_lists_only_the_jobs_taken_and_not_yet_ended()
	{
		var running = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(running, CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncListenHistory, priority: JobPriority.Bulk), CancellationToken.None);
		await TakeNext();

		Assert.Equal(running.Id, Assert.Single(await _queue.GetRunning(CancellationToken.None)).Id);
	}

	[Fact]
	public async Task GetPending_counts_the_waiting_jobs_of_each_type_and_lists_the_ones_that_run_next()
	{
		var bulk = new Job(JobType.SyncArtistWithDiscography, ArtistId.New(), JobPriority.Bulk);
		var secondBulk = new Job(JobType.SyncArtistWithDiscography, ArtistId.New(), JobPriority.Bulk);
		var requested = new Job(JobType.SyncArtistWithDiscography, ArtistId.New());
		var running = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(running, CancellationToken.None);
		await TakeNext();
		await _queue.Enqueue(bulk, CancellationToken.None);
		await _queue.Enqueue(secondBulk, CancellationToken.None);
		await _queue.Enqueue(requested, CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncListenHistory), CancellationToken.None);

		var pending = await _queue.GetPending(2, CancellationToken.None);

		Assert.Equal([(JobType.SyncArtistWithDiscography, 3), (JobType.SyncListenHistory, 1)], pending.Select(jobs => (jobs.Type, jobs.Count)));
		Assert.Equal([requested.Id, bulk.Id], pending[0].Next.Select(job => job.Id));
	}

	[Fact]
	public async Task GetFailed_lists_failed_jobs_newest_first_up_to_the_limit()
	{
		var first = await Fail(new Job(JobType.SyncArtistWithDiscography, ArtistId.New()));
		var second = await Fail(new Job(JobType.SyncArtistWithDiscography, ArtistId.New()));
		var third = await Fail(new Job(JobType.SyncLibrary));
		await _queue.Enqueue(new Job(JobType.SyncListenHistory), CancellationToken.None);

		Assert.Equal([third.Id, second.Id, first.Id], (await _queue.GetFailed(10, CancellationToken.None)).Select(job => job.Id));
		Assert.Equal([third.Id, second.Id], (await _queue.GetFailed(2, CancellationToken.None)).Select(job => job.Id));
	}

	[Fact]
	public async Task GetFailed_leaves_out_a_failed_job_once_the_same_work_is_queued_again()
	{
		var artistId = ArtistId.New();
		var retried = await Fail(new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk));
		var other = await Fail(new Job(JobType.SyncArtistWithDiscography, ArtistId.New()));

		await _queue.Enqueue(retried.Fresh(), CancellationToken.None);

		Assert.Equal(other.Id, Assert.Single(await _queue.GetFailed(10, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task GetFailed_shows_only_the_latest_failure_of_work_that_failed_again()
	{
		var artistId = ArtistId.New();
		var first = await Fail(new Job(JobType.SyncArtistWithDiscography, artistId));
		var second = await Fail(first.Fresh());

		Assert.Equal(second.Id, Assert.Single(await _queue.GetFailed(10, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task A_fresh_copy_of_a_failed_job_is_taken_as_requested_work_from_its_first_attempt()
	{
		var failed = await Fail(new Job(JobType.SyncArtistWithDiscography, ArtistId.New(), JobPriority.Bulk));

		await _queue.Enqueue(failed.Fresh(), CancellationToken.None);

		var again = await TakeNext();
		Assert.NotNull(again);
		Assert.NotEqual(failed.Id, again.Id);
		Assert.Equal((failed.ArtistId, JobPriority.Requested, 1), (again.ArtistId, again.Priority, again.Attempts));
		Assert.Equal(JobStatus.Failed, (await _queue.Get(failed.Id, CancellationToken.None))!.Status);
	}

	[Fact]
	public async Task GetRecentlyCompleted_lists_only_completed_jobs_that_work_on_everything_newest_first()
	{
		var library = await Complete(new Job(JobType.SyncLibrary));
		await Complete(new Job(JobType.SyncArtistWithDiscography, ArtistId.New()));
		var listenHistory = await Complete(new Job(JobType.SyncListenHistory));
		await Fail(new Job(JobType.SyncPlaylists));
		await _queue.Enqueue(new Job(JobType.SyncAllArtistsWithDiscography), CancellationToken.None);

		Assert.Equal([listenHistory.Id, library.Id], (await _queue.GetRecentlyCompleted(10, CancellationToken.None)).Select(job => job.Id));
		Assert.Equal(listenHistory.Id, Assert.Single(await _queue.GetRecentlyCompleted(1, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task RemoveEndedBefore_removes_completed_and_failed_jobs_that_ended_before_the_time_with_their_attempts()
	{
		var completed = await Complete(new Job(JobType.SyncLibrary));
		var failed = await Fail(new Job(JobType.SyncListenHistory));

		var removed = await _queue.RemoveEndedBefore(Later, CancellationToken.None);

		Assert.Equal(2, removed);
		Assert.Equal(0, StoredJobs());
		Assert.Empty(await _queue.GetAttempts(completed.Id, CancellationToken.None));
		Assert.Empty(await _queue.GetAttempts(failed.Id, CancellationToken.None));
	}

	[Fact]
	public async Task RemoveEndedBefore_keeps_jobs_that_ended_at_or_after_the_time_and_jobs_that_have_not_ended()
	{
		var old = await Complete(new Job(JobType.SyncLibrary));
		var recent = await Complete(new Job(JobType.SyncListenHistory));
		var running = new Job(JobType.SyncPlaylists);
		await _queue.Enqueue(running, CancellationToken.None);
		await TakeNext();
		var waitingToRetry = new Job(JobType.SyncAllArtistsWithDiscography);
		await _queue.Enqueue(waitingToRetry, CancellationToken.None);
		var taken = (await TakeNext())!;
		RetryAt(taken, Later);
		await Save(taken);
		await _queue.Enqueue(new Job(JobType.SyncDueArtistsWithDiscography), CancellationToken.None);

		var removed = await _queue.RemoveEndedBefore(recent.FinishedAt!.Value, CancellationToken.None);

		Assert.Equal(1, removed);
		Assert.Null(await _queue.Get(old.Id, CancellationToken.None));
		Assert.NotNull(await _queue.Get(recent.Id, CancellationToken.None));
		Assert.Single(await _queue.GetAttempts(recent.Id, CancellationToken.None));
		Assert.Equal(4, StoredJobs());
	}

	[Fact]
	public async Task WaitForWork_returns_at_once_when_a_job_was_enqueued_and_otherwise_after_the_given_time()
	{
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncListenHistory), CancellationToken.None);

		await _queue.WaitForWork(TimeSpan.FromMinutes(1), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
		var waiting = _queue.WaitForWork(TimeSpan.FromMilliseconds(50), CancellationToken.None);

		await waiting.WaitAsync(TimeSpan.FromSeconds(5));
	}

	[Fact]
	public async Task WaitForWork_stops_when_cancelled()
	{
		using var cts = new CancellationTokenSource();
		var waiting = _queue.WaitForWork(TimeSpan.FromMinutes(1), cts.Token);

		cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
	}

	[Fact]
	public async Task A_fresh_queue_holds_no_scheduled_runs()
	{
		Assert.Empty(await _queue.GetLastScheduledRuns(CancellationToken.None));
	}

	[Fact]
	public async Task SaveLastScheduledRun_round_trips_the_time_for_each_job_type()
	{
		await _queue.SaveLastScheduledRun(JobType.SyncListenHistory, Morning, CancellationToken.None);
		await _queue.SaveLastScheduledRun(JobType.SyncPlaylists, Morning.AddHours(1), CancellationToken.None);

		var lastRuns = await _queue.GetLastScheduledRuns(CancellationToken.None);

		Assert.Equal(2, lastRuns.Count);
		Assert.Equal(Morning, lastRuns[JobType.SyncListenHistory]);
		Assert.Equal(Morning.AddHours(1), lastRuns[JobType.SyncPlaylists]);
	}

	[Fact]
	public async Task SaveLastScheduledRun_replaces_the_time_already_stored_for_the_job_type()
	{
		await _queue.SaveLastScheduledRun(JobType.SyncListenHistory, Morning, CancellationToken.None);

		await _queue.SaveLastScheduledRun(JobType.SyncListenHistory, Morning.AddHours(1), CancellationToken.None);

		Assert.Equal(Morning.AddHours(1), Assert.Single(await _queue.GetLastScheduledRuns(CancellationToken.None)).Value);
	}

	[Fact]
	public async Task A_job_that_has_not_run_has_no_attempts()
	{
		var job = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(job, CancellationToken.None);

		Assert.Empty(await _queue.GetAttempts(job.Id, CancellationToken.None));
	}

	[Fact]
	public async Task Save_round_trips_the_attempt_with_its_times_outcome_and_errors()
	{
		var started = Morning.UtcDateTime;
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var taken = (await TakeNext())!;
		RetryAt(taken, Later);
		var attempt = new JobAttempt(taken.Id, 1, started, started.AddSeconds(42), JobAttemptOutcome.WillRetry, ["The catalogue could not be read: database is locked", "It said \"no\", twice"]);

		await _queue.Save(taken, attempt, CancellationToken.None);

		var stored = Assert.Single(await _queue.GetAttempts(taken.Id, CancellationToken.None));
		Assert.Equal((taken.Id, 1, started, started.AddSeconds(42), JobAttemptOutcome.WillRetry), (stored.JobId, stored.Number, stored.StartedAt, stored.FinishedAt, stored.Outcome));
		Assert.Equal(DateTimeKind.Utc, stored.StartedAt.Kind);
		Assert.Equal(attempt.Errors, stored.Errors);
	}

	[Fact]
	public async Task GetAttempts_lists_only_that_jobs_attempts_first_to_last()
	{
		var started = Morning.UtcDateTime;
		var other = await Complete(new Job(JobType.SyncListenHistory));
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var taken = (await TakeNext())!;
		await _queue.Save(taken, new JobAttempt(taken.Id, 2, started.AddMinutes(1), started.AddMinutes(2), JobAttemptOutcome.Completed, []), CancellationToken.None);
		await _queue.Save(taken, new JobAttempt(taken.Id, 1, started, started.AddSeconds(5), JobAttemptOutcome.WillRetry, ["not connected"]), CancellationToken.None);

		var attempts = await _queue.GetAttempts(taken.Id, CancellationToken.None);

		Assert.Equal([(1, JobAttemptOutcome.WillRetry), (2, JobAttemptOutcome.Completed)], attempts.Select(attempt => (attempt.Number, attempt.Outcome)));
		Assert.Empty(attempts[1].Errors);
		Assert.Single(await _queue.GetAttempts(other.Id, CancellationToken.None));
	}

	[Fact]
	public async Task Save_replaces_an_attempt_already_stored_under_the_same_number()
	{
		var started = Morning.UtcDateTime;
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var taken = (await TakeNext())!;
		await _queue.Save(taken, new JobAttempt(taken.Id, 1, started, started.AddSeconds(5), JobAttemptOutcome.Interrupted, []), CancellationToken.None);

		await _queue.Save(taken, new JobAttempt(taken.Id, 1, started.AddMinutes(1), started.AddMinutes(2), JobAttemptOutcome.Failed, ["not connected"]), CancellationToken.None);

		var stored = Assert.Single(await _queue.GetAttempts(taken.Id, CancellationToken.None));
		Assert.Equal((started.AddMinutes(1), JobAttemptOutcome.Failed), (stored.StartedAt, stored.Outcome));
		Assert.Equal(["not connected"], stored.Errors);
	}
}
