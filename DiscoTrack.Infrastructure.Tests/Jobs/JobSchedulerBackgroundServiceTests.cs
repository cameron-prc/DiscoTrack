using System.Threading.Channels;
using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace DiscoTrack.Infrastructure.Tests.Jobs;

public sealed class JobSchedulerBackgroundServiceTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly FakeTimeProvider _time = new(Now);
	private readonly Mock<IJobScheduler> _scheduler = new();
	private readonly Channel<DateTimeOffset> _calls = Channel.CreateUnbounded<DateTimeOffset>();
	private readonly ServiceProvider _provider;
	private readonly IHostedService _service;
	private Func<DateTimeOffset?> _nextDueAt;

	public JobSchedulerBackgroundServiceTests()
	{
		_nextDueAt = () => _time.GetUtcNow().AddHours(1);
		_scheduler.Setup(scheduler => scheduler.EnqueueDue(It.IsAny<CancellationToken>()))
			.Returns(() =>
			{
				_calls.Writer.TryWrite(_time.GetUtcNow());

				return Task.FromResult(_nextDueAt());
			});
		_provider = new ServiceCollection()
			.AddSingleton<TimeProvider>(_time)
			.AddSingleton(_scheduler.Object)
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddSingleton<IHostedService, JobSchedulerBackgroundService>()
			.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		_service = _provider.GetRequiredService<IHostedService>();
	}

	public void Dispose()
	{
		_provider.Dispose();
	}

	[Fact]
	public void AddSchedules_registers_the_service_and_binds_the_intervals_from_configuration()
	{
		var configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?>
			{
				[$"{JobScheduleSettings.Section}:Every:SyncPlaylists"] = "12:00:00",
				[$"{JobScheduleSettings.Section}:Every:SyncLibrary"] = "1.00:00:00",
				[$"{JobScheduleSettings.Section}:ArtistDiscographyMaxAge"] = "14.00:00:00",
			})
			.Build();

		using var provider = new ServiceCollection()
			.AddSingleton(new JobScheduleSettings())
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddJobSchedules(configuration)
			.BuildServiceProvider();

		var settings = provider.GetRequiredService<JobScheduleSettings>();
		Assert.Equal(TimeSpan.FromHours(12), settings.Every[JobType.SyncPlaylists]);
		Assert.Equal(TimeSpan.FromDays(1), settings.Every[JobType.SyncLibrary]);
		Assert.Equal(TimeSpan.FromDays(14), settings.ArtistDiscographyMaxAge);
		Assert.Equal(TimeSpan.FromHours(1), settings.Every[JobType.SyncListenHistory]);
		Assert.Contains(provider.GetServices<IHostedService>(), service => service is JobSchedulerBackgroundService);
	}

	[Fact]
	public async Task Queues_what_is_due_at_start_up_then_again_when_the_next_schedule_comes_due()
	{
		await _service.StartAsync(CancellationToken.None);

		Assert.Equal(Now, await Next());
		await AdvanceUntilCalled(TimeSpan.FromHours(1));
		await _service.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task Tries_again_a_minute_after_the_scheduler_fails()
	{
		_nextDueAt = () => throw new InvalidOperationException("database is locked");
		await _service.StartAsync(CancellationToken.None);
		await Next();
		_nextDueAt = () => _time.GetUtcNow().AddHours(1);

		await AdvanceUntilCalled(TimeSpan.FromMinutes(1));
		await _service.StopAsync(CancellationToken.None);

		var executeTask = Assert.IsType<JobSchedulerBackgroundService>(_service).ExecuteTask;
		Assert.NotNull(executeTask);
		Assert.False(executeTask.IsFaulted);
	}

	[Fact]
	public async Task Stops_by_itself_when_no_schedule_is_on()
	{
		_nextDueAt = () => null;

		await _service.StartAsync(CancellationToken.None);
		await Next();

		var executeTask = Assert.IsType<JobSchedulerBackgroundService>(_service).ExecuteTask;
		Assert.NotNull(executeTask);
		await executeTask.WaitAsync(TimeSpan.FromSeconds(5));
	}

	// The service starts its wait a moment after the scheduler returns, so the clock is moved on until the wait is seen to end
	private async Task AdvanceUntilCalled(TimeSpan wait)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

		while (!_calls.Reader.TryRead(out _))
		{
			_time.Advance(wait);
			await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
		}
	}

	private async Task<DateTimeOffset> Next()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		return await _calls.Reader.ReadAsync(timeout.Token);
	}
}
