using System.Globalization;
using System.Text.Json;
using Dapper;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Jobs;

public class SqliteJobAttempts(IOptions<SqliteOptions> options) : IJobAttempts
{
	// An attempt that was stopped part way does not count, so the next one takes its number and its place
	private const string UpsertAttempt = """
		INSERT INTO JobAttempts (JobId, Number, StartedAt, FinishedAt, Outcome, Errors)
		VALUES (@JobId, @Number, @StartedAt, @FinishedAt, @Outcome, @Errors)
		ON CONFLICT (JobId, Number) DO UPDATE SET
			StartedAt = excluded.StartedAt, FinishedAt = excluded.FinishedAt, Outcome = excluded.Outcome, Errors = excluded.Errors
		""";

	private const string SelectForJob = "SELECT JobId, Number, StartedAt, FinishedAt, Outcome, Errors FROM JobAttempts WHERE JobId = @JobId ORDER BY Number";

	private readonly string _connectionString = options.Value.ConnectionString;

	public async Task Save(JobAttempt attempt, CancellationToken ct)
	{
		await using var connection = new SqliteConnection(_connectionString);
		await connection.OpenAsync(ct);

		await connection.ExecuteAsync(UpsertAttempt, new AttemptRow
		{
			JobId = attempt.JobId.ToString(),
			Number = attempt.Number,
			StartedAt = Format(attempt.StartedAt),
			FinishedAt = Format(attempt.FinishedAt),
			Outcome = attempt.Outcome.ToString(),
			Errors = JsonSerializer.Serialize(attempt.Errors),
		});
	}

	public async Task<IReadOnlyList<JobAttempt>> GetForJob(Guid jobId, CancellationToken ct)
	{
		await using var connection = new SqliteConnection(_connectionString);
		await connection.OpenAsync(ct);

		return (await connection.QueryAsync<AttemptRow>(SelectForJob, new { JobId = jobId.ToString() }))
			.Select(row => new JobAttempt(
				Guid.Parse(row.JobId),
				row.Number,
				Parse(row.StartedAt),
				Parse(row.FinishedAt),
				Enum.Parse<JobAttemptOutcome>(row.Outcome),
				JsonSerializer.Deserialize<List<string>>(row.Errors) ?? []))
			.ToList();
	}

	private static string Format(DateTime time)
	{
		return time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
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
}
