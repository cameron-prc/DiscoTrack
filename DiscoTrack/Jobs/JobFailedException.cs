namespace DiscoTrack.Jobs;

/// <summary>The job failed. The message sums it up; the errors say what went wrong, one each.</summary>
public class JobFailedException(string message, IReadOnlyList<string>? errors = null) : Exception(message)
{
	public IReadOnlyList<string> Errors { get; } = errors is { Count: > 0 } ? errors : [message];
}
