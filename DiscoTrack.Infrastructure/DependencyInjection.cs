using DiscoTrack.Catalogue;
using DiscoTrack.Connections;
using DiscoTrack.Discography;
using DiscoTrack.Infrastructure.Catalogue;
using DiscoTrack.Infrastructure.Clients.MusicBrainz;
using DiscoTrack.Infrastructure.Clients.Spotify;
using DiscoTrack.Infrastructure.Clients.Subsonic;
using DiscoTrack.Infrastructure.Clients.YouTube;
using DiscoTrack.Infrastructure.Connections;
using DiscoTrack.Infrastructure.Discography;
using DiscoTrack.Infrastructure.Images;
using DiscoTrack.Infrastructure.Jobs;
using DiscoTrack.Infrastructure.Library;
using DiscoTrack.Infrastructure.ListenHistory;
using DiscoTrack.Infrastructure.Playlists;
using DiscoTrack.Infrastructure.Schedules;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Tokens;
using DiscoTrack.Images;
using DiscoTrack.Jobs;
using DiscoTrack.Library;
using DiscoTrack.ListenHistory;
using DiscoTrack.Playlists;
using DiscoTrack.Schedules;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DiscoTrack.Infrastructure;

public static class DependencyInjection
{
	public static IServiceCollection AddSubsonicLibrarySource(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddOptions<SubsonicOptions>()
			.Bind(configuration.GetSection(SubsonicOptions.Section))
			.ValidateDataAnnotations()
			.ValidateOnStart();
		services.AddHttpClient<ISubsonicClient, SubsonicClient>((provider, http) =>
			http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<SubsonicOptions>>().Value.BaseUrl.TrimEnd('/') + "/"));
		services.AddScoped<ILibrarySource, SubsonicLibrarySource>();
		return services;
	}

	/// <summary>Album and artist pictures from the Subsonic library, kept in the folder in configuration. Needs AddSubsonicLibrarySource.</summary>
	public static IServiceCollection AddSubsonicImages(this IServiceCollection services, IConfiguration configuration)
	{
		var settings = configuration.GetSection(ImageSettings.Section).Get<ImageSettings>() ?? new ImageSettings();

		services.Replace(ServiceDescriptor.Singleton(settings));
		services.AddScoped<IImageSource, SubsonicImageSource>();
		services.AddSingleton<IImageCache, FileImageCache>();
		return services;
	}

	public static IServiceCollection AddMusicBrainzDiscographySource(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddOptions<MusicBrainzOptions>()
			.Bind(configuration.GetSection(MusicBrainzOptions.Section))
			.ValidateDataAnnotations()
			.ValidateOnStart();
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton<ILanePauses, LanePauses>();
		services.AddSingleton<IMusicBrainzRateLimiter, MusicBrainzRateLimiter>();
		services.AddTransient<MusicBrainzRateLimitHandler>();
		services.AddHttpClient<IMusicBrainzClient, MusicBrainzClient>((provider, http) =>
			{
				var options = provider.GetRequiredService<IOptions<MusicBrainzOptions>>().Value;
				var version = typeof(DependencyInjection).Assembly.GetName().Version?.ToString(3);

				http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
				http.DefaultRequestHeaders.UserAgent.ParseAdd($"{options.ApplicationName}/{version} ({options.Contact})");
			})
			.AddHttpMessageHandler<MusicBrainzRateLimitHandler>();
		services.AddScoped<IDiscographySource, MusicBrainzDiscographySource>();
		return services;
	}

	public static IServiceCollection AddSqlite(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddOptions<SqliteOptions>()
			.Configure(options => options.ConnectionString = configuration.GetConnectionString(SqliteOptions.ConnectionStringName)!)
			.ValidateDataAnnotations()
			.ValidateOnStart();
		return services;
	}

	public static IServiceCollection AddSqliteCatalogue(this IServiceCollection services)
	{
		services.AddScoped<ICatalogue, SqliteCatalogue>();
		return services;
	}

	public static IServiceCollection AddProviderTokens(this IServiceCollection services, IConfiguration configuration)
	{
		var tokenProtection = configuration.GetSection(TokenProtectionOptions.Section).Get<TokenProtectionOptions>() ?? new TokenProtectionOptions();

		services.AddDataProtection()
			.SetApplicationName("DiscoTrack")
			.PersistKeysToFileSystem(new DirectoryInfo(tokenProtection.KeysPath));
		services.AddScoped<IProviderTokenStore, SqliteProviderTokenStore>();
		return services;
	}

	public static IServiceCollection AddSpotifyConnection(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddOptions<SpotifyOptions>()
			.Bind(configuration.GetSection(SpotifyOptions.Section));
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton<IPendingAuthorisations, PendingAuthorisations>();
		services.AddHttpClient<ISpotifyAccountsClient, SpotifyAccountsClient>((provider, http) =>
			http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<SpotifyOptions>>().Value.AccountsBaseUrl.TrimEnd('/') + "/"));
		services.AddScoped<ISpotifyAccessTokens, SpotifyAccessTokens>();
		services.AddTransient<SpotifyAuthorisationHandler>();
		services.AddScoped<IProviderConnection, SpotifyConnection>();
		return services;
	}

	public static IServiceCollection AddYouTubeConnection(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddOptions<YouTubeOptions>()
			.Bind(configuration.GetSection(YouTubeOptions.Section));
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton<IPendingAuthorisations, PendingAuthorisations>();
		services.AddHttpClient<IGoogleAccountsClient, GoogleAccountsClient>();
		services.AddScoped<IYouTubeAccessTokens, YouTubeAccessTokens>();
		services.AddTransient<YouTubeAuthorisationHandler>();
		services.AddScoped<IProviderConnection, YouTubeConnection>();
		return services;
	}

	public static IServiceCollection AddYouTubePlaylistSource(this IServiceCollection services)
	{
		services.AddHttpClient<IYouTubeClient, YouTubeClient>((provider, http) =>
				http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<YouTubeOptions>>().Value.ApiBaseUrl.TrimEnd('/') + "/"))
			.AddHttpMessageHandler<YouTubeAuthorisationHandler>();
		services.AddScoped<IPlaylistSource, YouTubePlaylistSource>();
		return services;
	}

	public static IServiceCollection AddSpotifyListenHistorySource(this IServiceCollection services)
	{
		services.AddSpotifyClient();
		services.AddScoped<IListenHistorySource, SpotifyListenHistorySource>();
		return services;
	}

	public static IServiceCollection AddSpotifyPlaylistSource(this IServiceCollection services)
	{
		services.AddSpotifyClient();
		services.AddScoped<IPlaylistSource, SpotifyPlaylistSource>();
		return services;
	}

	public static IServiceCollection AddSqlitePlaylists(this IServiceCollection services)
	{
		services.AddScoped<IPlaylists, SqlitePlaylists>();
		return services;
	}

	// Both Spotify sources share the one client; it is registered once however many of them are added
	private static void AddSpotifyClient(this IServiceCollection services)
	{
		if (services.Any(service => service.ServiceType == typeof(ISpotifyClient)))
		{
			return;
		}

		services.TryAddSingleton<ILanePauses, LanePauses>();
		services.AddTransient<SpotifyRateLimitHandler>();
		services.AddHttpClient<ISpotifyClient, SpotifyClient>((provider, http) =>
				http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<SpotifyOptions>>().Value.ApiBaseUrl.TrimEnd('/') + "/"))
			.AddHttpMessageHandler<SpotifyAuthorisationHandler>()
			.AddHttpMessageHandler<SpotifyRateLimitHandler>();
	}

	public static IServiceCollection AddSqliteListenHistory(this IServiceCollection services)
	{
		services.AddScoped<IListenHistory, SqliteListenHistory>();
		return services;
	}

	public static IServiceCollection AddSqliteJobQueue(this IServiceCollection services)
	{
		services.AddSingleton<IJobQueue, SqliteJobQueue>();
		services.AddSingleton<IJobAttempts, SqliteJobAttempts>();
		return services;
	}

	/// <summary>Queues jobs on the intervals in configuration. Jobs are registered separately, with AddJobs.</summary>
	public static IServiceCollection AddSchedules(this IServiceCollection services, IConfiguration configuration)
	{
		var settings = configuration.GetSection(ScheduleSettings.Section).Get<ScheduleSettings>() ?? new ScheduleSettings();

		services.Replace(ServiceDescriptor.Singleton(settings));
		services.TryAddSingleton(TimeProvider.System);
		services.AddScoped<IScheduleRuns, SqliteScheduleRuns>();
		services.AddHostedService<SchedulerBackgroundService>();
		return services;
	}

	/// <summary>Runs the queued jobs, within the limits in configuration.</summary>
	public static IServiceCollection AddJobBackgroundService(this IServiceCollection services, IConfiguration configuration)
	{
		var settings = configuration.GetSection(JobSettings.Section).Get<JobSettings>() ?? new JobSettings();

		services.Replace(ServiceDescriptor.Singleton(settings));
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton<ILanePauses, LanePauses>();
		services.AddHostedService<JobBackgroundService>();
		return services;
	}
}
