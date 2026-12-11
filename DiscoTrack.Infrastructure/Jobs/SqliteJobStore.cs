using System.Globalization;
using System.Text.Json;
using Dapper;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Jobs;

public sealed class SqliteJobStore(IOptions<SqliteOptions> options) : IJobStore
{
	private const string Columns = "Id, BaseId, Type, Priority, Status, Data, Attempt, NotBefore, Errors, CreatedAt, UpdatedAt, StartedAt, FinishedAt";

	// The same work already pending or running is not queued twice. The job in place takes the higher priority,
	// and stops waiting when the new request outranks it.
	private const string InsertJob = $"""
		INSERT INTO Jobs ({Columns})
		VALUES (@Id, @BaseId, @Type, @Priority, @Status, @Data, @Attempt, @NotBefore, @Errors, @CreatedAt, @UpdatedAt, @StartedAt, @FinishedAt)
		ON CONFLICT (Type, Data) WHERE Status IN ('Pending', 'Running') DO UPDATE SET
			NotBefore = CASE WHEN excluded.Priority > Priority THEN NULL ELSE NotBefore END,
			Priority = MAX(Priority, excluded.Priority)
		""";

	// The job before it was running until now, so nothing else can hold its place. It takes that job's stored priority,
	// which may have been raised while it ran.
	private const string InsertRetry = $"""
		INSERT INTO Jobs ({Columns})
		VALUES (@Id, @BaseId, @Type, (SELECT Priority FROM Jobs WHERE BaseId = @BaseId AND Attempt = @Attempt - 1),
			@Status, @Data, @Attempt, @NotBefore, @Errors, @CreatedAt, @UpdatedAt, @StartedAt, @FinishedAt)
		""";

	private const string TakeNextJob = $"""
		UPDATE Jobs SET Status = 'Running', StartedAt = @Now, UpdatedAt = @Now
		WHERE Id = (
			SELECT Id FROM Jobs
			WHERE Status = 'Pending' AND (NotBefore IS NULL OR NotBefore <= @Now) AND Type IN @Types
			ORDER BY Priority DESC, CreatedAt, Id
			LIMIT 1)
		RETURNING {Columns}
		""";

	private const string UpdateJob = """
		UPDATE Jobs SET Status = @Status, Errors = @Errors, UpdatedAt = @UpdatedAt, FinishedAt = @FinishedAt
		WHERE Id = @Id
		""";

	private const string SelectNextDue = "SELECT MIN(NotBefore) FROM Jobs WHERE Status = 'Pending' AND NotBefore > @Now AND Type IN @Types";

	private const string EndedBefore = "Status IN ('Completed', 'Failed') AND FinishedAt < @EndedBefore";

	private const string DeleteEndedJobs = $"DELETE FROM Jobs WHERE {EndedBefore}";

	private const string SelectJob = $"SELECT {Columns} FROM Jobs WHERE Id = @Id";

	private const string SelectRuns = $"SELECT {Columns} FROM Jobs WHERE BaseId = @BaseId ORDER BY Attempt";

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
			WHERE newer.Type = failed.Type AND newer.Data = failed.Data AND newer.CreatedAt > failed.CreatedAt)
		ORDER BY FinishedAt DESC, Id DESC
		LIMIT @Limit
		""";

	// What is stored for a job whose request has no fields
	private const string NoData = "{}";

	private const string SelectRecentlyCompleted = $"""
		SELECT {Columns} FROM Jobs
		WHERE Status = 'Completed' AND Data = '{NoData}'
		ORDER BY FinishedAt DESC, Id DESC
		LIMIT @Limit
		""";

	private const string SelectScheduledRuns = "SELECT JobType, LastRunAt FROM ScheduleRuns";

	private const string UpsertScheduledRun = """
		INSERT INTO ScheduleRuns (JobType, LastRunAt) VALUES (@JobType, @LastRunAt)
		ON CONFLICT (JobType) DO UPDATE SET LastRunAt = excluded.LastRunAt
		""";

	private readonly string _connectionString = options.Value.ConnectionString;
	// Every worker waits on the same signal, so each one looks again when work is added
	private readonly Lock _signalLock = new();
	private long _workAdded;
	private TaskCompletionSource _nextWork = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public async Task Enqueue(Job job, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		await connection.ExecuteAsync(InsertJob, ToRow(job));
		Signal();
	}

	public async Task<Job?> TakeNext(IReadOnlyCollection<JobType> types, DateTime now, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		// Taken inside a transaction so the write lock is waited for. Left to commit as its row is read back,
		// the statement fails at once with "database is locked" whenever something else is reading the store.
		await using var transaction = await connection.BeginTransactionAsync(ct);

		var row = await connection.QuerySingleOrDefaultAsync<JobRow>(
			TakeNextJob,
			new { Now = Format(now), Types = Names(types) },
			transaction);

		await transaction.CommitAsync(ct);

		return row is null ? null : ToJob(row);
	}

	public async Task Save(Job job, Job? retry, CancellationToken ct)
	{
		await using var connection = await Open(ct);
		await using var transaction = await connection.BeginTransactionAsync(ct);

		await connection.ExecuteAsync(UpdateJob, ToRow(job), transaction);

		if (retry is not null)
		{
			await connection.ExecuteAsync(InsertRetry, ToRow(retry), transaction);
		}

		await transaction.CommitAsync(ct);

		// The worker looks again so it sleeps no longer than the new job's wait
		if (retry is not null)
		{
			Signal();
		}
	}

	public async Task<DateTime?> NextDue(IReadOnlyCollection<JobType> types, DateTime now, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		var next = await connection.ExecuteScalarAsync<string?>(SelectNextDue, new { Now = Format(now), Types = Names(types) });

		return next is null ? null : Parse(next);
	}

	public long WorkAdded
	{
		get
		{
			lock (_signalLock)
			{
				return _workAdded;
			}
		}
	}

	public async Task WaitForWork(long workAddedSeen, TimeSpan atMost, CancellationToken ct)
	{
		Task workAdded;

		lock (_signalLock)
		{
			if (_workAdded != workAddedSeen)
			{
				return;
			}

			workAdded = _nextWork.Task;
		}

		try
		{
			await workAdded.WaitAsync(atMost > TimeSpan.Zero ? atMost : TimeSpan.Zero, ct);
		}
		catch (TimeoutException)
		{
		}
	}

	public async Task<int> RemoveEndedBefore(DateTime endedBefore, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return await connection.ExecuteAsync(DeleteEndedJobs, new { EndedBefore = Format(endedBefore) });
	}

	public async Task<Job?> Get(Guid jobId, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		var row = await connection.QuerySingleOrDefaultAsync<JobRow>(SelectJob, new { Id = jobId.ToString() });

		return row is null ? null : ToJob(row);
	}

	public async Task<IReadOnlyList<Job>> GetRuns(Guid baseId, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<JobRow>(SelectRuns, new { BaseId = baseId.ToString() }))
			.Select(ToJob)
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
		TaskCompletionSource added;

		lock (_signalLock)
		{
			_workAdded++;
			added = _nextWork;
			_nextWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		}

		added.SetResult();
	}

	private static List<string> Names(IReadOnlyCollection<JobType> types)
	{
		return types.Select(type => type.ToString()).ToList();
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
			BaseId = job.BaseId.ToString(),
			Type = job.Type.ToString(),
			Priority = (int)job.Priority,
			Status = job.Status.ToString(),
			Data = job.Data,
			Attempt = job.Attempt,
			NotBefore = job.NotBefore is { } notBefore ? Format(notBefore) : null,
			Errors = JsonSerializer.Serialize(job.Errors),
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
			Guid.Parse(row.BaseId),
			Enum.Parse<JobType>(row.Type),
			(JobPriority)row.Priority,
			Enum.Parse<JobStatus>(row.Status),
			row.Data,
			row.Attempt,
			row.NotBefore is null ? null : Parse(row.NotBefore),
			JsonSerializer.Deserialize<List<string>>(row.Errors) ?? [],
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
		public string BaseId { get; init; } = "";
		public string Type { get; init; } = "";
		public int Priority { get; init; }
		public string Status { get; init; } = "";
		public string Data { get; init; } = "";
		public int Attempt { get; init; }
		public string? NotBefore { get; init; }
		public string Errors { get; init; } = "[]";
		public string CreatedAt { get; init; } = "";
		public string UpdatedAt { get; init; } = "";
		public string? StartedAt { get; init; }
		public string? FinishedAt { get; init; }
	}
}
