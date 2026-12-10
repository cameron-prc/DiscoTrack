using DiscoTrack.Common;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.ExternalIds;
using DiscoTrack.ListenHistory;
using DiscoTrack.Providers;
using DiscoTrack.Providers.ResolveProviderTracks;
using DiscoTrack.ListenHistory.SyncListenHistory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class SyncListenHistoryJobHandlerTests
{
	private readonly Mock<ISyncListenHistoryService> _service = new();
	private readonly Mock<IResolveProviderTracksService> _resolvePlays = new();

	public SyncListenHistoryJobHandlerTests()
	{
		_resolvePlays.Setup(resolve => resolve.Run(It.IsAny<IReadOnlyList<ProviderTrack>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new ResolveProviderTracksResponse([], [], []));
	}

	private SyncListenHistoryJobHandler Handler()
	{
		return new SyncListenHistoryJobHandler(_service.Object, _resolvePlays.Object, NullLogger<SyncListenHistoryJobHandler>.Instance);
	}

	[Fact]
	public async Task Resolves_the_plays_the_sync_added()
	{
		using var cts = new CancellationTokenSource();
		IReadOnlyList<Play> added = [new Play { PlayedAt = DateTimeOffset.UnixEpoch, Track = new ProviderTrack { Id = new SpotifyTrackId("trk-1"), Title = "Genesis" } }];
		_service.Setup(service => service.Run(cts.Token)).ReturnsAsync(new SyncListenHistoryResponse(FetchedPlays: 3, AddedPlays: added, After: null));

		await Handler().Execute(new Job(JobType.SyncListenHistory), cts.Token);

		_resolvePlays.Verify(resolve => resolve.Run(It.Is<IReadOnlyList<ProviderTrack>>(tracks => tracks.SequenceEqual(added.Select(play => play.Track))), cts.Token), Times.Once);
	}

	[Fact]
	public async Task Fails_the_job_when_the_added_plays_cannot_be_resolved()
	{
		_service.Setup(service => service.Run(It.IsAny<CancellationToken>())).ReturnsAsync(new SyncListenHistoryResponse(0, [], null));
		_resolvePlays.Setup(resolve => resolve.Run(It.IsAny<IReadOnlyList<ProviderTrack>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new List<IResolveProviderTracksError> { new UnableToReadCatalogueError("database is locked") });

		await Assert.ThrowsAsync<JobRetryException>(() => Handler().Execute(new Job(JobType.SyncListenHistory), CancellationToken.None));
	}

	[Fact]
	public async Task Does_not_resolve_anything_when_the_sync_fails()
	{
		_service.Setup(service => service.Run(It.IsAny<CancellationToken>()))
			.ReturnsAsync(new List<ISyncListenHistoryError> { new UnableToReadListenHistorySourceError("Spotify is not connected.") });

		await Assert.ThrowsAsync<JobRetryException>(() => Handler().Execute(new Job(JobType.SyncListenHistory), CancellationToken.None));

		_resolvePlays.Verify(resolve => resolve.Run(It.IsAny<IReadOnlyList<ProviderTrack>>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task Runs_the_listen_history_sync_with_the_jobs_cancellation_token()
	{
		using var cts = new CancellationTokenSource();
		_service.Setup(service => service.Run(cts.Token))
			.ReturnsAsync(new SyncListenHistoryResponse(FetchedPlays: 3, AddedPlays: [], After: null));

		await Handler().Execute(new Job(JobType.SyncListenHistory), cts.Token);

		_service.Verify(service => service.Run(cts.Token), Times.Once);
	}

	[Fact]
	public async Task Fails_the_job_when_the_sync_returns_errors()
	{
		_service.Setup(service => service.Run(It.IsAny<CancellationToken>()))
			.ReturnsAsync(new List<ISyncListenHistoryError> { new UnableToReadListenHistorySourceError("Spotify is not connected.") });

		var exception = await Assert.ThrowsAsync<JobRetryException>(() => Handler().Execute(new Job(JobType.SyncListenHistory), CancellationToken.None));

		Assert.Equal("Listen history sync failed with 1 errors", exception.Message);
		Assert.Equal(["Plays could not be read from the provider: Spotify is not connected."], exception.Errors);
	}
}
