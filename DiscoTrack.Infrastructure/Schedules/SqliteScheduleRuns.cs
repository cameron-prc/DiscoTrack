using System.Globalization;
using Dapper;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Jobs;
using DiscoTrack.Schedules;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Schedules;

public class SqliteScheduleRuns(IOptions<SqliteOptions> options) : IScheduleRuns
{
	private const string SelectRuns = "SELECT JobType, LastRunAt FROM ScheduleRuns";

	private const string UpsertRun = """
		INSERT INTO ScheduleRuns (JobType, LastRunAt) VALUES (@JobType, @LastRunAt)
		ON CONFLICT (JobType) DO UPDATE SET LastRunAt = excluded.LastRunAt
		""";

	private readonly string _connectionString = options.Value.ConnectionString;

	// A job type this version no longer knows is left out rather than failing every schedule
	public async Task<IReadOnlyDictionary<JobType, DateTimeOffset>> GetLastRuns(CancellationToken ct)
	{
		await using var connection = new SqliteConnection(_connectionString);
		await connection.OpenAsync(ct);

		return (await connection.QueryAsync<RunRow>(SelectRuns))
			.Where(row => Enum.TryParse<JobType>(row.JobType, out _))
			.ToDictionary(
				row => Enum.Parse<JobType>(row.JobType),
				row => DateTimeOffset.Parse(row.LastRunAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
	}

	public async Task SaveLastRun(JobType jobType, DateTimeOffset ranAt, CancellationToken ct)
	{
		await using var connection = new SqliteConnection(_connectionString);
		await connection.OpenAsync(ct);

		await connection.ExecuteAsync(UpsertRun, new RunRow
		{
			JobType = jobType.ToString(),
			LastRunAt = ranAt.ToString("O", CultureInfo.InvariantCulture),
		});
	}

	private sealed class RunRow
	{
		public string JobType { get; init; } = "";
		public string LastRunAt { get; init; } = "";
	}
}
