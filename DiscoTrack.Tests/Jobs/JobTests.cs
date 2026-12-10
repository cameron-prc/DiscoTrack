using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Playlists;

namespace DiscoTrack.Tests.Jobs;

public class JobTests
{
	private static readonly DateTime Now = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);

	// A job as the queue hands it out
	private static Job Running(int attempt = 1)
	{
		var id = Guid.CreateVersion7();

		return new Job(id, attempt == 1 ? id : Guid.CreateVersion7(), JobType.SyncLibrary, JobLane.Local, JobPriority.Bulk, JobStatus.Running, null, attempt, null, [], Now, Now, Now, null);
	}

	[Fact]
	public void A_new_job_is_pending_with_no_start_or_finish()
	{
		var job = new Job(JobType.SyncLibrary);

		Assert.NotEqual(Guid.Empty, job.Id);
		Assert.Equal(JobType.SyncLibrary, job.Type);
		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(job.CreatedAt, job.UpdatedAt);
		Assert.Null(job.StartedAt);
		Assert.Null(job.FinishedAt);
	}

	[Fact]
	public void A_job_for_an_artist_holds_the_artist_id_and_no_album_id()
	{
		var artistId = ArtistId.New();

		var job = new Job(JobType.SyncArtistWithDiscography, artistId);

		Assert.Equal(artistId, job.ArtistId);
		Assert.Null(job.AlbumId);
		Assert.Equal(JobStatus.Pending, job.Status);
	}

	[Fact]
	public void Each_job_gets_its_own_id()
	{
		Assert.NotEqual(new Job(JobType.SyncLibrary).Id, new Job(JobType.SyncLibrary).Id);
	}

	[Fact]
	public void A_new_job_is_requested_work_on_its_first_attempt()
	{
		var job = new Job(JobType.SyncLibrary);

		Assert.Equal(JobPriority.Requested, job.Priority);
		Assert.Equal((job.Id, 1), (job.BaseId, job.Attempt));
		Assert.Null(job.NotBefore);
		Assert.Empty(job.Errors);
		Assert.Null(job.TargetId);
	}

	[Theory]
	[InlineData(JobType.SyncLibrary, JobLane.Local)]
	[InlineData(JobType.SyncAllArtistsWithDiscography, JobLane.Local)]
	[InlineData(JobType.SyncDueArtistsWithDiscography, JobLane.Local)]
	[InlineData(JobType.SyncPlaylists, JobLane.Local)]
	[InlineData(JobType.TrimJobHistory, JobLane.Local)]
	[InlineData(JobType.SyncAlbumWithDiscography, JobLane.MusicBrainz)]
	[InlineData(JobType.SyncArtistWithDiscography, JobLane.MusicBrainz)]
	[InlineData(JobType.SyncListenHistory, JobLane.Spotify)]
	public void A_job_runs_in_the_lane_of_the_provider_it_calls(JobType type, JobLane lane)
	{
		Assert.Equal(lane, new Job(type).Lane);
	}

	[Fact]
	public void A_job_for_a_playlist_runs_in_the_lane_of_the_playlists_provider_and_targets_the_playlist()
	{
		var spotify = new Playlist { ExternalId = new SpotifyPlaylistId("pl-road-trip"), Name = "Road Trip" };
		var youTube = new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos" };

		var job = new Job(JobType.SyncPlaylist, youTube, JobPriority.Bulk);

		Assert.Equal(JobLane.Spotify, new Job(JobType.SyncPlaylist, spotify).Lane);
		Assert.Equal(JobLane.YouTube, job.Lane);
		Assert.Equal(youTube.Id, job.PlaylistId);
		Assert.Equal(youTube.Id.Value, job.TargetId);
		Assert.Equal(JobPriority.Bulk, job.Priority);
	}

	[Fact]
	public void A_failure_that_may_pass_ends_the_job_and_gives_the_next_try_at_the_same_work()
	{
		var job = Running();

		var retry = job.Fail(["not connected"], mayPass: true, Now);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["not connected"], job.Errors);
		Assert.NotNull(job.FinishedAt);
		Assert.NotNull(retry);
		Assert.NotEqual(job.Id, retry.Id);
		Assert.Equal((job.BaseId, 2, JobStatus.Pending), (retry.BaseId, retry.Attempt, retry.Status));
		Assert.Equal((job.Type, job.Lane, job.Priority), (retry.Type, retry.Lane, retry.Priority));
		Assert.Equal(Now + JobRetryPolicy.DelayAfter(1), retry.NotBefore);
		Assert.Empty(retry.Errors);
		Assert.Null(retry.StartedAt);
	}

	[Fact]
	public void The_next_try_works_on_the_same_thing_and_keeps_the_base_id_of_the_first()
	{
		var artistId = ArtistId.New();
		var baseId = Guid.CreateVersion7();
		var job = new Job(Guid.CreateVersion7(), baseId, JobType.SyncArtistWithDiscography, JobLane.MusicBrainz, JobPriority.Bulk, JobStatus.Running, artistId.Value, 3, Now, [], Now, Now, Now, null);

		var retry = job.Fail(["not connected"], mayPass: true, Now);

		Assert.NotNull(retry);
		Assert.Equal((baseId, 4, (ArtistId?)artistId), (retry.BaseId, retry.Attempt, retry.ArtistId));
	}

	[Fact]
	public void The_wait_grows_with_each_failed_attempt()
	{
		var first = Running(attempt: 1).Fail(["not connected"], mayPass: true, Now);
		var second = Running(attempt: 2).Fail(["not connected"], mayPass: true, Now);

		Assert.True(second!.NotBefore > first!.NotBefore);
	}

	[Fact]
	public void A_failure_that_may_pass_is_not_tried_again_once_the_attempts_have_run_out()
	{
		var job = Running(attempt: JobRetryPolicy.MaxAttempts);

		var retry = job.Fail(["not connected"], mayPass: true, Now);

		Assert.Null(retry);
		Assert.Equal(JobStatus.Failed, job.Status);
	}

	[Fact]
	public void A_failure_that_will_not_pass_is_not_tried_again_and_keeps_every_error()
	{
		var job = Running();

		var retry = job.Fail(["The artist is not in the catalogue", "An album could not be saved"], mayPass: false, Now);

		Assert.Null(retry);
		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["The artist is not in the catalogue", "An album could not be saved"], job.Errors);
	}

	[Fact]
	public void A_job_the_app_stopped_fails_saying_so_and_is_tried_again()
	{
		var job = Running();

		var retry = job.FailAsStopped(Now);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal([Job.StoppedError], job.Errors);
		Assert.NotNull(retry);
		Assert.Equal(2, retry.Attempt);
	}

	[Fact]
	public void Completing_ends_the_job_with_no_errors()
	{
		var job = Running(attempt: 2);

		job.MarkAsCompleted();

		Assert.Equal(JobStatus.Completed, job.Status);
		Assert.Empty(job.Errors);
		Assert.NotNull(job.FinishedAt);
	}

	[Fact]
	public void A_stored_job_is_restored_with_the_id_of_what_it_works_on()
	{
		var target = Guid.CreateVersion7();
		var baseId = Guid.CreateVersion7();

		var job = new Job(Guid.CreateVersion7(), baseId, JobType.SyncArtistWithDiscography, JobLane.MusicBrainz, JobPriority.Bulk, JobStatus.Pending, target, 2, Now.AddMinutes(10), ["not connected"], Now, Now.AddMinutes(1), Now, null);

		Assert.Equal(new ArtistId(target), job.ArtistId);
		Assert.Null(job.AlbumId);
		Assert.Null(job.PlaylistId);
		Assert.Equal((baseId, JobLane.MusicBrainz, JobPriority.Bulk, 2), (job.BaseId, job.Lane, job.Priority, job.Attempt));
		Assert.Equal(["not connected"], job.Errors);
		Assert.Equal(Now.AddMinutes(10), job.NotBefore);
	}

	[Fact]
	public void Fresh_gives_the_same_work_as_a_new_requested_job_on_its_first_attempt_and_leaves_the_job_as_it_was()
	{
		var playlist = new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos" };
		var baseId = Guid.CreateVersion7();
		var failed = new Job(Guid.CreateVersion7(), baseId, JobType.SyncPlaylist, JobLane.YouTube, JobPriority.Bulk, JobStatus.Running, playlist.Id.Value, 3, Now, [], Now, Now, Now, null);
		failed.Fail(["YouTube is not connected"], mayPass: false, Now);

		var fresh = failed.Fresh();

		Assert.NotEqual(failed.Id, fresh.Id);
		Assert.Equal((fresh.Id, 1), (fresh.BaseId, fresh.Attempt));
		Assert.Equal((JobType.SyncPlaylist, JobLane.YouTube, (PlaylistId?)playlist.Id), (fresh.Type, fresh.Lane, fresh.PlaylistId));
		Assert.Equal((JobStatus.Pending, JobPriority.Requested), (fresh.Status, fresh.Priority));
		Assert.Empty(fresh.Errors);
		Assert.Null(fresh.StartedAt);
		Assert.Equal((baseId, JobStatus.Failed, JobPriority.Bulk, 3), (failed.BaseId, failed.Status, failed.Priority, failed.Attempt));
		Assert.Equal(["YouTube is not connected"], failed.Errors);
	}
}
