using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Playlists;

namespace DiscoTrack.Tests.Jobs;

public class JobTests
{
	private static readonly DateTime Now = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);

	// A job as the store hands it out
	private static Job Running(JobType type = JobType.SyncLibrary, string data = "{}", int attempt = 1, Guid? baseId = null)
	{
		var id = Guid.CreateVersion7();

		return new Job(id, baseId ?? (attempt == 1 ? id : Guid.CreateVersion7()), type, JobPriority.Bulk, JobStatus.Running, data, attempt, null, [], Now, Now, Now, null);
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
	public void A_job_made_from_a_request_is_of_the_requests_type_and_gives_the_request_back()
	{
		var artistId = ArtistId.New();

		var job = new SyncArtistWithDiscographyRequest(artistId).ToJob();

		Assert.Equal(JobType.SyncArtistWithDiscography, job.Type);
		Assert.Equal(new SyncArtistWithDiscographyRequest(artistId), job.Request<SyncArtistWithDiscographyRequest>());
		Assert.Equal(JobStatus.Pending, job.Status);
	}

	[Fact]
	public void A_job_made_from_a_request_with_no_fields_holds_an_empty_object_and_gives_the_request_back()
	{
		var job = new SyncLibraryRequest().ToJob(JobPriority.Scheduled);

		Assert.Equal((JobType.SyncLibrary, JobPriority.Scheduled), (job.Type, job.Priority));
		Assert.Equal("{}", job.Data);
		Assert.Equal(new Job(JobType.SyncLibrary).Data, job.Data);
		Assert.Equal(new SyncLibraryRequest(), job.Request<SyncLibraryRequest>());
		Assert.Equal(new SyncLibraryRequest(), new Job(JobType.SyncLibrary).Request<SyncLibraryRequest>());
	}

	[Fact]
	public void Two_jobs_made_from_equal_requests_hold_the_same_data_and_jobs_made_from_other_requests_do_not()
	{
		var artistId = ArtistId.New();

		Assert.Equal(new SyncArtistWithDiscographyRequest(artistId).ToJob().Data, new SyncArtistWithDiscographyRequest(artistId).ToJob().Data);
		Assert.NotEqual(new SyncArtistWithDiscographyRequest(artistId).ToJob().Data, new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob().Data);
	}

	[Fact]
	public void Reading_a_job_as_the_request_of_another_type_of_job_fails_the_job()
	{
		var job = new SyncArtistWithDiscographyRequest(ArtistId.New()).ToJob();

		Assert.Throws<JobFailedException>(() => job.Request<SyncPlaylistRequest>());
	}

	[Theory]
	[InlineData("")]
	[InlineData("{}")]
	[InlineData("null")]
	[InlineData("not json")]
	public void Reading_a_request_that_is_missing_a_field_or_cannot_be_read_fails_the_job(string data)
	{
		var job = Running(JobType.SyncArtistWithDiscography, data);

		var exception = Assert.Throws<JobFailedException>(() => job.Request<SyncArtistWithDiscographyRequest>());
		Assert.IsNotType<JobRetryException>(exception);
	}

	[Fact]
	public void Something_not_marked_as_a_job_cannot_be_made_into_one()
	{
		Assert.Throws<InvalidOperationException>(() => "sync everything".ToJob());
	}

	[Fact]
	public void Every_job_type_has_one_request_record()
	{
		var types = typeof(Job).Assembly.GetTypes()
			.SelectMany(type => type.GetCustomAttributes(typeof(JobAttribute), false).Cast<JobAttribute>())
			.Select(job => job.Type);

		Assert.Equal(Enum.GetValues<JobType>().Order(), types.Order());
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
		Assert.Equal("{}", job.Data);
	}

	[Fact]
	public void A_job_made_from_a_request_takes_the_priority_given()
	{
		var youTube = new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos" };

		var job = new SyncPlaylistRequest(youTube.Id).ToJob(JobPriority.Bulk);

		Assert.Equal(youTube.Id, job.Request<SyncPlaylistRequest>().PlaylistId);
		Assert.Equal(JobPriority.Bulk, job.Priority);
	}

	[Fact]
	public void Failing_ends_the_job_and_the_next_try_is_a_new_job_for_the_same_work()
	{
		var job = Running();

		job.Fail(["not connected"]);

		var retry = JobRetryPolicy.Retry(job, Now);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["not connected"], job.Errors);
		Assert.NotNull(job.FinishedAt);
		Assert.True(JobRetryPolicy.CanRetry(job));
		Assert.NotEqual(job.Id, retry.Id);
		Assert.Equal((job.BaseId, 2, JobStatus.Pending), (retry.BaseId, retry.Attempt, retry.Status));
		Assert.Equal((job.Type, job.Priority), (retry.Type, retry.Priority));
		Assert.Equal(Now + JobRetryPolicy.DelayAfter(1), retry.NotBefore);
		Assert.Empty(retry.Errors);
		Assert.Null(retry.StartedAt);
	}

	[Fact]
	public void The_next_try_is_the_same_work_and_keeps_the_base_id_of_the_first()
	{
		var artistId = ArtistId.New();
		var baseId = Guid.CreateVersion7();
		var job = Running(JobType.SyncArtistWithDiscography, new SyncArtistWithDiscographyRequest(artistId).ToJob().Data, attempt: 3, baseId);

		job.Fail(["not connected"]);

		var retry = JobRetryPolicy.Retry(job, Now);

		Assert.Equal((baseId, 4, artistId), (retry.BaseId, retry.Attempt, retry.Request<SyncArtistWithDiscographyRequest>().ArtistId));
	}

	[Fact]
	public void The_wait_grows_with_each_failed_attempt()
	{
		var firstAttempt = Running(attempt: 1);
		var secondAttempt = Running(attempt: 2);
		firstAttempt.Fail(["not connected"]);
		secondAttempt.Fail(["not connected"]);

		Assert.True(JobRetryPolicy.Retry(secondAttempt, Now).NotBefore > JobRetryPolicy.Retry(firstAttempt, Now).NotBefore);
	}

	[Fact]
	public void A_failed_job_cannot_be_retried_once_the_attempts_have_run_out()
	{
		var job = Running(attempt: JobRetryPolicy.MaxAttempts);

		job.Fail(["not connected"]);

		Assert.False(JobRetryPolicy.CanRetry(job));
		Assert.Throws<InvalidOperationException>(() => JobRetryPolicy.Retry(job, Now));
		Assert.Equal(JobStatus.Failed, job.Status);
	}

	[Fact]
	public void A_job_that_has_not_failed_cannot_be_retried()
	{
		var running = Running();
		var completed = Running();
		completed.MarkAsCompleted();

		Assert.All([new Job(JobType.SyncLibrary), running, completed], job =>
		{
			Assert.False(JobRetryPolicy.CanRetry(job));
			Assert.Throws<InvalidOperationException>(() => JobRetryPolicy.Retry(job, Now));
		});
	}

	[Fact]
	public void Failing_keeps_every_error()
	{
		var job = Running();

		job.Fail(["The artist is not in the catalogue", "An album could not be saved"]);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["The artist is not in the catalogue", "An album could not be saved"], job.Errors);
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
	public void A_stored_job_is_restored_as_it_was_with_its_request()
	{
		var artistId = ArtistId.New();
		var baseId = Guid.CreateVersion7();

		var job = new Job(Guid.CreateVersion7(), baseId, JobType.SyncArtistWithDiscography, JobPriority.Bulk, JobStatus.Pending, new SyncArtistWithDiscographyRequest(artistId).ToJob().Data, 2, Now.AddMinutes(10), ["not connected"], Now, Now.AddMinutes(1), Now, null);

		Assert.Equal(artistId, job.Request<SyncArtistWithDiscographyRequest>().ArtistId);
		Assert.Equal((baseId, JobPriority.Bulk, 2), (job.BaseId, job.Priority, job.Attempt));
		Assert.Equal(["not connected"], job.Errors);
		Assert.Equal(Now.AddMinutes(10), job.NotBefore);
	}
}
