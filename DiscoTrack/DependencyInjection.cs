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
		services.AddJob<SyncLibraryRequest, SyncLibraryJobHandler>(JobWorkerName.Local);
		services.AddScoped<IDiscographyAlbumResolver, DiscographyAlbumResolver>();
		services.AddScoped<ISyncAlbumWithDiscographyService,SyncAlbumWithDiscographyService>();
		services.AddJob<SyncAlbumWithDiscographyRequest, SyncAlbumWithDiscographyJobHandler>(JobWorkerName.MusicBrainz);
		services.AddScoped<IDiscographyArtistResolver, DiscographyArtistResolver>();
		services.AddScoped<ISyncArtistWithDiscographyService, SyncArtistWithDiscographyService>();
		services.AddJob<SyncArtistWithDiscographyRequest, SyncArtistWithDiscographyJobHandler>(JobWorkerName.MusicBrainz);
		services.AddJob<SyncAllArtistsWithDiscographyRequest, SyncAllArtistsWithDiscographyJobHandler>(JobWorkerName.Local);
		services.AddJob<SyncDueArtistsWithDiscographyRequest, SyncAllArtistsWithDiscographyJobHandler>(JobWorkerName.Local);
		services.AddScoped<ISyncListenHistoryService, SyncListenHistoryService>();
		services.AddScoped<IResolveProviderTracksService, ResolveProviderTracksService>();
		services.AddJob<SyncListenHistoryRequest, SyncListenHistoryJobHandler>(JobWorkerName.Spotify);
		services.AddScoped<ISyncPlaylistsService, SyncPlaylistsService>();
		services.AddScoped<IImportPlaylistService, ImportPlaylistService>();
		services.AddScoped<IAddPlaylistService, AddPlaylistService>();
		services.AddJob<SyncPlaylistsRequest, SyncPlaylistsJobHandler>(JobWorkerName.Spotify);
		services.AddJob<SyncPlaylistRequest, SyncPlaylistJobHandler>(JobWorkerName.Spotify);
		services.AddJob<TrimJobHistoryRequest, TrimJobHistoryJobHandler>(JobWorkerName.Local);
		services.AddScoped<IJobRunner, JobRunner>();
		return services;
	}

	/// <summary>Registers a type of job: the request that is queued, the handler that does the work and the worker it runs on.</summary>
	public static IServiceCollection AddJob<TRequest, THandler>(this IServiceCollection services, JobWorkerName worker)
		where TRequest : notnull
		where THandler : class, IJobHandler<TRequest>
	{
		return services
			.AddScoped<IJobHandler<TRequest>, THandler>()
			.AddJob<TRequest>(worker);
	}

	/// <summary>Registers a type of job whose handler is registered separately.</summary>
	public static IServiceCollection AddJob<TRequest>(this IServiceCollection services, JobWorkerName worker)
		where TRequest : notnull
	{
		return services.AddSingleton(new JobRegistration(
			JobAttribute.TypeOf<TRequest>(),
			worker,
			(provider, job, ct) => provider.GetRequiredService<IJobHandler<TRequest>>().Handle(job.Request<TRequest>(), ct)));
	}

	/// <summary>The workers. Each runs the types of job registered for it.</summary>
	public static IServiceCollection AddJobWorkers(this IServiceCollection services)
	{
		services.TryAddSingleton(TimeProvider.System);

		return Enum.GetValues<JobWorkerName>().Aggregate(services, (all, name) => all.AddJobWorker(name));
	}

	// A worker is found by its name, by whatever pauses it, and with the others, by whatever runs them
	private static IServiceCollection AddJobWorker(this IServiceCollection services, JobWorkerName name)
	{
		return services
			.AddKeyedSingleton<IJobWorker>(name, (provider, _) => ActivatorUtilities.CreateInstance<JobWorker>(provider, name, JobTypesOf(provider, name)))
			.AddSingleton(provider => provider.GetRequiredKeyedService<IJobWorker>(name));
	}

	private static IReadOnlyCollection<JobType> JobTypesOf(IServiceProvider provider, JobWorkerName worker)
	{
		return provider.GetServices<JobRegistration>()
			.Where(registration => registration.Worker == worker)
			.Select(registration => registration.Type)
			.ToList();
	}
}
