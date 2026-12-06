using DiscoTrack.Infrastructure.Schedules;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Infrastructure.Tests.Sqlite;
using DiscoTrack.Jobs;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure.Tests.Schedules;

public sealed class SqliteScheduleRunsTests : IDisposable
{
	private static readonly DateTimeOffset Morning = new(2026, 12, 4, 9, 0, 0, 123, TimeSpan.Zero);

	private readonly TestDatabase _db = new();
	private readonly SqliteScheduleRuns _runs;

	public SqliteScheduleRunsTests()
	{
		Migrator.Migrate(_db.ConnectionString);
		_runs = new SqliteScheduleRuns(Options.Create(new SqliteOptions { ConnectionString = _db.ConnectionString }));
	}

	public void Dispose()
	{
		_db.Dispose();
	}

	[Fact]
	public async Task A_fresh_store_holds_no_runs()
	{
		Assert.Empty(await _runs.GetLastRuns(CancellationToken.None));
	}

	[Fact]
	public async Task SaveLastRun_round_trips_the_time_for_each_job_type()
	{
		await _runs.SaveLastRun(JobType.SyncListenHistory, Morning, CancellationToken.None);
		await _runs.SaveLastRun(JobType.SyncPlaylists, Morning.AddHours(1), CancellationToken.None);

		var lastRuns = await _runs.GetLastRuns(CancellationToken.None);

		Assert.Equal(2, lastRuns.Count);
		Assert.Equal(Morning, lastRuns[JobType.SyncListenHistory]);
		Assert.Equal(Morning.AddHours(1), lastRuns[JobType.SyncPlaylists]);
	}

	[Fact]
	public async Task SaveLastRun_replaces_the_time_already_stored_for_the_job_type()
	{
		await _runs.SaveLastRun(JobType.SyncListenHistory, Morning, CancellationToken.None);

		await _runs.SaveLastRun(JobType.SyncListenHistory, Morning.AddHours(1), CancellationToken.None);

		Assert.Equal(Morning.AddHours(1), Assert.Single(await _runs.GetLastRuns(CancellationToken.None)).Value);
	}
}
