namespace DiscoTrack.Jobs;

/// <summary>Limits on how jobs run and how long their record is kept. A limit set to zero is off.</summary>
public class JobSettings
{
	public const string Section = "Jobs";

	/// <summary>A job still running after this long is stopped, and tried again like any failure that may pass.</summary>
	public TimeSpan TimeLimit { get; set; } = TimeSpan.FromHours(2);

	/// <summary>A job that ended longer ago than this is removed, with its attempts.</summary>
	public TimeSpan KeepHistoryFor { get; set; } = TimeSpan.FromDays(30);
}
