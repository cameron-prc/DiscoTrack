using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Infrastructure.Tests.Sqlite;
using DiscoTrack.Jobs;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Tests.Jobs;

public sealed class SqliteJobAttemptsTests : IDisposable
{
	private static readonly DateTime Started = new(2026, 12, 4, 9, 0, 0, 123, DateTimeKind.Utc);

	private readonly TestDatabase _db = new();
	private readonly SqliteJobQueue _queue;
	private readonly SqliteJobAttempts _attempts;

	public SqliteJobAttemptsTests()
	{
		var options = Options.Create(new SqliteOptions { ConnectionString = _db.ConnectionString });

		Migrator.Migrate(_db.ConnectionString);
		_queue = new SqliteJobQueue(options);
		_attempts = new SqliteJobAttempts(options);
	}

	public void Dispose()
	{
		_queue.Dispose();
		_db.Dispose();
	}

	private async Task<Job> StoredJob()
	{
		var job = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(job, CancellationToken.None);

		return job;
	}

	[Fact]
	public async Task A_job_that_has_not_run_has_no_attempts()
	{
		var job = await StoredJob();

		Assert.Empty(await _attempts.GetForJob(job.Id, CancellationToken.None));
	}

	[Fact]
	public async Task Save_round_trips_an_attempt_with_its_times_outcome_and_errors()
	{
		var job = await StoredJob();
		var attempt = new JobAttempt(job.Id, 1, Started, Started.AddSeconds(42), JobAttemptOutcome.WillRetry, ["The catalogue could not be read: database is locked", "It said \"no\", twice"]);

		await _attempts.Save(attempt, CancellationToken.None);

		var stored = Assert.Single(await _attempts.GetForJob(job.Id, CancellationToken.None));
		Assert.Equal((job.Id, 1, Started, Started.AddSeconds(42), JobAttemptOutcome.WillRetry), (stored.JobId, stored.Number, stored.StartedAt, stored.FinishedAt, stored.Outcome));
		Assert.Equal(DateTimeKind.Utc, stored.StartedAt.Kind);
		Assert.Equal(attempt.Errors, stored.Errors);
	}

	[Fact]
	public async Task GetForJob_lists_only_that_jobs_attempts_first_to_last()
	{
		var job = await StoredJob();
		var other = new Job(JobType.SyncListenHistory);
		await _queue.Enqueue(other, CancellationToken.None);
		await _attempts.Save(new JobAttempt(job.Id, 2, Started.AddMinutes(1), Started.AddMinutes(2), JobAttemptOutcome.Completed, []), CancellationToken.None);
		await _attempts.Save(new JobAttempt(job.Id, 1, Started, Started.AddSeconds(5), JobAttemptOutcome.WillRetry, ["not connected"]), CancellationToken.None);
		await _attempts.Save(new JobAttempt(other.Id, 1, Started, Started.AddSeconds(5), JobAttemptOutcome.Failed, ["not connected"]), CancellationToken.None);

		var attempts = await _attempts.GetForJob(job.Id, CancellationToken.None);

		Assert.Equal([(1, JobAttemptOutcome.WillRetry), (2, JobAttemptOutcome.Completed)], attempts.Select(attempt => (attempt.Number, attempt.Outcome)));
		Assert.Empty(attempts[1].Errors);
	}

	[Fact]
	public async Task Save_replaces_an_attempt_already_stored_under_the_same_number()
	{
		var job = await StoredJob();
		await _attempts.Save(new JobAttempt(job.Id, 1, Started, Started.AddSeconds(5), JobAttemptOutcome.Interrupted, []), CancellationToken.None);

		await _attempts.Save(new JobAttempt(job.Id, 1, Started.AddMinutes(1), Started.AddMinutes(2), JobAttemptOutcome.Failed, ["not connected"]), CancellationToken.None);

		var stored = Assert.Single(await _attempts.GetForJob(job.Id, CancellationToken.None));
		Assert.Equal((Started.AddMinutes(1), JobAttemptOutcome.Failed), (stored.StartedAt, stored.Outcome));
		Assert.Equal(["not connected"], stored.Errors);
	}
}
