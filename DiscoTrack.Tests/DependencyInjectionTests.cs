using DiscoTrack.Catalogue;
using DiscoTrack.Discography;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Library;
using DiscoTrack.ListenHistory;
using DiscoTrack.Providers.ResolveProviderTracks;
using DiscoTrack.ListenHistory.SyncListenHistory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DiscoTrack.Playlists;
using DiscoTrack.Playlists.AddPlaylist;
using DiscoTrack.Playlists.ImportPlaylist;
using DiscoTrack.Playlists.SyncPlaylists;
using Moq;

namespace DiscoTrack.Tests;

public class DependencyInjectionTests
{
	[Fact]
	public void AddJobs_resolves_a_job_runner_with_the_sync_library_handler()
	{
		using var scope = BuildProvider().CreateScope();

		var runner = scope.ServiceProvider.GetRequiredService<IJobRunner>();
		var handler = scope.ServiceProvider.GetRequiredService<IJobHandler<SyncLibraryRequest>>();

		Assert.IsType<JobRunner>(runner);
		Assert.IsType<SyncLibraryJobHandler>(handler);
	}

	[Fact]
	public void AddJobs_resolves_the_sync_discography_album_handler()
	{
		using var scope = BuildProvider().CreateScope();

		var handler = scope.ServiceProvider.GetRequiredService<IJobHandler<SyncAlbumWithDiscographyRequest>>();

		Assert.IsType<SyncAlbumWithDiscographyJobHandler>(handler);
	}

	[Fact]
	public void AddJobs_resolves_the_discography_album_resolver()
	{
		using var scope = BuildProvider().CreateScope();

		var resolver = scope.ServiceProvider.GetRequiredService<IDiscographyAlbumResolver>();

		Assert.IsType<DiscographyAlbumResolver>(resolver);
	}

	[Fact]
	public void AddJobs_resolves_the_sync_discography_artist_handler()
	{
		using var scope = BuildProvider().CreateScope();

		var handler = scope.ServiceProvider.GetRequiredService<IJobHandler<SyncArtistWithDiscographyRequest>>();
		var resolver = scope.ServiceProvider.GetRequiredService<IDiscographyArtistResolver>();

		Assert.IsType<SyncArtistWithDiscographyJobHandler>(handler);
		Assert.IsType<DiscographyArtistResolver>(resolver);
	}

	[Fact]
	public void AddJobs_resolves_the_sync_all_artists_handler()
	{
		using var scope = BuildProvider().CreateScope();

		var handler = scope.ServiceProvider.GetRequiredService<IJobHandler<SyncAllArtistsWithDiscographyRequest>>();
		var dueHandler = scope.ServiceProvider.GetRequiredService<IJobHandler<SyncDueArtistsWithDiscographyRequest>>();

		Assert.IsType<SyncAllArtistsWithDiscographyJobHandler>(handler);
		Assert.IsType<SyncAllArtistsWithDiscographyJobHandler>(dueHandler);
	}

	[Fact]
	public void AddJobs_resolves_the_sync_listen_history_handler_and_service()
	{
		using var scope = BuildProvider().CreateScope();

		var handler = scope.ServiceProvider.GetRequiredService<IJobHandler<SyncListenHistoryRequest>>();
		var service = scope.ServiceProvider.GetRequiredService<ISyncListenHistoryService>();

		Assert.IsType<SyncListenHistoryJobHandler>(handler);
		Assert.IsType<SyncListenHistoryService>(service);
		Assert.IsType<ResolveProviderTracksService>(scope.ServiceProvider.GetRequiredService<IResolveProviderTracksService>());
	}

	[Fact]
	public void AddJobs_resolves_the_playlist_handlers_and_services()
	{
		using var scope = BuildProvider().CreateScope();

		Assert.IsType<SyncPlaylistsJobHandler>(scope.ServiceProvider.GetRequiredService<IJobHandler<SyncPlaylistsRequest>>());
		Assert.IsType<SyncPlaylistJobHandler>(scope.ServiceProvider.GetRequiredService<IJobHandler<SyncPlaylistRequest>>());
		Assert.IsType<SyncPlaylistsService>(scope.ServiceProvider.GetRequiredService<ISyncPlaylistsService>());
		Assert.IsType<ImportPlaylistService>(scope.ServiceProvider.GetRequiredService<IImportPlaylistService>());
		Assert.IsType<AddPlaylistService>(scope.ServiceProvider.GetRequiredService<IAddPlaylistService>());
	}

	[Fact]
	public void AddJobs_resolves_the_scheduler_with_the_default_schedule_settings()
	{
		using var scope = BuildProvider().CreateScope();

		Assert.IsType<JobScheduler>(scope.ServiceProvider.GetRequiredService<IJobScheduler>());
		Assert.Equal(TimeSpan.FromHours(1), scope.ServiceProvider.GetRequiredService<JobSettings>().Schedules[JobType.SyncListenHistory]);
	}

	[Fact]
	public void AddJobs_resolves_the_trim_job_history_handler_with_the_default_job_settings()
	{
		using var scope = BuildProvider().CreateScope();

		Assert.IsType<TrimJobHistoryJobHandler>(scope.ServiceProvider.GetRequiredService<IJobHandler<TrimJobHistoryRequest>>());
		Assert.Equal((TimeSpan.FromHours(2), TimeSpan.FromDays(30)), (scope.ServiceProvider.GetRequiredService<JobSettings>().TimeLimit, scope.ServiceProvider.GetRequiredService<JobSettings>().KeepHistoryFor));
	}

	[Fact]
	public void AddImages_resolves_the_image_service_with_the_default_settings()
	{
		using var provider = new ServiceCollection()
			.AddSingleton(Mock.Of<ICatalogue>())
			.AddSingleton(Mock.Of<DiscoTrack.Images.IImageSource>())
			.AddSingleton(Mock.Of<DiscoTrack.Images.IImageCache>())
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddImages()
			.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		using var scope = provider.CreateScope();

		Assert.IsType<DiscoTrack.Images.GetImage.GetImageService>(scope.ServiceProvider.GetRequiredService<DiscoTrack.Images.GetImage.IGetImageService>());
		Assert.Equal(600, scope.ServiceProvider.GetRequiredService<DiscoTrack.Images.ImageSettings>().Size);
	}

	private static ServiceProvider BuildProvider()
	{
		return new ServiceCollection()
			.AddSingleton(Mock.Of<ICatalogue>())
			.AddSingleton(Mock.Of<ILibrarySource>())
			.AddSingleton(Mock.Of<IDiscographySource>())
			.AddSingleton(Mock.Of<IListenHistorySource>())
			.AddSingleton(Mock.Of<IListenHistory>())
			.AddSingleton(Mock.Of<IPlaylistSource>())
			.AddSingleton(Mock.Of<IPlaylists>())
			.AddSingleton(Mock.Of<IJobStore>())
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddJobs()
			.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	[Fact]
	public void AddJobs_registers_every_job_type_once()
	{
		using var scope = BuildProvider().CreateScope();

		Assert.Equal(Enum.GetValues<JobType>().Order(), scope.ServiceProvider.GetServices<JobRegistration>().Select(registration => registration.Type).Order());
	}
}
