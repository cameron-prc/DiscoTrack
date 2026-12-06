namespace DiscoTrack.Schedules;

/// <summary>How often each scheduled job is queued. A schedule set to zero is off.</summary>
public class ScheduleSettings
{
	public const string Section = "Schedules";

	public TimeSpan ListenHistoryEvery { get; set; } = TimeSpan.FromHours(1);
	public TimeSpan PlaylistsEvery { get; set; } = TimeSpan.FromHours(6);

	/// <summary>How often the tracked artists are checked for ones due a discography sync. The check itself asks the discography nothing.</summary>
	public TimeSpan ArtistDiscographyCheckEvery { get; set; } = TimeSpan.FromHours(1);

	/// <summary>How often old jobs are removed from the job history. How old is set with the jobs, not here.</summary>
	public TimeSpan JobHistoryTrimEvery { get; set; } = TimeSpan.FromDays(1);

	/// <summary>An artist is due a discography sync once its last one is this old.</summary>
	public TimeSpan ArtistDiscographyMaxAge { get; set; } = TimeSpan.FromDays(30);
}
