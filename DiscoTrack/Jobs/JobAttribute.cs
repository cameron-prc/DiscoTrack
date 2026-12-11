using System.Reflection;

namespace DiscoTrack.Jobs;

/// <summary>Marks a record as the request of one type of job.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class JobAttribute(JobType type) : Attribute
{
	public JobType Type { get; } = type;

	/// <summary>The type of job the request is for.</summary>
	public static JobType TypeOf<TRequest>()
	{
		return typeof(TRequest).GetCustomAttribute<JobAttribute>()?.Type
			?? throw new InvalidOperationException($"{typeof(TRequest).Name} cannot be queued as a job: it is not marked with [Job]");
	}
}
