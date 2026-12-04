using System.Globalization;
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
		UPDATE Jobs SET Status = 'Running', StartedAt = @Now, UpdatedAt = @Now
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

	private const string ReleaseRunningJobs = "UPDATE Jobs SET Status = 'Pending' WHERE Status = 'Running'";

	private const string SelectRecent = $"SELECT {Columns} FROM Jobs ORDER BY UpdatedAt DESC, Id DESC LIMIT @Limit";

	// Ignored when the same work has been queued again since the job failed
	private const string RetryJob = """
		UPDATE OR IGNORE Jobs SET Status = 'Pending', Attempts = 0, NotBefore = NULL, UpdatedAt = @Now, FinishedAt = NULL
		WHERE Id = @Id AND Status = 'Failed'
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

		var row = await connection.QuerySingleOrDefaultAsync<JobRow>(
			TakeNextJob,
			new { Now = Format(now), PausedLanes = pausedLanes.Select(lane => lane.ToString()).ToList() });

		return row is null ? null : ToJob(row);
	}

	public async Task Save(Job job, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		await connection.ExecuteAsync(UpdateJob, ToRow(job));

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

	public async Task<IReadOnlyList<Job>> GetRecent(int limit, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		return (await connection.QueryAsync<JobRow>(SelectRecent, new { Limit = limit }))
			.Select(ToJob)
			.ToList();
	}

	public async Task Retry(Guid jobId, CancellationToken ct)
	{
		await using var connection = await Open(ct);

		await connection.ExecuteAsync(RetryJob, new { Id = jobId.ToString(), Now = Format(DateTime.UtcNow) });
		Signal();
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
