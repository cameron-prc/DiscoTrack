using DiscoTrack.Artists;
using DiscoTrack.Catalogue;
using DiscoTrack.Common;
using DiscoTrack.Discography.SyncArtistWithDiscography;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.Logging;
using Moq;

namespace DiscoTrack.Tests.Jobs;

public class SyncArtistWithDiscographyJobHandlerTests
{
	private readonly Mock<ISyncArtistWithDiscographyService> _sync = new();
	private readonly Mock<ILogger<SyncArtistWithDiscographyJobHandler>> _logger = new();
	private readonly ArtistId _artistId = ArtistId.New();

	private SyncArtistWithDiscographyJobHandler Handler()
	{
		return new SyncArtistWithDiscographyJobHandler(_sync.Object, _logger.Object);
	}

	[Fact]
	public async Task Syncs_the_artist_and_logs_the_outcome()
	{
		using var cts = new CancellationTokenSource();
		var artist = new Artist { Id = _artistId, Name = "Tool" };
		_sync.Setup(sync => sync.Run(_artistId, cts.Token))
			.ReturnsAsync(new SyncArtistWithDiscographyResponse(artist, [], [], [], [], [], null));

		await Handler().Execute(new Job(JobType.SyncArtistWithDiscography, _artistId), cts.Token);

		_sync.Verify(sync => sync.Run(_artistId, cts.Token), Times.Once);
		VerifyLogged(LogLevel.Information, Times.Once());
		VerifyLogged(LogLevel.Error, Times.Never());
	}

	[Fact]
	public async Task Logs_each_error_the_sync_returns_and_fails_the_job()
	{
		_sync.Setup(sync => sync.Run(_artistId, It.IsAny<CancellationToken>()))
			.ReturnsAsync(Either<IList<ISyncArtistWithDiscographyError>, SyncArtistWithDiscographyResponse>.Left(
				[new UnableToSaveArtistError("database is locked"), new UnableToFindDiscographyArtistError()]));

		var exception = await Assert.ThrowsAsync<JobFailedException>(() => Handler().Execute(new Job(JobType.SyncArtistWithDiscography, _artistId), CancellationToken.None));

		Assert.Equal(["An artist could not be saved: database is locked", "The discography has no matching artist"], exception.Errors);
		VerifyLogged(LogLevel.Error, Times.Exactly(2));
		VerifyLogged(LogLevel.Information, Times.Never());
	}

	private void VerifyLogged(LogLevel level, Times times)
	{
		_logger.Verify(
			logger => logger.Log(level, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
			times);
	}

	[Fact]
	public async Task Fails_the_job_for_good_when_it_has_no_artist_id()
	{
		await Assert.ThrowsAsync<JobFailedException>(() => Handler().Execute(new Job(JobType.SyncArtistWithDiscography), CancellationToken.None));
	}

	[Fact]
	public async Task Asks_for_the_job_to_run_again_with_the_catalogues_reason_when_something_else_changed_what_was_being_saved()
	{
		_sync.Setup(sync => sync.Run(_artistId, It.IsAny<CancellationToken>()))
			.ReturnsAsync(Either<IList<ISyncArtistWithDiscographyError>, SyncArtistWithDiscographyResponse>.Left(
				[new CatalogueConflictError("Tool was changed by something else after it was read")]));

		var exception = await Assert.ThrowsAsync<JobRetryException>(() => Handler().Execute(new Job(JobType.SyncArtistWithDiscography, _artistId), CancellationToken.None));

		Assert.Equal(["Tool was changed by something else after it was read"], exception.Errors);
	}
}
