using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Playlists;

namespace DiscoTrack.Tests.Jobs;

public class JobTests
{
	private static readonly DateTime Now = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);

	// A job as the queue hands it out: running, with the attempt counted
	private static Job Running(int attempts = 1, string? lastError = null)
	{
		return new Job(Guid.CreateVersion7(), JobType.SyncLibrary, JobLane.Local, JobPriority.Requested, JobStatus.Running, null, attempts, null, lastError, Now, Now, Now, null);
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
	public void A_new_job_is_requested_work_that_has_not_been_attempted()
	{
		var job = new Job(JobType.SyncLibrary);

		Assert.Equal(JobPriority.Requested, job.Priority);
		Assert.Equal(0, job.Attempts);
		Assert.Null(job.NotBefore);
		Assert.Null(job.LastError);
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
	public void A_failure_that_may_pass_puts_the_job_back_until_its_wait_is_over_with_the_reason_it_failed()
	{
		var job = Running();

		var outcome = job.Fail(["not connected"], mayPass: true, Now);

		Assert.Equal(JobAttemptOutcome.WillRetry, outcome);
		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(Now + JobRetryPolicy.DelayAfter(1), job.NotBefore);
		Assert.Equal("not connected", job.LastError);
		Assert.Equal(1, job.Attempts);
		Assert.Null(job.FinishedAt);
	}

	[Fact]
	public void The_wait_grows_with_each_failed_attempt()
	{
		var first = Running(attempts: 1);
		var second = Running(attempts: 2);

		first.Fail(["not connected"], mayPass: true, Now);
		second.Fail(["not connected"], mayPass: true, Now);

		Assert.True(second.NotBefore > first.NotBefore);
	}

	[Fact]
	public void A_failure_that_may_pass_fails_the_job_once_its_attempts_have_run_out()
	{
		var job = Running(attempts: JobRetryPolicy.MaxAttempts);

		var outcome = job.Fail(["not connected"], mayPass: true, Now);

		Assert.Equal(JobAttemptOutcome.Failed, outcome);
		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Null(job.NotBefore);
		Assert.NotNull(job.FinishedAt);
	}

	[Fact]
	public void A_failure_that_will_not_pass_fails_the_job_at_once_with_every_error()
	{
		var job = Running();

		var outcome = job.Fail(["The artist is not in the catalogue", "An album could not be saved"], mayPass: false, Now);

		Assert.Equal(JobAttemptOutcome.Failed, outcome);
		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal("The artist is not in the catalogue; An album could not be saved", job.LastError);
		Assert.Null(job.NotBefore);
	}

	[Fact]
	public void An_interrupted_job_is_pending_again_as_if_it_had_not_started()
	{
		var job = Running();

		job.MarkAsInterrupted();

		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(0, job.Attempts);
	}

	[Fact]
	public void Completing_clears_the_error_from_an_earlier_attempt()
	{
		var job = Running(attempts: 2, lastError: "not connected");

		job.MarkAsCompleted();

		Assert.Equal(JobStatus.Completed, job.Status);
		Assert.Null(job.LastError);
	}

	[Fact]
	public void A_stored_job_is_restored_with_the_id_of_what_it_works_on()
	{
		var target = Guid.CreateVersion7();
		var created = new DateTime(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);

		var job = new Job(Guid.CreateVersion7(), JobType.SyncArtistWithDiscography, JobLane.MusicBrainz, JobPriority.Bulk, JobStatus.Pending, target, 2, created.AddMinutes(10), "not connected", created, created.AddMinutes(1), created, null);

		Assert.Equal(new ArtistId(target), job.ArtistId);
		Assert.Null(job.AlbumId);
		Assert.Null(job.PlaylistId);
		Assert.Equal((JobLane.MusicBrainz, JobPriority.Bulk, 2, "not connected"), (job.Lane, job.Priority, job.Attempts, job.LastError));
		Assert.Equal(created.AddMinutes(10), job.NotBefore);
	}

	[Fact]
	public void Fresh_gives_the_same_work_as_a_new_requested_job_and_leaves_the_job_as_it_was()
	{
		var playlist = new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos" };
		var failed = new Job(Guid.CreateVersion7(), JobType.SyncPlaylist, JobLane.YouTube, JobPriority.Bulk, JobStatus.Running, playlist.Id.Value, 1, null, null, Now, Now, Now, null);
		failed.Fail(["YouTube is not connected"], mayPass: false, Now);

		var fresh = failed.Fresh();

		Assert.NotEqual(failed.Id, fresh.Id);
		Assert.Equal((JobType.SyncPlaylist, JobLane.YouTube, (PlaylistId?)playlist.Id), (fresh.Type, fresh.Lane, fresh.PlaylistId));
		Assert.Equal((JobStatus.Pending, JobPriority.Requested, 0), (fresh.Status, fresh.Priority, fresh.Attempts));
		Assert.Null(fresh.LastError);
		Assert.Null(fresh.StartedAt);
		Assert.Equal((JobStatus.Failed, JobPriority.Bulk, 1, "YouTube is not connected"), (failed.Status, failed.Priority, failed.Attempts, failed.LastError));
	}
}
