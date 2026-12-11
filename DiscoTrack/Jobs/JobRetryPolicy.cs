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

	/// <summary>Whether the work of the job can be tried again: the job has failed and has attempts left.</summary>
	public static bool CanRetry(Job job)
	{
		return job.Status == JobStatus.Failed && job.Attempt < MaxAttempts;
	}

	/// <summary>
	/// The job that tries the work of a failed job again, after a wait that grows with each attempt.
	/// Throws when the job cannot be retried: ask <see cref="CanRetry"/> first.
	/// </summary>
	public static Job Retry(Job job, DateTime now)
	{
		if (!CanRetry(job))
		{
			throw new InvalidOperationException($"{job.Type} job {job.Id} cannot be retried: it is {job.Status} on attempt {job.Attempt} of {MaxAttempts}");
		}

		return new Job(job.Type, job.Priority, DateTime.UtcNow, job.Data, job.BaseId, job.Attempt + 1, now + DelayAfter(job.Attempt));
	}
}
