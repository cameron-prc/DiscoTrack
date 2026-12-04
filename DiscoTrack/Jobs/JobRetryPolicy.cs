namespace DiscoTrack.Jobs;

public static class JobRetryPolicy
{
	// How long to wait after the first, second, third and fourth failed attempt
	private static readonly TimeSpan[] Delays =
	[
		TimeSpan.FromSeconds(30),
		TimeSpan.FromMinutes(2),
		TimeSpan.FromMinutes(10),
		TimeSpan.FromHours(1),
	];

	/// <summary>A job that still cannot finish on this attempt has failed.</summary>
	public static int MaxAttempts
	{
		get { return Delays.Length + 1; }
	}

	public static TimeSpan DelayAfter(int attempts)
	{
		return Delays[Math.Clamp(attempts, 1, Delays.Length) - 1];
	}
}
