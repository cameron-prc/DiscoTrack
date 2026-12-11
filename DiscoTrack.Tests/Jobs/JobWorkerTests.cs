using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Playlists;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public sealed class JobWorkerTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
	private static readonly IReadOnlyCollection<JobType> Types = [JobType.SyncListenHistory, JobType.SyncPlaylist];

	private readonly Mock<IJobStore> _jobStore = new();
	private readonly Mock<IJobRunner> _runner = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly CancellationTokenSource _stopping = new();
	private readonly List<TimeSpan> _waits = [];
	private readonly ServiceProvider _provider;
	private readonly JobWorker _worker;

	public JobWorkerTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_jobStore.Setup(store => store.WorkAdded).Returns(7);

		// The worker is stopped the first time it sleeps, so each test sees what it did up to then
		_jobStore.Setup(store => store.WaitForWork(7, It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
			.Returns((long _, TimeSpan wait, CancellationToken _) =>
			{
				_waits.Add(wait);
				_stopping.Cancel();

				return Task.FromCanceled(_stopping.Token);
			});
		_provider = new ServiceCollection()
			.AddScoped(_ => _runner.Object)
			.BuildServiceProvider();
		_worker = new JobWorker(JobWorkerName.Spotify, Types, _jobStore.Object, _provider.GetRequiredService<IServiceScopeFactory>(), _time.Object, NullLogger<JobWorker>.Instance);
	}

	public void Dispose()
	{
		_stopping.Dispose();
		_provider.Dispose();
	}

	private Task RunUntilItSleeps()
	{
		return Assert.ThrowsAnyAsync<OperationCanceledException>(() => _worker.Run(_stopping.Token));
	}

	[Fact]
	public void Has_the_name_and_job_types_it_was_given()
	{
		Assert.Equal(JobWorkerName.Spotify, _worker.Name);
		Assert.Equal(Types, _worker.JobTypes);
	}

	[Fact]
	public async Task Runs_the_jobs_of_its_own_types_one_after_another_then_sleeps()
	{
		Job first = new Job(JobType.SyncListenHistory);
		Job second = new SyncPlaylistRequest(PlaylistId.New()).ToJob();
		_jobStore.SetupSequence(store => store.TakeNext(Types, Now.UtcDateTime, It.IsAny<CancellationToken>()))
			.ReturnsAsync(first)
			.ReturnsAsync(second)
			.ReturnsAsync((Job?)null);
		var ran = new List<Job>();
		_runner.Setup(runner => runner.Run(It.IsAny<Job>(), _stopping.Token))
			.Callback((Job job, CancellationToken _) => ran.Add(job))
			.Returns(Task.CompletedTask);

		await RunUntilItSleeps();

		Assert.Equal([first, second], ran);
		_jobStore.Verify(store => store.TakeNext(It.IsAny<IReadOnlyCollection<JobType>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
	}

	[Fact]
	public async Task Sleeps_until_the_wait_of_one_of_its_jobs_is_over()
	{
		_jobStore.Setup(store => store.NextDue(Types, Now.UtcDateTime, It.IsAny<CancellationToken>())).ReturnsAsync(Now.UtcDateTime.AddMinutes(2));

		await RunUntilItSleeps();

		Assert.Equal([TimeSpan.FromMinutes(2)], _waits);
	}

	[Fact]
	public async Task Sleeps_no_longer_than_an_hour_with_nothing_due()
	{
		await RunUntilItSleeps();

		Assert.Equal([TimeSpan.FromHours(1)], _waits);
	}

	[Fact]
	public async Task Takes_no_job_while_it_is_paused_and_sleeps_until_the_pause_ends()
	{
		_worker.Pause(Now.AddMinutes(5));

		await RunUntilItSleeps();

		Assert.Equal([TimeSpan.FromMinutes(5)], _waits);
		_jobStore.Verify(store => store.TakeNext(It.IsAny<IReadOnlyCollection<JobType>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task A_shorter_pause_does_not_cut_a_longer_one_short_and_a_longer_one_extends_it()
	{
		_worker.Pause(Now.AddMinutes(5));
		_worker.Pause(Now.AddMinutes(1));
		_worker.Pause(Now.AddMinutes(8));
		_worker.Pause(Now.AddMinutes(2));

		await RunUntilItSleeps();

		Assert.Equal([TimeSpan.FromMinutes(8)], _waits);
	}

	[Fact]
	public async Task Takes_jobs_again_once_its_pause_has_ended()
	{
		_worker.Pause(Now);

		await RunUntilItSleeps();

		_jobStore.Verify(store => store.TakeNext(Types, Now.UtcDateTime, It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public void AddJobs_puts_every_job_type_in_exactly_one_worker()
	{
		using var provider = new ServiceCollection()
			.AddSingleton(_jobStore.Object)
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddJobs()
			.BuildServiceProvider();

		var workers = provider.GetServices<IJobWorker>().ToList();

		Assert.Equal(Enum.GetValues<JobWorkerName>().Order(), workers.Select(worker => worker.Name).Order());
		Assert.Equal(Enum.GetValues<JobType>().Order(), workers.SelectMany(worker => worker.JobTypes).Order());
		Assert.All(workers, worker => Assert.Same(worker, provider.GetRequiredKeyedService<IJobWorker>(worker.Name)));
		Assert.Equal([JobType.SyncAlbumWithDiscography, JobType.SyncArtistWithDiscography], provider.GetRequiredKeyedService<IJobWorker>(JobWorkerName.MusicBrainz).JobTypes.Order());
		Assert.Equal([JobType.SyncListenHistory, JobType.SyncPlaylists, JobType.SyncPlaylist], provider.GetRequiredKeyedService<IJobWorker>(JobWorkerName.Spotify).JobTypes.Order());
	}
}
