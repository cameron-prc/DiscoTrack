using System.Threading.Channels;
using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Infrastructure.Tests.Sqlite;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace DiscoTrack.Infrastructure.Tests.Jobs;

public sealed class JobBackgroundServiceTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly TestDatabase _db = new();
	private readonly FakeTimeProvider _time = new(Now);
	private readonly Channel<ISyncLibraryHandler> _executed = Channel.CreateUnbounded<ISyncLibraryHandler>();
	private readonly Channel<JobType> _otherExecuted = Channel.CreateUnbounded<JobType>();
	private readonly ServiceProvider _provider;
	private readonly IJobQueue _queue;
	private readonly ILanePauses _pauses;
	private readonly IHostedService _service;
	private Exception? _handlerThrows;
	private bool _handlerBlocksUntilCancelled;

	public JobBackgroundServiceTests()
	{
		Migrator.Migrate(_db.ConnectionString);
		_provider = BuildProvider();
		_queue = _provider.GetRequiredService<IJobQueue>();
		_pauses = _provider.GetRequiredService<ILanePauses>();
		_service = _provider.GetRequiredService<IHostedService>();
	}

	public void Dispose()
	{
		_provider.Dispose();
		_db.Dispose();
	}

	[Fact]
	public void AddJobBackgroundService_registers_it_as_the_hosted_service()
	{
		Assert.IsType<JobBackgroundService>(_service);
	}

	[Fact]
	public void AddJobBackgroundService_binds_the_job_limits_from_configuration()
	{
		var settings = _provider.GetRequiredService<JobSettings>();

		Assert.Equal((TimeSpan.FromMinutes(45), TimeSpan.FromDays(7)), (settings.TimeLimit, settings.KeepHistoryFor));
	}

	[Fact]
	public async Task Runs_an_enqueued_job_to_completion()
	{
		var job = new Job(JobType.SyncLibrary);
		await _service.StartAsync(CancellationToken.None);

		await _queue.Enqueue(job, CancellationToken.None);
		await Next(_executed.Reader);
		var stored = await WaitFor(job, JobStatus.Completed);
		await _service.StopAsync(CancellationToken.None);

		Assert.Equal(1, stored.Attempts);
	}

	[Fact]
	public async Task Runs_a_job_enqueued_before_the_service_started()
	{
		var job = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(job, CancellationToken.None);

		await _service.StartAsync(CancellationToken.None);
		await WaitFor(job, JobStatus.Completed);
		await _service.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task Runs_a_job_that_was_left_running_when_the_service_last_stopped()
	{
		var job = new Job(JobType.SyncLibrary);
		await _queue.Enqueue(job, CancellationToken.None);
		await _queue.TakeNext([], Now.UtcDateTime, CancellationToken.None);

		await _service.StartAsync(CancellationToken.None);
		await WaitFor(job, JobStatus.Completed);
		await _service.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task Each_job_runs_in_its_own_scope()
	{
		var firstJob = new Job(JobType.SyncLibrary);
		await _service.StartAsync(CancellationToken.None);

		await _queue.Enqueue(firstJob, CancellationToken.None);
		var first = await Next(_executed.Reader);
		await WaitFor(firstJob, JobStatus.Completed);
		await _queue.Enqueue(new Job(JobType.SyncLibrary), CancellationToken.None);
		var second = await Next(_executed.Reader);
		await _service.StopAsync(CancellationToken.None);

		Assert.NotSame(first, second);
	}

	[Fact]
	public async Task A_failing_job_does_not_stop_the_service()
	{
		var failing = new Job(JobType.SyncLibrary);
		var next = new Job(JobType.SyncLibrary);
		_handlerThrows = new InvalidOperationException("boom");
		await _service.StartAsync(CancellationToken.None);

		await _queue.Enqueue(failing, CancellationToken.None);
		var failed = await WaitFor(failing, JobStatus.Failed);
		_handlerThrows = null;
		await _queue.Enqueue(next, CancellationToken.None);
		await WaitFor(next, JobStatus.Completed);
		await _service.StopAsync(CancellationToken.None);

		Assert.Equal("boom", failed.LastError);
	}

	[Fact]
	public async Task A_job_asking_for_another_try_runs_again_once_its_wait_has_passed()
	{
		var job = new Job(JobType.SyncLibrary);
		_handlerThrows = new JobRetryException("not connected");
		await _service.StartAsync(CancellationToken.None);

		await _queue.Enqueue(job, CancellationToken.None);
		await Next(_executed.Reader);
		var waiting = await WaitFor(job, JobStatus.Pending);
		_handlerThrows = null;
		_time.Advance(JobRetryPolicy.DelayAfter(1));
		await _queue.Enqueue(new Job(JobType.SyncListenHistory, priority: JobPriority.Bulk), CancellationToken.None);
		var completed = await WaitFor(job, JobStatus.Completed);
		await _service.StopAsync(CancellationToken.None);

		Assert.Equal((1, "not connected"), (waiting.Attempts, waiting.LastError));
		Assert.Equal(Now.UtcDateTime + JobRetryPolicy.DelayAfter(1), waiting.NotBefore);
		Assert.Equal(2, completed.Attempts);
	}

	[Fact]
	public async Task A_job_in_a_paused_lane_waits_while_jobs_in_other_lanes_run_and_runs_once_the_pause_ends()
	{
		var paused = new Job(JobType.SyncLibrary);
		_pauses.Pause(JobLane.Local, Now.AddMinutes(5));
		await _service.StartAsync(CancellationToken.None);

		await _queue.Enqueue(paused, CancellationToken.None);
		await _queue.Enqueue(new Job(JobType.SyncListenHistory, priority: JobPriority.Bulk), CancellationToken.None);

		Assert.Equal(JobType.SyncListenHistory, await Next(_otherExecuted.Reader));
		Assert.Equal(JobStatus.Pending, (await Stored(paused)).Status);

		_time.Advance(TimeSpan.FromMinutes(5));
		await _queue.Enqueue(new Job(JobType.SyncPlaylists, priority: JobPriority.Bulk), CancellationToken.None);
		await WaitFor(paused, JobStatus.Completed);
		await _service.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task A_runner_that_throws_fails_the_job_and_does_not_stop_the_service()
	{
		var failing = new Job(JobType.SyncLibrary);
		var next = new Job(JobType.SyncListenHistory);
		var started = Channel.CreateUnbounded<Guid>();
		var runner = new Mock<IJobRunner>();
		runner
			.Setup(r => r.Start(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Returns((Job job, CancellationToken _) =>
			{
				started.Writer.TryWrite(job.Id);
				if (job.Id == failing.Id)
				{
					throw new InvalidOperationException("boom");
				}
				job.MarkAsStarted();
				job.MarkAsCompleted();
				return Task.CompletedTask;
			});
		using var provider = BuildProvider(services => services.AddSingleton(runner.Object));
		var queue = provider.GetRequiredService<IJobQueue>();
		var service = provider.GetRequiredService<IHostedService>();
		await queue.Enqueue(failing, CancellationToken.None);
		await queue.Enqueue(next, CancellationToken.None);

		await service.StartAsync(CancellationToken.None);

		Assert.Equal(failing.Id, await Next(started.Reader));
		Assert.Equal(next.Id, await Next(started.Reader));
		await WaitFor(next, JobStatus.Completed);
		await service.StopAsync(CancellationToken.None);
		Assert.Equal((JobStatus.Failed, "boom"), ((await Stored(failing)).Status, (await Stored(failing)).LastError));
		var executeTask = Assert.IsType<JobBackgroundService>(service).ExecuteTask;
		Assert.NotNull(executeTask);
		Assert.False(executeTask.IsFaulted);
	}

	[Fact]
	public async Task Stopping_the_service_puts_the_job_in_progress_back_to_start_again()
	{
		var job = new Job(JobType.SyncLibrary);
		_handlerBlocksUntilCancelled = true;
		await _service.StartAsync(CancellationToken.None);

		await _queue.Enqueue(job, CancellationToken.None);
		await Next(_executed.Reader);
		await _service.StopAsync(CancellationToken.None);

		var stored = await Stored(job);
		Assert.Equal((JobStatus.Pending, 0), (stored.Status, stored.Attempts));
	}

	[Fact]
	public async Task Stops_cleanly_with_nothing_queued()
	{
		await _service.StartAsync(CancellationToken.None);

		await _service.StopAsync(CancellationToken.None);

		var executeTask = Assert.IsType<JobBackgroundService>(_service).ExecuteTask;
		Assert.NotNull(executeTask);
		Assert.True(executeTask.IsCompleted);
	}

	private ServiceProvider BuildProvider(Action<IServiceCollection>? configure = null)
	{
		var services = new ServiceCollection()
			.AddSingleton(Options.Create(new SqliteOptions { ConnectionString = _db.ConnectionString }))
			.AddSingleton<TimeProvider>(_time)
			.AddSqliteJobQueue()
			.AddScoped(_ => MockHandler())
			.AddScoped(_ => Mock.Of<ISyncAlbumWithDiscographyJobHandler>())
			.AddScoped(_ => Mock.Of<ISyncArtistWithDiscographyJobHandler>())
			.AddScoped(_ => Mock.Of<ISyncAllArtistsWithDiscographyJobHandler>())
			.AddScoped(_ => MockListenHistoryHandler())
			.AddScoped(_ => Mock.Of<ISyncPlaylistsJobHandler>())
			.AddScoped(_ => Mock.Of<ISyncPlaylistJobHandler>())
			.AddScoped(_ => Mock.Of<ITrimJobHistoryJobHandler>())
			.AddScoped<IJobRunner, JobRunner>()
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddJobBackgroundService(Configuration());
		configure?.Invoke(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	private static IConfiguration Configuration()
	{
		return new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["Jobs:TimeLimit"] = "00:45:00",
				["Jobs:KeepHistoryFor"] = "7.00:00:00",
			})
			.Build();
	}

	private ISyncLibraryHandler MockHandler()
	{
		var handler = new Mock<ISyncLibraryHandler>();
		handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.Returns((CancellationToken ct) => Execute(handler.Object, ct));
		return handler.Object;
	}

	private ISyncListenHistoryJobHandler MockListenHistoryHandler()
	{
		var handler = new Mock<ISyncListenHistoryJobHandler>();
		handler
			.Setup(h => h.Execute(It.IsAny<CancellationToken>()))
			.Callback(() => _otherExecuted.Writer.TryWrite(JobType.SyncListenHistory))
			.Returns(Task.CompletedTask);
		return handler.Object;
	}

	private Task Execute(ISyncLibraryHandler handler, CancellationToken ct)
	{
		_executed.Writer.TryWrite(handler);
		if (_handlerThrows is not null)
		{
			throw _handlerThrows;
		}
		if (_handlerBlocksUntilCancelled)
		{
			return Task.Delay(Timeout.Infinite, ct);
		}
		return Task.CompletedTask;
	}

	private async Task<Job> Stored(Job job)
	{
		return (await _queue.Get(job.Id, CancellationToken.None))!;
	}

	// The outcome is stored just after the handler returns, so the test waits for it to appear
	private async Task<Job> WaitFor(Job job, JobStatus status)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

		while (true)
		{
			var stored = await Stored(job);

			if (stored.Status == status)
			{
				return stored;
			}

			await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
		}
	}

	private static async Task<T> Next<T>(ChannelReader<T> reader)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		return await reader.ReadAsync(timeout.Token);
	}
}
