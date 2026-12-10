namespace DiscoTrack.Jobs;

/// <summary>How jobs run, which run on a schedule and how long their record is kept. A limit set to zero is off.</summary>
public class JobSettings
{
	public const string Section = "Jobs";

	/// <summary>A job still running after this long is stopped, and tried again like any failure that may pass.</summary>
	public TimeSpan TimeLimit { get; set; } = TimeSpan.FromHours(2);

	/// <summary>A job that ended longer ago than this is removed, with its attempts.</summary>
	public TimeSpan KeepHistoryFor { get; set; } = TimeSpan.FromDays(30);

	/// <summary>An artist is due a discography sync once its last one is this old.</summary>
	public TimeSpan ArtistDiscographyMaxAge { get; set; } = TimeSpan.FromDays(30);

	/// <summary>
	/// How often each job type is queued. A type that is left out, or set to zero, is not scheduled.
	/// Configuration adds to these and replaces the ones it names.
	/// </summary>
	public Dictionary<JobType, TimeSpan> Schedules { get; set; } = new()
	{
		[JobType.SyncListenHistory] = TimeSpan.FromHours(1),
		[JobType.SyncPlaylists] = TimeSpan.FromHours(6),

		// Looks for tracked artists due a discography sync. The check itself asks the discography nothing.
		[JobType.SyncDueArtistsWithDiscography] = TimeSpan.FromHours(1),
		[JobType.TrimJobHistory] = TimeSpan.FromDays(1),
	};
}
