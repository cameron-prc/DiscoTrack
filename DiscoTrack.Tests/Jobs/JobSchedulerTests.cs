using DiscoTrack.Jobs;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class JobSchedulerTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<IJobQueue> _jobQueue = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly Dictionary<JobType, DateTimeOffset> _lastRuns = [];
	private readonly List<Job> _enqueued = [];
	private readonly JobSettings _settings = new()
	{
		Schedules = new()
		{
			[JobType.SyncListenHistory] = TimeSpan.FromHours(1),
			[JobType.SyncPlaylists] = TimeSpan.FromHours(6),
			[JobType.SyncDueArtistsWithDiscography] = TimeSpan.FromHours(2),
		},
	};

	public JobSchedulerTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_jobQueue.Setup(queue => queue.GetLastScheduledRuns(It.IsAny<CancellationToken>())).ReturnsAsync(() => _lastRuns.ToDictionary());
		_jobQueue.Setup(queue => queue.SaveLastScheduledRun(It.IsAny<JobType>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
			.Callback((JobType jobType, DateTimeOffset ranAt, CancellationToken _) => _lastRuns[jobType] = ranAt)
			.Returns(Task.CompletedTask);
		_jobQueue.Setup(queue => queue.Enqueue(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Callback((Job job, CancellationToken _) => _enqueued.Add(job))
			.Returns(Task.CompletedTask);
	}

	private JobScheduler JobScheduler()
	{
		return new JobScheduler(_settings, _jobQueue.Object, _time.Object, NullLogger<JobScheduler>.Instance);
	}

	[Fact]
	public async Task GetSchedules_lists_each_schedule_with_its_interval_and_when_it_last_ran()
	{
		_lastRuns[JobType.SyncPlaylists] = Now.AddHours(-2);

		var schedules = await JobScheduler().GetSchedules(CancellationToken.None);

		Assert.Equal(
			[
				new JobSchedule(JobType.SyncDueArtistsWithDiscography, TimeSpan.FromHours(2), null),
				new JobSchedule(JobType.SyncListenHistory, TimeSpan.FromHours(1), null),
				new JobSchedule(JobType.SyncPlaylists, TimeSpan.FromHours(6), Now.AddHours(-2)),
			],
			schedules);
		Assert.Null(schedules[0].NextDueAt);
		Assert.Equal(Now.AddHours(4), schedules[2].NextDueAt);
	}

	[Fact]
	public async Task GetSchedules_lists_the_job_history_trim_when_it_is_on()
	{
		_settings.Schedules[JobType.TrimJobHistory] = TimeSpan.FromDays(1);

		var schedules = await JobScheduler().GetSchedules(CancellationToken.None);

		Assert.Equal(new JobSchedule(JobType.TrimJobHistory, TimeSpan.FromDays(1), null), schedules[^1]);
	}

	[Fact]
	public async Task GetSchedules_leaves_out_a_schedule_set_to_zero()
	{
		_settings.Schedules[JobType.SyncPlaylists] = TimeSpan.Zero;

		var schedules = await JobScheduler().GetSchedules(CancellationToken.None);

		Assert.Equal([JobType.SyncDueArtistsWithDiscography, JobType.SyncListenHistory], schedules.Select(schedule => schedule.JobType));
	}

	[Fact]
	public async Task EnqueueDue_queues_every_schedule_that_has_never_run_as_scheduled_work_and_records_when()
	{
		var nextDueAt = await JobScheduler().EnqueueDue(CancellationToken.None);

		Assert.Equal([JobType.SyncDueArtistsWithDiscography, JobType.SyncListenHistory, JobType.SyncPlaylists], _enqueued.Select(job => job.Type));
		Assert.All(_enqueued, job => Assert.Equal(JobPriority.Scheduled, job.Priority));
		Assert.All(_lastRuns.Values, ranAt => Assert.Equal(Now, ranAt));
		Assert.Equal(3, _lastRuns.Count);
		Assert.Equal(Now.AddHours(1), nextDueAt);
	}

	[Fact]
	public async Task EnqueueDue_queues_only_what_is_due_and_returns_when_the_next_schedule_comes_due()
	{
		_lastRuns[JobType.SyncListenHistory] = Now.AddHours(-1);
		_lastRuns[JobType.SyncPlaylists] = Now.AddHours(-5).AddMinutes(-30);
		_lastRuns[JobType.SyncDueArtistsWithDiscography] = Now.AddMinutes(-119);

		var nextDueAt = await JobScheduler().EnqueueDue(CancellationToken.None);

		Assert.Equal(JobType.SyncListenHistory, Assert.Single(_enqueued).Type);
		Assert.Equal(Now, _lastRuns[JobType.SyncListenHistory]);
		Assert.Equal(Now.AddHours(-5).AddMinutes(-30), _lastRuns[JobType.SyncPlaylists]);
		Assert.Equal(Now.AddMinutes(1), nextDueAt);
	}

	[Fact]
	public async Task EnqueueDue_queues_nothing_when_nothing_is_due()
	{
		_lastRuns[JobType.SyncListenHistory] = Now.AddMinutes(-10);
		_lastRuns[JobType.SyncPlaylists] = Now.AddMinutes(-10);
		_lastRuns[JobType.SyncDueArtistsWithDiscography] = Now.AddMinutes(-10);

		var nextDueAt = await JobScheduler().EnqueueDue(CancellationToken.None);

		Assert.Empty(_enqueued);
		Assert.Equal(Now.AddMinutes(50), nextDueAt);
		_jobQueue.Verify(queue => queue.SaveLastScheduledRun(It.IsAny<JobType>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task EnqueueDue_does_not_queue_a_schedule_that_is_off_and_returns_null_when_all_are_off()
	{
		_settings.Schedules.Clear();

		var nextDueAt = await JobScheduler().EnqueueDue(CancellationToken.None);

		Assert.Null(nextDueAt);
		Assert.Empty(_enqueued);
	}

	[Fact]
	public async Task EnqueueDue_does_not_record_a_run_for_a_job_that_could_not_be_queued()
	{
		_jobQueue.Setup(queue => queue.Enqueue(It.IsAny<Job>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database is locked"));

		await Assert.ThrowsAsync<InvalidOperationException>(() => JobScheduler().EnqueueDue(CancellationToken.None));

		Assert.Empty(_lastRuns);
	}
}
