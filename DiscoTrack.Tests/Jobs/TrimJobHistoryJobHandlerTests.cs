using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class TrimJobHistoryJobHandlerTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<IJobStore> _jobStore = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly JobSettings _settings = new() { KeepHistoryFor = TimeSpan.FromDays(30) };

	public TrimJobHistoryJobHandlerTests()
	{
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
	}

	private TrimJobHistoryJobHandler Handler()
	{
		return new TrimJobHistoryJobHandler(_jobStore.Object, _settings, _time.Object, NullLogger<TrimJobHistoryJobHandler>.Instance);
	}

	[Fact]
	public async Task Removes_the_jobs_that_ended_longer_ago_than_history_is_kept_for()
	{
		using var cts = new CancellationTokenSource();

		await Handler().Execute(new Job(JobType.TrimJobHistory), cts.Token);

		_jobStore.Verify(store => store.RemoveEndedBefore(Now.UtcDateTime.AddDays(-30), cts.Token), Times.Once);
	}

	[Fact]
	public async Task Removes_nothing_when_history_is_kept_for_ever()
	{
		_settings.KeepHistoryFor = TimeSpan.Zero;

		await Handler().Execute(new Job(JobType.TrimJobHistory), CancellationToken.None);

		_jobStore.Verify(store => store.RemoveEndedBefore(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Fails_when_the_jobs_cannot_be_removed()
	{
		_jobStore.Setup(store => store.RemoveEndedBefore(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(new InvalidOperationException("database is locked"));

		await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().Execute(new Job(JobType.TrimJobHistory), CancellationToken.None));
	}
}
