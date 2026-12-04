using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class SyncAllArtistsWithDiscographyJobHandlerTests
{
	private readonly Mock<ICatalogue> _catalogue = new();
	private readonly Mock<IJobQueue> _jobQueue = new();
	private readonly List<Job> _enqueued = [];
	private readonly Artist _tool = new() { Name = "Tool", Tracked = true };
	private readonly Artist _puscifer = new() { Name = "Puscifer", Tracked = true };

	public SyncAllArtistsWithDiscographyJobHandlerTests()
	{
		_catalogue.Setup(catalogue => catalogue.GetArtists(It.IsAny<CancellationToken>())).ReturnsAsync([_tool, _puscifer]);
		_jobQueue.Setup(queue => queue.Enqueue(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Callback((Job job, CancellationToken _) => _enqueued.Add(job))
			.Returns(Task.CompletedTask);
	}

	private SyncAllArtistsWithDiscographyJobHandler Handler()
	{
		return new SyncAllArtistsWithDiscographyJobHandler(_catalogue.Object, _jobQueue.Object, NullLogger<SyncAllArtistsWithDiscographyJobHandler>.Instance);
	}

	[Fact]
	public async Task Queues_a_bulk_discography_sync_for_every_tracked_artist_in_order()
	{
		await Handler().Execute(CancellationToken.None);

		Assert.Equal([(ArtistId?)_tool.Id, _puscifer.Id], _enqueued.Select(job => job.ArtistId));
		Assert.All(_enqueued, job => Assert.Equal((JobType.SyncArtistWithDiscography, JobPriority.Bulk, JobLane.MusicBrainz), (job.Type, job.Priority, job.Lane)));
	}

	[Fact]
	public async Task Does_not_queue_an_untracked_artist()
	{
		_puscifer.Tracked = false;

		await Handler().Execute(CancellationToken.None);

		Assert.Equal(_tool.Id, Assert.Single(_enqueued).ArtistId);
	}

	[Fact]
	public async Task Fails_when_the_catalogue_cannot_be_read()
	{
		_catalogue.Setup(catalogue => catalogue.GetArtists(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database is locked"));

		await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().Execute(CancellationToken.None));

		Assert.Empty(_enqueued);
	}
}
