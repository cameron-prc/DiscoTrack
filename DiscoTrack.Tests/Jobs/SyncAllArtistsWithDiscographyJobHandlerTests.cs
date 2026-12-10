using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.Discography;
using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class SyncAllArtistsWithDiscographyJobHandlerTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly Mock<ICatalogue> _catalogue = new();
	private readonly Mock<IJobQueue> _jobQueue = new();
	private readonly Mock<IDiscographySource> _discographySource = new();
	private readonly Mock<TimeProvider> _time = new();
	private readonly JobSettings _settings = new() { ArtistDiscographyMaxAge = TimeSpan.FromDays(7) };
	private readonly List<Job> _enqueued = [];
	private readonly Artist _tool = new() { Name = "Tool", Tracked = true };
	private readonly Artist _puscifer = new() { Name = "Puscifer", Tracked = true };

	public SyncAllArtistsWithDiscographyJobHandlerTests()
	{
		_catalogue.Setup(catalogue => catalogue.GetArtists(It.IsAny<CancellationToken>())).ReturnsAsync([_tool, _puscifer]);
		_discographySource.Setup(source => source.ArtistProvider).Returns(Provider.MusicBrainzArtist);
		_time.Setup(time => time.GetUtcNow()).Returns(Now);
		_jobQueue.Setup(queue => queue.Enqueue(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Callback((Job job, CancellationToken _) => _enqueued.Add(job))
			.Returns(Task.CompletedTask);
	}

	private SyncAllArtistsWithDiscographyJobHandler Handler()
	{
		return new SyncAllArtistsWithDiscographyJobHandler(_catalogue.Object, _jobQueue.Object, _discographySource.Object, _settings, _time.Object, NullLogger<SyncAllArtistsWithDiscographyJobHandler>.Instance);
	}

	[Fact]
	public async Task Queues_a_bulk_discography_sync_for_every_tracked_artist_in_order()
	{
		_tool.SetLastScannedAt(Provider.MusicBrainzArtist, Now);

		await Handler().Execute(new Job(JobType.SyncAllArtistsWithDiscography), CancellationToken.None);

		Assert.Equal([(ArtistId?)_tool.Id, _puscifer.Id], _enqueued.Select(job => job.ArtistId));
		Assert.All(_enqueued, job => Assert.Equal((JobType.SyncArtistWithDiscography, JobPriority.Bulk, JobLane.MusicBrainz), (job.Type, job.Priority, job.Lane)));
	}

	[Fact]
	public async Task Does_not_queue_an_untracked_artist()
	{
		_puscifer.Tracked = false;

		await Handler().Execute(new Job(JobType.SyncAllArtistsWithDiscography), CancellationToken.None);

		Assert.Equal(_tool.Id, Assert.Single(_enqueued).ArtistId);
	}

	[Fact]
	public async Task Due_only_queues_an_artist_never_synced_with_the_discography()
	{
		_tool.SetLastScannedAt(Provider.MusicBrainzArtist, Now.AddDays(-1));
		_puscifer.SetLastScannedAt(Provider.Subsonic, Now.AddDays(-1));

		await Handler().Execute(new Job(JobType.SyncDueArtistsWithDiscography), CancellationToken.None);

		Assert.Equal(_puscifer.Id, Assert.Single(_enqueued).ArtistId);
	}

	[Fact]
	public async Task Due_only_queues_an_artist_whose_last_sync_is_as_old_as_the_allowed_age_and_no_newer_one()
	{
		_tool.SetLastScannedAt(Provider.MusicBrainzArtist, Now.AddDays(-7));
		_puscifer.SetLastScannedAt(Provider.MusicBrainzArtist, Now.AddDays(-7).AddSeconds(1));

		await Handler().Execute(new Job(JobType.SyncDueArtistsWithDiscography), CancellationToken.None);

		Assert.Equal(_tool.Id, Assert.Single(_enqueued).ArtistId);
	}

	[Fact]
	public async Task Due_only_does_not_queue_an_untracked_artist_however_old_its_sync()
	{
		_tool.Tracked = false;
		_puscifer.SetLastScannedAt(Provider.MusicBrainzArtist, Now);

		await Handler().Execute(new Job(JobType.SyncDueArtistsWithDiscography), CancellationToken.None);

		Assert.Empty(_enqueued);
	}

	[Fact]
	public async Task Fails_when_the_catalogue_cannot_be_read()
	{
		_catalogue.Setup(catalogue => catalogue.GetArtists(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database is locked"));

		await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().Execute(new Job(JobType.SyncAllArtistsWithDiscography), CancellationToken.None));

		Assert.Empty(_enqueued);
	}
}
