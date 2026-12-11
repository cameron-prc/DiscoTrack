using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class JobRunnerTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<IJobHandler<SyncLibraryRequest>> _handler = new();
	private readonly Mock<IJobHandler<SyncListenHistoryRequest>> _listenHistoryHandler = new();
	private readonly Mock<IJobStore> _jobStore = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly JobSettings _settings = new() { TimeLimit = TimeSpan.Zero };
	private readonly List<Job?> _retries = [];

	public JobRunnerTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_jobStore.Setup(store => store.Save(It.IsAny<Job>(), It.IsAny<Job?>(), It.IsAny<CancellationToken>()))
			.Callback((Job _, Job? retry, CancellationToken _) => _retries.Add(retry))
			.Returns(Task.CompletedTask);
	}

	private JobRunner Runner()
	{
		var handlers = new ServiceCollection()
			.AddJob<SyncLibraryRequest>(JobWorkerName.Local)
			.AddSingleton(_handler.Object)
			.AddJob<SyncListenHistoryRequest>(JobWorkerName.Spotify)
			.AddSingleton(_listenHistoryHandler.Object)
			.BuildServiceProvider();

		return new JobRunner(handlers, handlers.GetServices<JobRegistration>(), _jobStore.Object, _settings, _time.Object, NullLogger<JobRunner>.Instance);
	}

	// A job as the store hands it out
	private static Job Started(JobType type = JobType.SyncLibrary, int attempt = 1)
	{
		var id = Guid.CreateVersion7();
		var startedAt = Now.UtcDateTime;

		return new Job(id, id, type, JobPriority.Requested, JobStatus.Running, "{}", attempt, null, [], startedAt, startedAt, startedAt, null);
	}

	private void HandlerThrows(Exception exception)
	{
		_handler
			.Setup(h => h.Handle(It.IsAny<SyncLibraryRequest>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(exception);
	}

	[Fact]
	public async Task Runs_the_handler_registered_for_the_jobs_type_with_the_job_and_the_token()
	{
		var job = Started(JobType.SyncListenHistory);
		using var cts = new CancellationTokenSource();

		await Runner().Run(job, cts.Token);

		_listenHistoryHandler.Verify(h => h.Handle(new SyncListenHistoryRequest(), cts.Token), Times.Once);
		_handler.Verify(h => h.Handle(It.IsAny<SyncLibraryRequest>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fails_a_job_whose_type_has_no_handler_without_another_try()
	{
		var job = Started(JobType.SyncPlaylists);

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal([$"No handler for SyncPlaylists job {job.Id}"], job.Errors);
		Assert.Null(Assert.Single(_retries));
	}

	[Fact]
	public async Task Completes_the_job_and_stores_it_when_the_handler_succeeds()
	{
		var job = Started();

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Completed, job.Status);
		Assert.NotNull(job.FinishedAt);
		Assert.Empty(job.Errors);
		_jobStore.Verify(store => store.Save(job, null, CancellationToken.None), Times.Once);
	}

	[Fact]
	public async Task Fails_the_job_with_the_message_and_swallows_the_exception_when_the_handler_throws()
	{
		var job = Started();
		HandlerThrows(new InvalidOperationException("database is locked"));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.NotNull(job.FinishedAt);
		Assert.Equal(["database is locked"], job.Errors);
		Assert.Null(Assert.Single(_retries));
	}

	[Fact]
	public async Task Queues_another_try_after_a_wait_when_the_handler_asks_for_one()
	{
		var job = Started();
		HandlerThrows(new JobRetryException("Library sync failed with 1 errors", ["Albums could not be read from the library: not connected"]));

		await Runner().Run(job, CancellationToken.None);

		var retry = Assert.Single(_retries);
		Assert.NotNull(retry);
		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["Albums could not be read from the library: not connected"], job.Errors);
		Assert.Equal((job.BaseId, 2, JobStatus.Pending), (retry.BaseId, retry.Attempt, retry.Status));
		Assert.Equal(Now.UtcDateTime + JobRetryPolicy.DelayAfter(1), retry.NotBefore);
		_jobStore.Verify(store => store.Save(job, retry, CancellationToken.None), Times.Once);
	}

	[Fact]
	public async Task Does_not_queue_another_try_once_the_last_attempt_still_asks_for_one()
	{
		var job = Started(attempt: JobRetryPolicy.MaxAttempts);
		HandlerThrows(new JobRetryException("not connected"));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["not connected"], job.Errors);
		Assert.Null(Assert.Single(_retries));
	}

	[Fact]
	public async Task Fails_the_job_at_once_with_every_error_when_the_handler_fails_for_good()
	{
		var job = Started();
		HandlerThrows(new JobFailedException("Sync failed with 2 errors", ["The artist is not in the catalogue", "An album could not be saved: database is locked"]));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["The artist is not in the catalogue", "An album could not be saved: database is locked"], job.Errors);
		Assert.Null(Assert.Single(_retries));
	}

	[Fact]
	public async Task Fails_the_job_without_another_try_when_the_handler_throws_cancellation_without_the_token_being_cancelled()
	{
		var job = Started();
		HandlerThrows(new OperationCanceledException());

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Null(Assert.Single(_retries));
	}

	[Fact]
	public async Task Fails_a_job_the_app_stopped_part_way_and_queues_another_try_even_though_asked_to_stop()
	{
		var job = Started();
		using var cts = new CancellationTokenSource();
		_handler
			.Setup(h => h.Handle(It.IsAny<SyncLibraryRequest>(), cts.Token))
			.Callback(cts.Cancel)
			.ThrowsAsync(new OperationCanceledException(cts.Token));

		await Runner().Run(job, cts.Token);

		var retry = Assert.Single(_retries);
		Assert.NotNull(retry);
		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal([Job.StoppedError], job.Errors);
		Assert.Equal(2, retry.Attempt);
		_jobStore.Verify(store => store.Save(job, retry, CancellationToken.None), Times.Once);
	}

	[Fact]
	public async Task Stops_a_job_that_runs_past_the_time_limit_and_queues_another_try()
	{
		var job = Started();
		_settings.TimeLimit = TimeSpan.FromMilliseconds(50);
		_handler
			.Setup(h => h.Handle(It.IsAny<SyncLibraryRequest>(), It.IsAny<CancellationToken>()))
			.Returns((SyncLibraryRequest _, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct));

		await Runner().Run(job, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

		var retry = Assert.Single(_retries);
		Assert.NotNull(retry);
		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal(["The job ran longer than 00:00:00.0500000 and was stopped"], job.Errors);
		Assert.Equal(Now.UtcDateTime + JobRetryPolicy.DelayAfter(1), retry.NotBefore);
	}

	[Fact]
	public async Task Lets_a_job_that_ends_within_the_time_limit_complete()
	{
		var job = Started();
		_settings.TimeLimit = TimeSpan.FromMinutes(1);

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Completed, job.Status);
	}

	[Fact]
	public async Task A_job_stopped_by_shut_down_is_not_taken_for_one_that_ran_past_the_time_limit()
	{
		var job = Started();
		using var cts = new CancellationTokenSource();
		_settings.TimeLimit = TimeSpan.FromMinutes(1);
		_handler
			.Setup(h => h.Handle(It.IsAny<SyncLibraryRequest>(), It.IsAny<CancellationToken>()))
			.Returns((SyncLibraryRequest _, CancellationToken ct) =>
			{
				cts.Cancel();

				return Task.FromCanceled(ct);
			});

		await Runner().Run(job, cts.Token);

		Assert.Equal([Job.StoppedError], job.Errors);
	}
}
