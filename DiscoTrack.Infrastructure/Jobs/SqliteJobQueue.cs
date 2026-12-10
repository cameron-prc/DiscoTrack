using System.Globalization;
using System.Text.Json;
using Dapper;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Jobs;

public sealed class SqliteJobQueue(IOptions<SqliteOptions> options) : IJobQueue, IDisposable
{
	private const string Columns = "Id, Type, Lane, Priority, Status, Target, Attempts, NotBefore, LastError, CreatedAt, UpdatedAt, StartedAt, FinishedAt";

	// The same work already pending or running is not queued twice. The job in place takes the higher priority,
	// and stops waiting to be tried again when the new request outranks it.
	private const string InsertJob = $"""
		INSERT INTO Jobs ({Columns})
		VALUES (@Id, @Type, @Lane, @Priority, @Status, @Target, @Attempts, @NotBefore, @LastError, @CreatedAt, @UpdatedAt, @StartedAt, @FinishedAt)
		ON CONFLICT (Type, Target) WHERE Status IN ('Pending', 'Running') DO UPDATE SET
			NotBefore = CASE WHEN excluded.Priority > Priority THEN NULL ELSE NotBefore END,
			Priority = MAX(Priority, excluded.Priority)
		""";

	private const string TakeNextJob = $"""
		UPDATE Jobs SET Status = 'Running', Attempts = Attempts + 1, NotBefore = NULL, StartedAt = @Now, FinishedAt = NULL, UpdatedAt = @Now
		WHERE Id = (
			SELECT Id FROM Jobs
			WHERE Status = 'Pending' AND (NotBefore IS NULL OR NotBefore <= @Now) AND Lane NOT IN @PausedLanes
			ORDER BY Priority DESC, CreatedAt, Id
			LIMIT 1)
		RETURNING {Columns}
		""";

	private const string UpdateJob = """
		UPDATE Jobs SET Status = @Status, Attempts = @Attempts, NotBefore = @NotBefore, LastError = @LastError,
			UpdatedAt = @UpdatedAt, StartedAt = @StartedAt, FinishedAt = @FinishedAt
		WHERE Id = @Id
		""";

	private const string SelectNextDue = "SELECT MIN(NotBefore) FROM Jobs WHERE Status = 'Pending' AND NotBefore > @Now";

	// An attempt that was stopped part way does not count, so the next one takes its number and its place
	private const string UpsertAttempt = """
		INSERT INTO JobAttempts (JobId, Number, StartedAt, FinishedAt, Outcome, Errors)
		VALUES (@JobId, @Number, @StartedAt, @FinishedAt, @Outcome, @Errors)
		ON CONFLICT (JobId, Number) DO UPDATE SET
			StartedAt = excluded.StartedAt, FinishedAt = excluded.FinishedAt, Outcome = excluded.Outcome, Errors = excluded.Errors
		""";

	private const string SelectAttempts = "SELECT JobId, Number, StartedAt, FinishedAt, Outcome, Errors FROM JobAttempts WHERE JobId = @JobId ORDER BY Number";

	// The attempt each job was part way through never ended, so it is taken back off the count
	private const string ReleaseRunningJobs = "UPDATE Jobs SET Status = 'Pending', Attempts = MAX(0, Attempts - 1) WHERE Status = 'Running'";

	private const string EndedBefore = "Status IN ('Completed', 'Failed') AND FinishedAt < @EndedBefore";

	private const string DeleteAttemptsOfEndedJobs = $"DELETE FROM JobAttempts WHERE JobId IN (SELECT Id FROM Jobs WHERE {EndedBefore})";

	private const string DeleteEndedJobs = $"DELETE FROM Jobs WHERE {EndedBefore}";

	private const string SelectJob = $"SELECT {Columns} FROM Jobs WHERE Id = @Id";

	private const string SelectRunning = $"SELECT {Columns} FROM Jobs WHERE Status = 'Running' ORDER BY StartedAt, Id";

	private const string SelectPendingCounts = "SELECT Type, COUNT(*) AS Count FROM Jobs WHERE Status = 'Pending' GROUP BY Type ORDER BY Type";

	// The same order the jobs are taken in
	private const string SelectNextPending = $"""
		SELECT {Columns} FROM Jobs
		WHERE Status = 'Pending' AND Type = @Type
		ORDER BY Priority DESC, CreatedAt, Id
		LIMIT @Next
		""";

	// A failure is left out once the same work has been queued again: the newer job is the one to look at
	private const string SelectFailed = $"""
		SELECT {Columns} FROM Jobs AS failed
		WHERE Status = 'Failed' AND NOT EXISTS (
			SELECT 1 FROM Jobs AS newer
			WHERE newer.Type = failed.Type AND newer.Target = failed.Target AND newer.CreatedAt > failed.CreatedAt)
		ORDER BY FinishedAt DESC, Id DESC
		LIMIT @Limit
		""";

	private const string SelectRecentlyCompleted = $"""
		SELECT {Columns} FROM Jobs
		WHERE Status = 'Completed' AND Target = ''
		ORDER BY FinishedAt DESC, Id DESC
		LIMIT @Limit
		""";

	private const string SelectScheduledRuns = "SELECT JobType, LastRunAt FROM ScheduleRuns";

	private const string UpsertScheduledRun = """
		INSERT INTO ScheduleRuns (JobType, LastRunAt) VALUES (@JobType, @LastRunAt)
		ON CONFLICT (JobType) DO UPDATE SET LastRunAt = excluded.LastRunAt
		""";

	private readonly string _connectionString = options.Value.ConnectionString;
	// Holds at most one signal: however many jobs arrive while the worker is busy, it looks again once
	private readonly SemaphoreSlim _work = new(0, 1);
	private readonly Lock _signalLock = new();

	public async Task Enqueue(Job job, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		await connection.ExecuteAsync(InsertJob, ToRow(job));
		Signal();
	}

	public async Task<Job?> TakeNext(IReadOnlyCollection<JobLane> pausedLanes, DateTime now, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		// Taken inside a transaction so the write lock is waited for. Left to commit as its row is read back,
		// the statement fails at once with "database is locked" whenever something else is reading the queue.
		await using var transaction = await connection.BeginTransactionAsync(ct);

		var row = await connection.QuerySingleOrDefaultAsync<JobRow>(
			TakeNextJob,
			new { Now = Format(now), PausedLanes = pausedLanes.Select(lane => lane.ToString()).ToList() },
			transaction);

		await transaction.CommitAsync(ct);

		return row is null ? null : ToJob(row);
	}

	public async Task Save(Job job, JobAttempt attempt, CancellationToken ct)
	{
		await using var connection = await Open(ct);
		await using var transaction = await connection.BeginTransactionAsync(ct);

		await connection.ExecuteAsync(UpdateJob, ToRow(job), transaction);
		await connection.ExecuteAsync(
			UpsertAttempt,
			new AttemptRow
			{
				JobId = attempt.JobId.ToString(),
				Number = attempt.Number,
				StartedAt = Format(attempt.StartedAt),
				FinishedAt = Format(attempt.FinishedAt),
				Outcome = attempt.Outcome.ToString(),
				Errors = JsonSerializer.Serialize(attempt.Errors),
			},
			transaction);
		await transaction.CommitAsync(ct);

		// A job put back may be the next one to run
		if (job.Status == JobStatus.Pending)
		{
			Signal();
		}
	}

	public async Task<DateTime?> NextDue(DateTime now, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		var next = await connection.ExecuteScalarAsync<string?>(SelectNextDue, new { Now = Format(now) });

		return next is null ? null : Parse(next);
	}

	public async Task WaitForWork(TimeSpan atMost, CancellationToken ct)
	{
		await _work.WaitAsync(atMost > TimeSpan.Zero ? atMost : TimeSpan.Zero, ct);
	}

	public async Task ReleaseRunning(CancellationToken ct)
	{
		await using var connection = await Open(ct);

		await connection.ExecuteAsync(ReleaseRunningJobs);
	}

	public async Task<int> RemoveEndedBefore(DateTime endedBefore, CancellationToken ct)
	{
		await using var connection = await Open(ct);
		await using var transaction = await connection.BeginTransactionAsync(ct);
		var parameters = new { EndedBefore = Format(endedBefore) };

		await connection.ExecuteAsync(DeleteAttemptsOfEndedJobs, parameters, transaction);
		var removed = await connection.ExecuteAsync(DeleteEndedJobs, parameters, transaction);
		await transaction.CommitAsync(ct);

		return removed;
	}

	public async Task<Job?> Get(Guid jobId, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		var row = await connection.QuerySingleOrDefaultAsync<JobRow>(SelectJob, new { Id = jobId.ToString() });

		return row is null ? null : ToJob(row);
	}

	public async Task<IReadOnlyList<JobAttempt>> GetAttempts(Guid jobId, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<AttemptRow>(SelectAttempts, new { JobId = jobId.ToString() }))
			.Select(row => new JobAttempt(
				Guid.Parse(row.JobId),
				row.Number,
				Parse(row.StartedAt),
				Parse(row.FinishedAt),
				Enum.Parse<JobAttemptOutcome>(row.Outcome),
				JsonSerializer.Deserialize<List<string>>(row.Errors) ?? []))
			.ToList();
	}

	public async Task<IReadOnlyList<Job>> GetRunning(CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<JobRow>(SelectRunning))
			.Select(ToJob)
			.ToList();
	}

	public async Task<IReadOnlyList<PendingJobs>> GetPending(int next, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		var pending = new List<PendingJobs>();

		foreach (var count in await connection.QueryAsync<PendingCountRow>(SelectPendingCounts))
		{
			var nextJobs = (await connection.QueryAsync<JobRow>(SelectNextPending, new { count.Type, Next = next }))
				.Select(ToJob)
				.ToList();

			pending.Add(new PendingJobs(Enum.Parse<JobType>(count.Type), count.Count, nextJobs));
		}

		return pending;
	}

	public async Task<IReadOnlyList<Job>> GetFailed(int limit, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<JobRow>(SelectFailed, new { Limit = limit }))
			.Select(ToJob)
			.ToList();
	}

	public async Task<IReadOnlyList<Job>> GetRecentlyCompleted(int limit, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<JobRow>(SelectRecentlyCompleted, new { Limit = limit }))
			.Select(ToJob)
			.ToList();
	}

	private void Signal()
	{
		lock (_signalLock)
		{
			if (_work.CurrentCount == 0)
			{
				_work.Release();
			}
		}
	}

	public void Dispose()
	{
		_work.Dispose();
	}

	private async Task<SqliteConnection> Open(CancellationToken ct)
	{
		var connection = new SqliteConnection(_connectionString);
		await connection.OpenAsync(ct);

		return connection;
	}

	// A job type this version no longer knows is left out rather than failing every schedule
	public async Task<IReadOnlyDictionary<JobType, DateTimeOffset>> GetLastScheduledRuns(CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<ScheduledRunRow>(SelectScheduledRuns))
			.Where(row => Enum.TryParse<JobType>(row.JobType, out _))
			.ToDictionary(
				row => Enum.Parse<JobType>(row.JobType),
				row => DateTimeOffset.Parse(row.LastRunAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
	}

	public async Task SaveLastScheduledRun(JobType jobType, DateTimeOffset ranAt, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		await connection.ExecuteAsync(UpsertScheduledRun, new ScheduledRunRow
		{
			JobType = jobType.ToString(),
			LastRunAt = ranAt.ToString("O", CultureInfo.InvariantCulture),
		});
	}

	private static JobRow ToRow(Job job)
	{
		return new JobRow
		{
			Id = job.Id.ToString(),
			Type = job.Type.ToString(),
			Lane = job.Lane.ToString(),
			Priority = (int)job.Priority,
			Status = job.Status.ToString(),
			Target = job.TargetId?.ToString() ?? "",
			Attempts = job.Attempts,
			NotBefore = job.NotBefore is { } notBefore ? Format(notBefore) : null,
			LastError = job.LastError,
			CreatedAt = Format(job.CreatedAt),
			UpdatedAt = Format(job.UpdatedAt),
			StartedAt = job.StartedAt is { } startedAt ? Format(startedAt) : null,
			FinishedAt = job.FinishedAt is { } finishedAt ? Format(finishedAt) : null,
		};
	}

	private static Job ToJob(JobRow row)
	{
		return new Job(
			Guid.Parse(row.Id),
			Enum.Parse<JobType>(row.Type),
			Enum.Parse<JobLane>(row.Lane),
			(JobPriority)row.Priority,
			Enum.Parse<JobStatus>(row.Status),
			row.Target.Length == 0 ? null : Guid.Parse(row.Target),
			row.Attempts,
			row.NotBefore is null ? null : Parse(row.NotBefore),
			row.LastError,
			Parse(row.CreatedAt),
			Parse(row.UpdatedAt),
			row.StartedAt is null ? null : Parse(row.StartedAt),
			row.FinishedAt is null ? null : Parse(row.FinishedAt));
	}

	// Times are stored as UTC in one fixed width form, so they sort and compare as text
	private static string Format(DateTime time)
	{
		return time.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
	}

	private static DateTime Parse(string time)
	{
		return DateTime.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
	}

	private sealed class AttemptRow
	{
		public string JobId { get; init; } = "";
		public int Number { get; init; }
		public string StartedAt { get; init; } = "";
		public string FinishedAt { get; init; } = "";
		public string Outcome { get; init; } = "";
		public string Errors { get; init; } = "";
	}

	private sealed class ScheduledRunRow
	{
		public string JobType { get; init; } = "";
		public string LastRunAt { get; init; } = "";
	}

	private sealed class PendingCountRow
	{
		public string Type { get; init; } = "";
		public int Count { get; init; }
	}

	private sealed class JobRow
	{
		public string Id { get; init; } = "";
		public string Type { get; init; } = "";
		public string Lane { get; init; } = "";
		public int Priority { get; init; }
		public string Status { get; init; } = "";
		public string Target { get; init; } = "";
		public int Attempts { get; init; }
		public string? NotBefore { get; init; }
		public string? LastError { get; init; }
		public string CreatedAt { get; init; } = "";
		public string UpdatedAt { get; init; } = "";
		public string? StartedAt { get; init; }
		public string? FinishedAt { get; init; }
	}
}
