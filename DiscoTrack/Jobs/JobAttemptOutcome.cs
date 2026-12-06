namespace DiscoTrack.Jobs;

public enum JobAttemptOutcome
{
	Completed,
	Failed,

	/// <summary>The attempt failed for a reason that may pass, and the job was put back to run again.</summary>
	WillRetry,

	/// <summary>The attempt was stopped part way. It does not count, so the next attempt takes its number.</summary>
	Interrupted
}
