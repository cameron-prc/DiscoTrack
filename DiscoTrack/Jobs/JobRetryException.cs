namespace DiscoTrack.Jobs;

/// <summary>The job failed for a reason that may pass, such as a provider that could not be reached. It is run again later.</summary>
public class JobRetryException(string message, IReadOnlyList<string>? errors = null) : JobFailedException(message, errors);
