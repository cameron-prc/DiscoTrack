using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class JobRunnerTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<IJobHandler> _handler = new();
	private readonly Mock<IJobHandler> _listenHistoryHandler = new();
	private readonly Mock<IJobQueue> _jobQueue = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly JobSettings _settings = new() { TimeLimit = TimeSpan.Zero };
	private readonly List<JobAttempt> _recorded = [];

	public JobRunnerTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_jobQueue.Setup(queue => queue.Save(It.IsAny<Job>(), It.IsAny<JobAttempt>(), It.IsAny<CancellationToken>()))
			.Callback((Job _, JobAttempt attempt, CancellationToken _) => _recorded.Add(attempt))
			.Returns(Task.CompletedTask);
	}

	private JobRunner Runner()
	{
		var handlers = new ServiceCollection()
			.AddKeyedSingleton(JobType.SyncLibrary, _handler.Object)
			.AddKeyedSingleton(JobType.SyncListenHistory, _listenHistoryHandler.Object)
			.BuildServiceProvider();

		return new JobRunner(handlers, _jobQueue.Object, _settings, _time.Object, NullLogger<JobRunner>.Instance);
	}

	// A job as the queue hands it out: running, with the attempt counted
	private static Job Started(JobType type = JobType.SyncLibrary, int attempts = 1)
	{
		var startedAt = Now.UtcDateTime;

		return new Job(Guid.CreateVersion7(), type, JobLanes.For(type), JobPriority.Requested, JobStatus.Running, null, attempts, null, null, startedAt, startedAt, startedAt, null);
	}

	private void HandlerThrows(Exception exception)
	{
		_handler
			.Setup(h => h.Execute(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(exception);
	}

	[Fact]
	public async Task Runs_the_handler_registered_for_the_jobs_type_with_the_job_and_the_token()
	{
		var job = Started(JobType.SyncListenHistory);
		using var cts = new CancellationTokenSource();

		await Runner().Run(job, cts.Token);

		_listenHistoryHandler.Verify(h => h.Execute(job, cts.Token), Times.Once);
		_handler.Verify(h => h.Execute(It.IsAny<Job>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fails_a_job_whose_type_has_no_handler()
	{
		var job = Started(JobType.SyncPlaylists);

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal($"No handler for SyncPlaylists job {job.Id}", job.LastError);
	}

	[Fact]
	public async Task Completes_the_job_when_the_handler_succeeds()
	{
		var job = Started();

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Completed, job.Status);
		Assert.NotNull(job.FinishedAt);
	}

	[Fact]
	public async Task Fails_the_job_and_swallows_the_exception_when_the_handler_throws()
	{
		var job = Started();
		HandlerThrows(new InvalidOperationException("boom"));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.NotNull(job.FinishedAt);
	}

	[Fact]
	public async Task Puts_the_job_back_without_counting_the_attempt_when_the_token_is_cancelled_during_the_handler()
	{
		var job = Started();
		using var cts = new CancellationTokenSource();
		_handler
			.Setup(h => h.Execute(job, cts.Token))
			.Callback(cts.Cancel)
			.ThrowsAsync(new OperationCanceledException(cts.Token));

		await Runner().Run(job, cts.Token);

		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(0, job.Attempts);
		Assert.Null(job.NotBefore);
	}

	[Fact]
	public async Task Puts_the_job_back_to_run_later_when_the_handler_asks_for_another_try()
	{
		var job = Started();
		HandlerThrows(new JobRetryException("Library sync failed with 1 errors"));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Pending, job.Status);
		Assert.Equal(1, job.Attempts);
		Assert.Equal(Now.UtcDateTime + JobRetryPolicy.DelayAfter(1), job.NotBefore);
		Assert.Equal("Library sync failed with 1 errors", job.LastError);
	}

	[Fact]
	public async Task Fails_the_job_once_the_last_attempt_still_asks_for_another_try()
	{
		var job = Started(attempts: JobRetryPolicy.MaxAttempts);
		HandlerThrows(new JobRetryException("not connected"));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal("not connected", job.LastError);
		Assert.Equal(JobAttemptOutcome.Failed, Assert.Single(_recorded).Outcome);
	}

	[Fact]
	public async Task Fails_the_job_at_once_with_the_reason_when_the_handler_fails_for_good()
	{
		var job = Started();
		HandlerThrows(new JobFailedException("the album is not in the catalogue"));

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
		Assert.Equal("the album is not in the catalogue", job.LastError);
		Assert.Null(job.NotBefore);
	}

	[Fact]
	public async Task Fails_the_job_when_the_handler_throws_cancellation_without_the_token_being_cancelled()
	{
		var job = Started();
		HandlerThrows(new OperationCanceledException());

		await Runner().Run(job, CancellationToken.None);

		Assert.Equal(JobStatus.Failed, job.Status);
	}

	[Fact]
	public async Task Stores_how_the_job_ended_with_the_attempt_even_when_asked_to_stop()
	{
		var job = Started();
		using var cts = new CancellationTokenSource();
		_handler
			.Setup(h => h.Execute(job, cts.Token))
			.Callback(cts.Cancel)
			.ThrowsAsync(new OperationCanceledException(cts.Token));

		await Runner().Run(job, cts.Token);

		_jobQueue.Verify(queue => queue.Save(job, It.IsAny<JobAttempt>(), CancellationToken.None), Times.Once);
	}

	[Fact]
	public async Task Records_a_completed_attempt_with_its_times_and_no_errors()
	{
		var job = Started();

		await Runner().Run(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal((job.Id, 1, JobAttemptOutcome.Completed), (attempt.JobId, attempt.Number, attempt.Outcome));
		Assert.Equal((job.StartedAt, job.FinishedAt), (attempt.StartedAt, attempt.FinishedAt));
		Assert.Empty(attempt.Errors);
	}

	[Fact]
	public async Task Records_each_error_of_an_attempt_that_failed_for_good()
	{
		var job = Started();
		HandlerThrows(new JobFailedException("Sync failed with 2 errors", ["The artist is not in the catalogue", "An album could not be saved: database is locked"]));

		await Runner().Run(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal((1, JobAttemptOutcome.Failed), (attempt.Number, attempt.Outcome));
		Assert.Equal(["The artist is not in the catalogue", "An album could not be saved: database is locked"], attempt.Errors);
		Assert.Equal("The artist is not in the catalogue; An album could not be saved: database is locked", job.LastError);
	}

	[Fact]
	public async Task Records_an_attempt_that_will_be_tried_again_under_the_jobs_attempt_number()
	{
		var job = Started(attempts: 2);
		HandlerThrows(new JobRetryException("Library sync failed with 1 errors", ["Albums could not be read from the library: not connected"]));

		await Runner().Run(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal((2, JobAttemptOutcome.WillRetry), (attempt.Number, attempt.Outcome));
		Assert.Equal(["Albums could not be read from the library: not connected"], attempt.Errors);
	}

	[Fact]
	public async Task Records_the_message_of_an_unexpected_exception_as_the_attempts_error()
	{
		var job = Started();
		HandlerThrows(new InvalidOperationException("database is locked"));

		await Runner().Run(job, CancellationToken.None);

		var attempt = Assert.Single(_recorded);
		Assert.Equal(JobAttemptOutcome.Failed, attempt.Outcome);
		Assert.Equal(["database is locked"], attempt.Errors);
	}

	[Fact]
	public async Task Records_an_attempt_stopped_part_way_under_the_number_the_next_attempt_takes()
	{
		var job = Started();
		using var cts = new CancellationTokenSource();
		_handler
			.Setup(h => h.Execute(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Returns(() =>
			{
				cts.Cancel();

				return Task.FromCanceled(cts.Token);
			});

		await Runner().Run(job, cts.Token);

		var attempt = Assert.Single(_recorded);
		Assert.Equal((1, JobAttemptOutcome.Interrupted), (attempt.Number, attempt.Outcome));
		Assert.Equal(0, job.Attempts);
	}

	[Fact]
	public async Task Stops_a_job_that_runs_past_the_time_limit_and_puts_it_back_to_run_later()
	{
		var job = Started();
		_settings.TimeLimit = TimeSpan.FromMilliseconds(50);
		_handler
			.Setup(h => h.Execute(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Returns((Job _, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct));

		await Runner().Run(job, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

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
			.Setup(h => h.Execute(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Returns((Job _, CancellationToken ct) =>
			{
				cts.Cancel();

				return Task.FromCanceled(ct);
			});

		await Runner().Run(job, cts.Token);

		Assert.Equal((JobStatus.Pending, 0), (job.Status, job.Attempts));
		Assert.Null(job.NotBefore);
		Assert.Equal(JobAttemptOutcome.Interrupted, Assert.Single(_recorded).Outcome);
	}
}
