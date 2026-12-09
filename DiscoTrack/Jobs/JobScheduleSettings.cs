namespace DiscoTrack.Jobs;

/// <summary>Which jobs are queued on a schedule, and how often.</summary>
public class JobScheduleSettings
{
	public const string Section = "Schedules";

	/// <summary>
	/// How often each job type is queued. A type that is left out, or set to zero, is not scheduled.
	/// Configuration adds to these and replaces the ones it names.
	/// </summary>
	public Dictionary<JobType, TimeSpan> Every { get; set; } = new()
	{
		[JobType.SyncListenHistory] = TimeSpan.FromHours(1),
		[JobType.SyncPlaylists] = TimeSpan.FromHours(6),

		// Looks for tracked artists due a discography sync. The check itself asks the discography nothing.
		[JobType.SyncDueArtistsWithDiscography] = TimeSpan.FromHours(1),

		// How old a job must be to go is set with the jobs, not here
		[JobType.TrimJobHistory] = TimeSpan.FromDays(1),
	};

	/// <summary>An artist is due a discography sync once its last one is this old.</summary>
	public TimeSpan ArtistDiscographyMaxAge { get; set; } = TimeSpan.FromDays(30);
}
