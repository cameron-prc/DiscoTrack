using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Playlists;
using DiscoTrack.Playlists.SyncPlaylists;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class SyncPlaylistsJobHandlerTests
{
	private readonly Mock<ISyncPlaylistsService> _syncPlaylists = new();
	private readonly Mock<IJobQueue> _jobQueue = new();
	private readonly List<Playlist> _playlists = [];
	private readonly List<Job> _enqueued = [];

	public SyncPlaylistsJobHandlerTests()
	{
		_syncPlaylists.Setup(sync => sync.Run(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SyncPlaylistsResponse(_playlists.ToList(), []));
		_jobQueue.Setup(queue => queue.Enqueue(It.IsAny<Job>(), It.IsAny<CancellationToken>()))
			.Callback((Job job, CancellationToken _) => _enqueued.Add(job))
			.Returns(Task.CompletedTask);
	}

	private SyncPlaylistsJobHandler Handler()
	{
		return new SyncPlaylistsJobHandler(_syncPlaylists.Object, _jobQueue.Object, NullLogger<SyncPlaylistsJobHandler>.Instance);
	}

	[Fact]
	public async Task Queues_a_bulk_copy_of_each_changed_playlist_the_provider_still_has()
	{
		var changed = Playlist("pl-road-trip");
		var unchanged = Playlist("pl-gym");
		unchanged.SnapshotId = "snap-1";
		unchanged.ImportedSnapshotId = "snap-1";
		unchanged.LastImportedAt = DateTimeOffset.UnixEpoch;
		var removed = Playlist("pl-old");
		removed.RemovedAt = DateTimeOffset.UnixEpoch;

		await Handler().Execute(new Job(JobType.SyncPlaylists), CancellationToken.None);

		var job = Assert.Single(_enqueued);
		Assert.Equal((JobType.SyncPlaylist, (PlaylistId?)changed.Id, JobPriority.Bulk), (job.Type, job.PlaylistId, job.Priority));
	}

	[Fact]
	public async Task Queues_each_copy_in_the_lane_of_the_playlists_provider()
	{
		Playlist("pl-road-trip");
		_playlists.Add(new Playlist { ExternalId = new YouTubePlaylistId("PLexampleRoadTrip0001"), Name = "Videos", Tracked = true });

		await Handler().Execute(new Job(JobType.SyncPlaylists), CancellationToken.None);

		Assert.Equal([JobLane.Spotify, JobLane.YouTube], _enqueued.Select(job => job.Lane));
	}

	[Fact]
	public async Task Asks_to_run_again_without_queueing_anything_when_the_playlists_cannot_be_refreshed()
	{
		Playlist("pl-road-trip");
		_syncPlaylists.Setup(sync => sync.Run(It.IsAny<CancellationToken>()))
			.ReturnsAsync(new List<ISyncPlaylistsError> { new UnableToReadPlaylistSourceError("not connected") });

		await Assert.ThrowsAsync<JobRetryException>(() => Handler().Execute(new Job(JobType.SyncPlaylists), CancellationToken.None));

		Assert.Empty(_enqueued);
	}

	private Playlist Playlist(string id)
	{
		var playlist = new Playlist { ExternalId = new SpotifyPlaylistId(id), Name = id, Tracked = true };
		_playlists.Add(playlist);

		return playlist;
	}
}
