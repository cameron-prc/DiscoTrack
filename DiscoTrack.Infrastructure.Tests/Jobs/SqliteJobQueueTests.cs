using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Infrastructure.Tests.Sqlite;
using DiscoTrack.Jobs;
using DiscoTrack.Playlists;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Tests.Jobs;

public sealed class SqliteJobQueueTests : IDisposable
{
	private static readonly IReadOnlyCollection<JobLane> NoPauses = [];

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

	[Fact]
	public async Task A_fresh_queue_has_nothing_to_take_and_nothing_due()
	{
		Assert.Null(await TakeNext());
		Assert.Null(await _queue.NextDue(DateTime.UtcNow, CancellationToken.None));
		Assert.Empty(await _queue.GetRecent(10, CancellationToken.None));
	}

	[Fact]
	public async Task TakeNext_returns_the_job_as_enqueued_and_marks_it_running()
	{
		var artistId = ArtistId.New();
		var job = new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk);
		await _queue.Enqueue(job, CancellationToken.None);

		var taken = await TakeNext();

		Assert.NotNull(taken);
		Assert.Equal(job.Id, taken.Id);
		Assert.Equal((JobType.SyncArtistWithDiscography, JobLane.MusicBrainz, JobPriority.Bulk, JobStatus.Running), (taken.Type, taken.Lane, taken.Priority, taken.Status));
		Assert.Equal(artistId, taken.ArtistId);
		Assert.Equal(0, taken.Attempts);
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
		taken.MarkAsStarted();
		taken.MarkForRetry(now.AddMinutes(2), "not connected");
		await _queue.Save(taken, CancellationToken.None);

		Assert.Equal(next.Id, (await _queue.TakeNext(NoPauses, now.AddMinutes(1), CancellationToken.None))!.Id);
		Assert.Null(await _queue.TakeNext(NoPauses, now.AddMinutes(1), CancellationToken.None));
		Assert.Equal(now.AddMinutes(2), await _queue.NextDue(now.AddMinutes(1), CancellationToken.None));

		var again = await _queue.TakeNext(NoPauses, now.AddMinutes(2), CancellationToken.None);

		Assert.NotNull(again);
		Assert.Equal(retried.Id, again.Id);
		Assert.Equal((1, "not connected"), (again.Attempts, again.LastError));
	}

	[Fact]
	public async Task NextDue_ignores_jobs_whose_time_has_already_come()
	{
		var now = DateTime.UtcNow;
		await _queue.Enqueue(new Job(JobType.SyncListenHistory), CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		taken.MarkAsStarted();
		taken.MarkForRetry(now.AddMinutes(2), "not connected");
		await _queue.Save(taken, CancellationToken.None);

		Assert.Null(await _queue.NextDue(now.AddMinutes(2), CancellationToken.None));
	}

	[Fact]
	public async Task Save_stores_how_the_job_ended()
	{
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsStarted();
		taken.MarkAsFailed("the library could not be read");

		await _queue.Save(taken, CancellationToken.None);

		var stored = Assert.Single(await _queue.GetRecent(10, CancellationToken.None));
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

		Assert.Equal(2, (await _queue.GetRecent(10, CancellationToken.None)).Count);

		await TakeNext();
		await TakeNext();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);

		Assert.Equal(2, (await _queue.GetRecent(10, CancellationToken.None)).Count);
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task Enqueue_queues_the_same_type_of_work_for_another_target_and_the_same_work_again_once_it_has_ended()
	{
		var artistId = ArtistId.New();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, ArtistId.New()), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsStarted();
		taken.MarkAsCompleted();
		await _queue.Save(taken, CancellationToken.None);

		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);

		Assert.Equal(3, (await _queue.GetRecent(10, CancellationToken.None)).Count);
	}

	[Fact]
	public async Task Enqueue_raises_the_waiting_job_to_the_higher_priority_and_runs_it_now_when_asked_for_again()
	{
		var now = DateTime.UtcNow;
		var artistId = ArtistId.New();
		var bulk = new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk);
		await _queue.Enqueue(bulk, CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		taken.MarkAsStarted();
		taken.MarkForRetry(now.AddHours(1), "not connected");
		await _queue.Save(taken, CancellationToken.None);

		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);

		var again = await _queue.TakeNext(NoPauses, now, CancellationToken.None);
		Assert.NotNull(again);
		Assert.Equal((bulk.Id, JobPriority.Requested, 1), (again.Id, again.Priority, again.Attempts));
	}

	[Fact]
	public async Task Enqueue_does_not_lower_a_priority_or_cut_a_wait_short_for_work_of_no_higher_priority()
	{
		var now = DateTime.UtcNow;
		var artistId = ArtistId.New();
		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId), CancellationToken.None);
		var taken = (await _queue.TakeNext(NoPauses, now, CancellationToken.None))!;
		taken.MarkAsStarted();
		taken.MarkForRetry(now.AddHours(1), "not connected");
		await _queue.Save(taken, CancellationToken.None);

		await _queue.Enqueue(new Job(JobType.SyncArtistWithDiscography, artistId, JobPriority.Bulk), CancellationToken.None);

		Assert.Null(await _queue.TakeNext(NoPauses, now, CancellationToken.None));
		Assert.Equal(JobPriority.Requested, Assert.Single(await _queue.GetRecent(10, CancellationToken.None)).Priority);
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
	public async Task ReleaseRunning_puts_running_jobs_back_to_be_taken_again()
	{
		var job = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(job, CancellationToken.None);
		await TakeNext();

		await _queue.ReleaseRunning(CancellationToken.None);

		Assert.Equal(job.Id, (await TakeNext())!.Id);
	}

	[Fact]
	public async Task Retry_puts_a_failed_job_back_from_its_first_attempt()
	{
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var taken = (await TakeNext())!;
		taken.MarkAsStarted();
		taken.MarkAsFailed("the library could not be read");
		await _queue.Save(taken, CancellationToken.None);

		await _queue.Retry(taken.Id, CancellationToken.None);

		var again = await TakeNext();
		Assert.NotNull(again);
		Assert.Equal((taken.Id, 0), (again.Id, again.Attempts));
	}

	[Fact]
	public async Task Retry_leaves_a_failed_job_alone_when_the_same_work_is_already_queued_again()
	{
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var failed = (await TakeNext())!;
		failed.MarkAsStarted();
		failed.MarkAsFailed("the library could not be read");
		await _queue.Save(failed, CancellationToken.None);
		var queuedAgain = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(queuedAgain, CancellationToken.None);

		await _queue.Retry(failed.Id, CancellationToken.None);

		Assert.Equal(queuedAgain.Id, (await TakeNext())!.Id);
		Assert.Null(await TakeNext());
	}

	[Fact]
	public async Task GetRecent_lists_the_jobs_changed_most_recently_first_up_to_the_limit()
	{
		var first = new Job(JobType.SyncLibrary);
		var second = new Job(JobType.SyncListenHistory);
		var third = new Job(JobType.SyncAllArtistsWithDiscography);
		await _queue.Enqueue(first, CancellationToken.None);
		await _queue.Enqueue(second, CancellationToken.None);
		await _queue.Enqueue(third, CancellationToken.None);

		var recent = await _queue.GetRecent(2, CancellationToken.None);

		Assert.Equal([third.Id, second.Id], recent.Select(job => job.Id));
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
}
