using DiscoTrack.Discography;
using DiscoTrack.Discography.SyncAlbumWithDiscography;
using DiscoTrack.Discography.SyncArtistWithDiscography;
using DiscoTrack.Images;
using DiscoTrack.Images.GetImage;
using DiscoTrack.Jobs;
using DiscoTrack.Jobs.JobHandlers;
using DiscoTrack.Library.SyncLibrary;
using DiscoTrack.Playlists.AddPlaylist;
using DiscoTrack.Playlists.ImportPlaylist;
using DiscoTrack.Playlists.SyncPlaylists;
using DiscoTrack.Providers.ResolveProviderTracks;
using DiscoTrack.ListenHistory.SyncListenHistory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DiscoTrack;

public static class DependencyInjection
{
	public static IServiceCollection AddImages(this IServiceCollection services)
	{
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton(new ImageSettings());
		services.AddScoped<IGetImageService, GetImageService>();
		return services;
	}

	public static IServiceCollection AddJobs(this IServiceCollection services)
	{
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton(new JobSettings());
		services.AddSingleton<IJobScheduler, JobScheduler>();
		services.AddJobWorkers();
		services.AddScoped<SyncLibrary>();
		services.AddKeyedScoped<IJobHandler, SyncLibraryJobHandler>(JobType.SyncLibrary);
		services.AddScoped<IDiscographyAlbumResolver, DiscographyAlbumResolver>();
		services.AddScoped<ISyncAlbumWithDiscographyService,SyncAlbumWithDiscographyService>();
		services.AddKeyedScoped<IJobHandler, SyncAlbumWithDiscographyJobHandler>(JobType.SyncAlbumWithDiscography);
		services.AddScoped<IDiscographyArtistResolver, DiscographyArtistResolver>();
		services.AddScoped<ISyncArtistWithDiscographyService, SyncArtistWithDiscographyService>();
		services.AddKeyedScoped<IJobHandler, SyncArtistWithDiscographyJobHandler>(JobType.SyncArtistWithDiscography);
		services.AddKeyedScoped<IJobHandler, SyncAllArtistsWithDiscographyJobHandler>(JobType.SyncAllArtistsWithDiscography);
		services.AddKeyedScoped<IJobHandler, SyncAllArtistsWithDiscographyJobHandler>(JobType.SyncDueArtistsWithDiscography);
		services.AddScoped<ISyncListenHistoryService, SyncListenHistoryService>();
		services.AddScoped<IResolveProviderTracksService, ResolveProviderTracksService>();
		services.AddKeyedScoped<IJobHandler, SyncListenHistoryJobHandler>(JobType.SyncListenHistory);
		services.AddScoped<ISyncPlaylistsService, SyncPlaylistsService>();
		services.AddScoped<IImportPlaylistService, ImportPlaylistService>();
		services.AddScoped<IAddPlaylistService, AddPlaylistService>();
		services.AddKeyedScoped<IJobHandler, SyncPlaylistsJobHandler>(JobType.SyncPlaylists);
		services.AddKeyedScoped<IJobHandler, SyncPlaylistJobHandler>(JobType.SyncPlaylist);
		services.AddKeyedScoped<IJobHandler, TrimJobHistoryJobHandler>(JobType.TrimJobHistory);
		services.AddScoped<IJobRunner, JobRunner>();
		return services;
	}

	/// <summary>The workers, and which job types run in each. Every job type is listed under exactly one worker.</summary>
	public static IServiceCollection AddJobWorkers(this IServiceCollection services)
	{
		services.TryAddSingleton(TimeProvider.System);

		return services
			.AddJobWorker(JobWorkerName.MusicBrainz, JobType.SyncAlbumWithDiscography, JobType.SyncArtistWithDiscography)
			.AddJobWorker(JobWorkerName.Spotify, JobType.SyncListenHistory, JobType.SyncPlaylists, JobType.SyncPlaylist)
			.AddJobWorker(JobWorkerName.Local, JobType.SyncLibrary, JobType.SyncAllArtistsWithDiscography, JobType.SyncDueArtistsWithDiscography, JobType.TrimJobHistory);
	}

	// A worker is found by its name, by whatever pauses it, and with the others, by whatever runs them
	private static IServiceCollection AddJobWorker(this IServiceCollection services, JobWorkerName name, params JobType[] jobTypes)
	{
		return services
			.AddKeyedSingleton<IJobWorker>(name, (provider, _) => ActivatorUtilities.CreateInstance<JobWorker>(provider, name, jobTypes))
			.AddSingleton(provider => provider.GetRequiredKeyedService<IJobWorker>(name));
	}
}
