using DiscoTrack.ExternalIds;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Playlists;
using DiscoTrack.Playlists.ImportPlaylist;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class SyncPlaylistJobHandlerTests
{
	private readonly Mock<IImportPlaylistService> _importPlaylist = new();
	private readonly Playlist _playlist = new() { ExternalId = new SpotifyPlaylistId("pl-road-trip"), Name = "Road Trip" };

	private SyncPlaylistJobHandler Handler()
	{
		return new SyncPlaylistJobHandler(_importPlaylist.Object, NullLogger<SyncPlaylistJobHandler>.Instance);
	}

	[Fact]
	public async Task Copies_the_playlist_whether_or_not_it_has_changed()
	{
		using var cts = new CancellationTokenSource();
		_importPlaylist.Setup(import => import.Run(_playlist.Id, false, cts.Token)).ReturnsAsync(new ImportPlaylistResponse(_playlist, true, 2, 2, 0, []));

		await Handler().Execute(new Job(JobType.SyncPlaylist, _playlist), cts.Token);

		_importPlaylist.Verify(import => import.Run(_playlist.Id, false, cts.Token), Times.Once);
	}

	[Fact]
	public async Task Fails_the_job_for_good_when_the_playlist_is_not_there()
	{
		_importPlaylist.Setup(import => import.Run(_playlist.Id, false, It.IsAny<CancellationToken>()))
			.ReturnsAsync(new List<IImportPlaylistError> { new UnableToFindPlaylistError() });

		await Assert.ThrowsAsync<JobFailedException>(() => Handler().Execute(new Job(JobType.SyncPlaylist, _playlist), CancellationToken.None));
	}

	[Fact]
	public async Task Asks_for_the_job_to_run_again_when_the_import_fails_for_any_other_reason()
	{
		_importPlaylist.Setup(import => import.Run(_playlist.Id, false, It.IsAny<CancellationToken>()))
			.ReturnsAsync(new List<IImportPlaylistError> { new UnableToReadPlaylistItemsFromSourceError("not connected") });

		await Assert.ThrowsAsync<JobRetryException>(() => Handler().Execute(new Job(JobType.SyncPlaylist, _playlist), CancellationToken.None));
	}

	[Fact]
	public async Task Fails_the_job_for_good_when_it_has_no_playlist_id()
	{
		await Assert.ThrowsAsync<JobFailedException>(() => Handler().Execute(new Job(JobType.SyncPlaylist), CancellationToken.None));
	}
}
