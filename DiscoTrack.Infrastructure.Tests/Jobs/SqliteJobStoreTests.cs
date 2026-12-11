using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Infrastructure.Tests.Sqlite;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Playlists;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Tests.Jobs;

public sealed class SqliteJobStoreTests : IDisposable
{
	private static readonly IReadOnlyCollection<JobType> AllTypes = Enum.GetValues<JobType>();
	private static readonly DateTimeOffset Morning = new(2026, 12, 4, 9, 0, 0, 123, TimeSpan.Zero);

	private readonly TestDatabase _db = new();
	private readonly SqliteJobStore _store;

	public SqliteJobStoreTests()
	{
		Migrator.Migrate(_db.ConnectionString);
		_store = new SqliteJobStore(Options.Create(new SqliteOptions { ConnectionString = _db.ConnectionString }));
	}

	public void Dispose()
	{
		_db.Dispose();
	}

	private static DateTime Later
	{
		get { return DateTime.UtcNow.AddMinutes(1); }
	}

	// With no types given, takes a job of any type
	private Task<Job?> TakeNext(params JobType[] types)
	{
		return _store.TakeNext(types.Length == 0 ? AllTypes : types, Later, CancellationToken.None);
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
		return _store.Save(job, null, CancellationToken.None);
	}

	// Fails the job for a reason that may pass and stores it, so another try waits until the given time
	private async Task<Job> RetryAt(Job job, DateTime notBefore)
	{
		job.Fail(["not connected"]);
		var retry = JobRetryPolicy.Retry(job, notBefore - JobRetryPolicy.DelayAfter(job.Attempt));
		await _store.Save(job, retry, CancellationToken.None);

		return retry;
	}

	private async Task<Job> Fail(Job job)
	{
		await _store.Enqueue(job, CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.Fail(["not connected"]);
		await Save(taken);

		return taken;
	}

	private async Task<Job> Complete(Job job)
	{
		await _store.Enqueue(job, CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsCompleted();
		await Save(taken);

		return taken;
	}

	[Fact]
	public async Task A_fresh_store_has_nothing_to_take_and_nothing_due()
	{
		Assert.Null(await TakeNext());
		Assert.Null(await _store.NextDue(AllTypes, DateTime.UtcNow, CancellationToken.None));
		Assert.Equal(0, StoredJobs());
		Assert.Empty(await _store.GetRunning(CancellationToken.None));
		Assert.Empty(await _store.GetPending(5, CancellationToken.None));
		Assert.Empty(await _store.GetFailed(10, CancellationToken.None));
		Assert.Empty(await _store.GetRecentlyCompleted(10, CancellationToken.None));
	}

	[Fact]
	public async Task TakeNext_returns_the_job_as_enqueued_and_marks_it_running()
	{
		var artistId = ArtistId.New();
		var job = new SyncArtistWithDiscographyRequest(artistId).ToJob(JobPriority.Bulk);
		await _store.Enqueue(job, CancellationToken.None);

		var taken = await TakeNext();

		Assert.NotNull(taken);
		Assert.Equal(job.Id, taken.Id);
		Assert.Equal((JobType.SyncArtistWithDiscography, JobPriority.Bulk, JobStatus.Running), (taken.Type, taken.Priority, taken.Status));
		Assert.Equal(artistId, taken.Request<SyncArtistWithDiscographyRequest>().ArtistId);
		Assert.Equal((job.Id, 1), (taken.BaseId, taken.Attempt));
		Assert.Equal(job.CreatedAt, taken.CreatedAt);
		Assert.NotNull(taken.StartedAt);
	}

	[Fact]
	public async Task TakeNext_does_not_return_a_job_twice()
	{
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);

		Assert.NotNull(await TakeNext());
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task TakeNext_takes_jobs_of_one_priority_oldest_first()
	{
		var first = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob();
		var second = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob();
		await _store.Enqueue(first, CancellationToken.None);
		await _store.Enqueue(second, CancellationToken.None);

		Assert.Equal(first.Id, (await TakeNext())!.Id);
		Assert.Equal(second.Id, (await TakeNext())!.Id);
	}

	[Fact]
	public async Task TakeNext_takes_a_higher_priority_job_ahead_of_older_lower_priority_ones()
	{
		var bulk = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob(JobPriority.Bulk);
		var scheduled = new Job(JobType.SyncListenHistory, priority: JobPriority.Scheduled);
		var requested = new SyncAlbumWithDiscographyRequest(AlbumId.New()).ToJob();
		await _store.Enqueue(bulk, CancellationToken.None);
		await _store.Enqueue(scheduled, CancellationToken.None);
		await _store.Enqueue(requested, CancellationToken.None);

		Assert.Equal(requested.Id, (await TakeNext())!.Id);
		Assert.Equal(scheduled.Id, (await TakeNext())!.Id);
		Assert.Equal(bulk.Id, (await TakeNext())!.Id);
	}

	[Fact]
	public async Task TakeNext_takes_only_jobs_of_the_given_types_however_high_the_priority_of_the_others()
	{
		var musicBrainz = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob();
		var spotify = new Job(JobType.SyncListenHistory, priority: JobPriority.Bulk);
		await _store.Enqueue(musicBrainz, CancellationToken.None);
		await _store.Enqueue(spotify, CancellationToken.None);

		Assert.Equal(spotify.Id, (await TakeNext(JobType.SyncListenHistory, JobType.SyncPlaylist))!.Id);
		Assert.Null(await TakeNext(JobType.SyncListenHistory, JobType.SyncPlaylist));
		Assert.Equal(musicBrainz.Id, (await TakeNext(JobType.SyncArtistWithDiscography))!.Id);
	}

	[Fact]
	public async Task Another_try_at_failed_work_is_not_taken_until_its_time_and_does_not_hold_up_the_next_job()
	{
		var now = DateTime.UtcNow;
		var retried = new Job(JobType.SyncListenHistory);
		var next = new Job(JobType.SyncLibrary, priority: JobPriority.Bulk);
		await _store.Enqueue(retried, CancellationToken.None);
		await _store.Enqueue(next, CancellationToken.None);
		var taken = (await _store.TakeNext(AllTypes, now, CancellationToken.None))!;
		await RetryAt(taken, now.AddMinutes(2));

		Assert.Equal(next.Id, (await _store.TakeNext(AllTypes, now.AddMinutes(1), CancellationToken.None))!.Id);
		Assert.Null(await _store.TakeNext(AllTypes, now.AddMinutes(1), CancellationToken.None));
		Assert.Equal(now.AddMinutes(2), await _store.NextDue(AllTypes, now.AddMinutes(1), CancellationToken.None));
		Assert.Null(await _store.NextDue([JobType.SyncLibrary], now.AddMinutes(1), CancellationToken.None));

		var again = await _store.TakeNext(AllTypes, now.AddMinutes(2), CancellationToken.None);

		Assert.NotNull(again);
		Assert.NotEqual(retried.Id, again.Id);
		Assert.Equal((retried.Id, 2), (again.BaseId, again.Attempt));
		Assert.Equal(["not connected"], (await _store.Get(retried.Id, CancellationToken.None))!.Errors);
	}

	[Fact]
	public async Task NextDue_ignores_jobs_whose_time_has_already_come()
	{
		var now = DateTime.UtcNow;
		await _store.Enqueue(new SyncListenHistoryRequest(), CancellationToken.None);
		var taken = (await _store.TakeNext(AllTypes, now, CancellationToken.None))!;
		await RetryAt(taken, now.AddMinutes(2));

		Assert.Null(await _store.NextDue(AllTypes, now.AddMinutes(2), CancellationToken.None));
	}

	[Fact]
	public async Task Save_stores_how_the_job_ended()
	{
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.Fail(["the library could not be read"]);

		await Save(taken);

		var stored = await _store.Get(taken.Id, CancellationToken.None);
		Assert.NotNull(stored);
		Assert.Equal((JobStatus.Failed, 1), (stored.Status, stored.Attempt));
		Assert.Equal(["the library could not be read"], stored.Errors);
		Assert.Equal(taken.FinishedAt, stored.FinishedAt);
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task Enqueue_does_not_queue_the_same_work_twice_while_it_is_pending_or_running()
	{
		var artistId = ArtistId.New();
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);

		Assert.Equal(2, StoredJobs());

		await TakeNext();
		await TakeNext();
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);

		Assert.Equal(2, StoredJobs());
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task Enqueue_queues_the_same_type_of_work_for_another_target_and_the_same_work_again_once_it_has_ended()
	{
		var artistId = ArtistId.New();
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(ArtistId.New()), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsCompleted();
		await Save(taken);

		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);

		Assert.Equal(3, StoredJobs());
	}

	[Fact]
	public async Task Enqueue_raises_the_waiting_job_to_the_higher_priority_and_runs_it_now_when_asked_for_again()
	{
		var now = DateTime.UtcNow;
		var artistId = ArtistId.New();
		var bulk = new SyncArtistWithDiscographyRequest(artistId).ToJob(JobPriority.Bulk);
		await _store.Enqueue(bulk, CancellationToken.None);
		var taken = (await _store.TakeNext(AllTypes, now, CancellationToken.None))!;
		await RetryAt(taken, now.AddHours(1));

		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);

		var again = await _store.TakeNext(AllTypes, now, CancellationToken.None);
		Assert.NotNull(again);
		Assert.Equal((bulk.Id, JobPriority.Requested, 2), (again.BaseId, again.Priority, again.Attempt));
	}

	[Fact]
	public async Task Enqueue_does_not_lower_a_priority_or_cut_a_wait_short_for_work_of_no_higher_priority()
	{
		var now = DateTime.UtcNow;
		var artistId = ArtistId.New();
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);
		var taken = (await _store.TakeNext(AllTypes, now, CancellationToken.None))!;
		await RetryAt(taken, now.AddHours(1));

		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), JobPriority.Bulk, CancellationToken.None);

		Assert.Null(await _store.TakeNext(AllTypes, now, CancellationToken.None));
		Assert.Equal(JobPriority.Requested, Assert.Single(Assert.Single(await _store.GetPending(5, CancellationToken.None)).Next).Priority);
	}

	[Fact]
	public async Task A_playlist_job_round_trips_its_playlist()
	{
		var playlist = new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos" };
		await _store.Enqueue(new SyncPlaylistRequest(playlist.Id), CancellationToken.None);

		var taken = await TakeNext();

		Assert.NotNull(taken);
		Assert.Equal(playlist.Id, taken.Request<SyncPlaylistRequest>().PlaylistId);
	}

	[Fact]
	public async Task Save_queues_the_next_try_with_the_priority_the_job_was_raised_to_while_it_ran()
	{
		var artistId = ArtistId.New();
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), JobPriority.Bulk, CancellationToken.None);
		var taken = (await TakeNext())!;
		await _store.Enqueue(new SyncArtistWithDiscographyRequest(artistId), CancellationToken.None);

		var retry = await RetryAt(taken, DateTime.UtcNow);

		var again = await TakeNext();
		Assert.NotNull(again);
		Assert.Equal((retry.Id, JobPriority.Requested), (again.Id, again.Priority));
		Assert.Equal(2, StoredJobs());
	}

	[Fact]
	public async Task Get_returns_null_for_a_job_that_is_not_stored()
	{
		Assert.Null(await _store.Get(Guid.NewGuid(), CancellationToken.None));
	}

	[Fact]
	public async Task GetRunning_lists_only_the_jobs_taken_and_not_yet_ended()
	{
		var running = new Job(JobType.SyncLibrary);
		await _store.Enqueue(running, CancellationToken.None);
		await _store.Enqueue(new SyncListenHistoryRequest(), JobPriority.Bulk, CancellationToken.None);
		await TakeNext();

		Assert.Equal(running.Id, Assert.Single(await _store.GetRunning(CancellationToken.None)).Id);
	}

	[Fact]
	public async Task GetPending_counts_the_waiting_jobs_of_each_type_and_lists_the_ones_that_run_next()
	{
		var bulk = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob(JobPriority.Bulk);
		var secondBulk = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob(JobPriority.Bulk);
		var requested = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob();
		var running = new Job(JobType.SyncLibrary);
		await _store.Enqueue(running, CancellationToken.None);
		await TakeNext();
		await _store.Enqueue(bulk, CancellationToken.None);
		await _store.Enqueue(secondBulk, CancellationToken.None);
		await _store.Enqueue(requested, CancellationToken.None);
		await _store.Enqueue(new SyncListenHistoryRequest(), CancellationToken.None);

		var pending = await _store.GetPending(2, CancellationToken.None);

		Assert.Equal([(JobType.SyncArtistWithDiscography, 3), (JobType.SyncListenHistory, 1)], pending.Select(jobs => (jobs.Type, jobs.Count)));
		Assert.Equal([requested.Id, bulk.Id], pending[0].Next.Select(job => job.Id));
	}

	[Fact]
	public async Task GetFailed_lists_failed_jobs_newest_first_up_to_the_limit()
	{
		var first = await Fail(new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob());
		var second = await Fail(new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob());
		var third = await Fail(new Job(JobType.SyncLibrary));
		await _store.Enqueue(new SyncListenHistoryRequest(), CancellationToken.None);

		Assert.Equal([third.Id, second.Id, first.Id], (await _store.GetFailed(10, CancellationToken.None)).Select(job => job.Id));
		Assert.Equal([third.Id, second.Id], (await _store.GetFailed(2, CancellationToken.None)).Select(job => job.Id));
	}

	[Fact]
	public async Task GetFailed_leaves_out_a_failed_job_once_the_same_work_is_queued_again()
	{
		var artistId = ArtistId.New();
		var retried = await Fail(new SyncArtistWithDiscographyRequest(artistId).ToJob(JobPriority.Bulk));
		var other = await Fail(new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob());

		await _store.Enqueue(new Job(retried.Type, retried.Data), CancellationToken.None);

		Assert.Equal(other.Id, Assert.Single(await _store.GetFailed(10, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task GetFailed_shows_only_the_latest_failure_of_work_that_failed_again()
	{
		var artistId = ArtistId.New();
		var first = await Fail(new SyncArtistWithDiscographyRequest(artistId).ToJob());
		var second = await Fail(new Job(first.Type, first.Data));

		Assert.Equal(second.Id, Assert.Single(await _store.GetFailed(10, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task A_fresh_copy_of_a_failed_job_is_taken_as_requested_work_from_its_first_attempt()
	{
		var failed = await Fail(new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob(JobPriority.Bulk));

		await _store.Enqueue(new Job(failed.Type, failed.Data), CancellationToken.None);

		var again = await TakeNext();
		Assert.NotNull(again);
		Assert.NotEqual(failed.Id, again.Id);
		Assert.Equal((failed.Data, JobPriority.Requested, 1), (again.Data, again.Priority, again.Attempt));
		Assert.Equal(again.Id, again.BaseId);
		Assert.Equal(JobStatus.Failed, (await _store.Get(failed.Id, CancellationToken.None))!.Status);
	}

	[Fact]
	public async Task GetRecentlyCompleted_lists_only_completed_jobs_that_work_on_everything_newest_first()
	{
		var library = await Complete(new Job(JobType.SyncLibrary));
		await Complete(new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob());
		var listenHistory = await Complete(new Job(JobType.SyncListenHistory));
		await Fail(new Job(JobType.SyncPlaylists));
		await _store.Enqueue(new SyncAllArtistsWithDiscographyRequest(), CancellationToken.None);

		Assert.Equal([listenHistory.Id, library.Id], (await _store.GetRecentlyCompleted(10, CancellationToken.None)).Select(job => job.Id));
		Assert.Equal(listenHistory.Id, Assert.Single(await _store.GetRecentlyCompleted(1, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task RemoveEndedBefore_removes_completed_and_failed_jobs_that_ended_before_the_time()
	{
		var completed = await Complete(new Job(JobType.SyncLibrary));
		var failed = await Fail(new Job(JobType.SyncListenHistory));

		var removed = await _store.RemoveEndedBefore(Later, CancellationToken.None);

		Assert.Equal(2, removed);
		Assert.Equal(0, StoredJobs());
		Assert.Null(await _store.Get(completed.Id, CancellationToken.None));
		Assert.Null(await _store.Get(failed.Id, CancellationToken.None));
	}

	[Fact]
	public async Task RemoveEndedBefore_keeps_jobs_that_ended_at_or_after_the_time_and_jobs_that_have_not_ended()
	{
		var old = await Complete(new Job(JobType.SyncLibrary));
		var recent = await Complete(new Job(JobType.SyncListenHistory));
		var running = new Job(JobType.SyncPlaylists);
		await _store.Enqueue(running, CancellationToken.None);
		await TakeNext();
		var waitingToRetry = new Job(JobType.SyncAllArtistsWithDiscography);
		await _store.Enqueue(waitingToRetry, CancellationToken.None);
		var taken = (await TakeNext())!;
		await RetryAt(taken, Later);
		await _store.Enqueue(new SyncDueArtistsWithDiscographyRequest(), CancellationToken.None);

		var removed = await _store.RemoveEndedBefore(recent.FinishedAt!.Value, CancellationToken.None);

		Assert.Equal(1, removed);
		Assert.Null(await _store.Get(old.Id, CancellationToken.None));
		Assert.NotNull(await _store.Get(recent.Id, CancellationToken.None));
		Assert.Equal(5, StoredJobs());
	}

	[Fact]
	public async Task WaitForWork_returns_at_once_when_work_was_added_after_the_count_was_read()
	{
		var seen = _store.WorkAdded;
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);

		await _store.WaitForWork(seen, TimeSpan.FromMinutes(1), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
	}

	[Fact]
	public async Task WaitForWork_wakes_everyone_waiting_when_work_is_added()
	{
		var seen = _store.WorkAdded;
		var first = _store.WaitForWork(seen, TimeSpan.FromMinutes(1), CancellationToken.None);
		var second = _store.WaitForWork(seen, TimeSpan.FromMinutes(1), CancellationToken.None);

		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);

		await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
	}

	[Fact]
	public async Task WaitForWork_returns_after_the_given_time_when_no_work_is_added()
	{
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);

		await _store.WaitForWork(_store.WorkAdded, TimeSpan.FromMilliseconds(50), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
	}

	[Fact]
	public async Task WaitForWork_wakes_when_another_try_at_failed_work_is_queued()
	{
		await _store.Enqueue(new SyncLibraryRequest(), CancellationToken.None);
		var taken = (await TakeNext())!;
		var waiting = _store.WaitForWork(_store.WorkAdded, TimeSpan.FromMinutes(1), CancellationToken.None);

		await RetryAt(taken, Later);

		await waiting.WaitAsync(TimeSpan.FromSeconds(5));
	}

	[Fact]
	public async Task WaitForWork_stops_when_cancelled()
	{
		using var cts = new CancellationTokenSource();
		var waiting = _store.WaitForWork(_store.WorkAdded, TimeSpan.FromMinutes(1), cts.Token);

		cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
	}

	[Fact]
	public async Task A_fresh_store_holds_no_scheduled_runs()
	{
		Assert.Empty(await _store.GetLastScheduledRuns(CancellationToken.None));
	}

	[Fact]
	public async Task SaveLastScheduledRun_round_trips_the_time_for_each_job_type()
	{
		await _store.SaveLastScheduledRun(JobType.SyncListenHistory, Morning, CancellationToken.None);
		await _store.SaveLastScheduledRun(JobType.SyncPlaylists, Morning.AddHours(1), CancellationToken.None);

		var lastRuns = await _store.GetLastScheduledRuns(CancellationToken.None);

		Assert.Equal(2, lastRuns.Count);
		Assert.Equal(Morning, lastRuns[JobType.SyncListenHistory]);
		Assert.Equal(Morning.AddHours(1), lastRuns[JobType.SyncPlaylists]);
	}

	[Fact]
	public async Task SaveLastScheduledRun_replaces_the_time_already_stored_for_the_job_type()
	{
		await _store.SaveLastScheduledRun(JobType.SyncListenHistory, Morning, CancellationToken.None);

		await _store.SaveLastScheduledRun(JobType.SyncListenHistory, Morning.AddHours(1), CancellationToken.None);

		Assert.Equal(Morning.AddHours(1), Assert.Single(await _store.GetLastScheduledRuns(CancellationToken.None)).Value);
	}

	[Fact]
	public async Task GetRuns_lists_every_try_at_the_work_first_to_last_with_what_went_wrong()
	{
		var other = await Complete(new Job(JobType.SyncListenHistory));
		var job = new Job(JobType.SyncLibrary);
		await _store.Enqueue(job, CancellationToken.None);
		var first = (await TakeNext())!;
		first.Fail(["The catalogue could not be read: database is locked", "It said \"no\", twice"]);
		var retry = JobRetryPolicy.Retry(first, DateTime.UtcNow.AddHours(-1));
		await _store.Save(first, retry, CancellationToken.None);
		var second = (await TakeNext())!;
		second.MarkAsCompleted();
		await Save(second);

		var runs = await _store.GetRuns(job.Id, CancellationToken.None);

		Assert.Equal([(job.Id, 1, JobStatus.Failed), (retry.Id, 2, JobStatus.Completed)], runs.Select(run => (run.Id, run.Attempt, run.Status)));
		Assert.Equal(["The catalogue could not be read: database is locked", "It said \"no\", twice"], runs[0].Errors);
		Assert.Empty(runs[1].Errors);
		Assert.Equal(retry.NotBefore, runs[1].NotBefore);
		Assert.Equal(other.Id, Assert.Single(await _store.GetRuns(other.Id, CancellationToken.None)).Id);
	}

	[Fact]
	public async Task GetRuns_is_empty_for_work_that_is_not_stored()
	{
		Assert.Empty(await _store.GetRuns(Guid.NewGuid(), CancellationToken.None));
	}
}
