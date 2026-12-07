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
using DiscoTrack.Schedules;
using DiscoTrack.ListenHistory.SyncListenHistory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
		services.TryAddSingleton<ILanePauses, LanePauses>();
		services.TryAddSingleton(new ScheduleSettings());
		services.TryAddSingleton(new JobSettings());
		services.AddScoped<IScheduler, Scheduler>();
		services.AddScoped<SyncLibrary>();
		services.AddScoped<ISyncLibraryHandler, SyncLibraryJobHandler>();
		services.AddScoped<IDiscographyAlbumResolver, DiscographyAlbumResolver>();
		services.AddScoped<ISyncAlbumWithDiscographyService,SyncAlbumWithDiscographyService>();
		services.AddScoped<ISyncAlbumWithDiscographyJobHandler, SyncAlbumWithDiscographyJobHandler>();
		services.AddScoped<IDiscographyArtistResolver, DiscographyArtistResolver>();
		services.AddScoped<ISyncArtistWithDiscographyService, SyncArtistWithDiscographyService>();
		services.AddScoped<ISyncArtistWithDiscographyJobHandler, SyncArtistWithDiscographyJobHandler>();
		services.AddScoped<ISyncAllArtistsWithDiscographyJobHandler, SyncAllArtistsWithDiscographyJobHandler>();
		services.AddScoped<ISyncListenHistoryService, SyncListenHistoryService>();
		services.AddScoped<IResolveProviderTracksService, ResolveProviderTracksService>();
		services.AddScoped<ISyncListenHistoryJobHandler, SyncListenHistoryJobHandler>();
		services.AddScoped<ISyncPlaylistsService, SyncPlaylistsService>();
		services.AddScoped<IImportPlaylistService, ImportPlaylistService>();
		services.AddScoped<IAddPlaylistService, AddPlaylistService>();
		services.AddScoped<ISyncPlaylistsJobHandler, SyncPlaylistsJobHandler>();
		services.AddScoped<ISyncPlaylistJobHandler, SyncPlaylistJobHandler>();
		services.AddScoped<ITrimJobHistoryJobHandler, TrimJobHistoryJobHandler>();
		services.AddScoped<IJobRunner, JobRunner>();
		return services;
	}
}
