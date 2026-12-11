using System.Text.Json;

namespace DiscoTrack.Jobs;

public static class Extensions
{
	// A request that leaves out a field its record needs is not read as if it were there
	private static readonly JsonSerializerOptions Options = new() { RespectRequiredConstructorParameters = true };

	/// <summary>A new job carrying the request.</summary>
	public static Job ToJob<TRequest>(this TRequest request, JobPriority priority = JobPriority.Requested)
		where TRequest : notnull
	{
		return new Job(JobAttribute.TypeOf<TRequest>(), JsonSerializer.Serialize(request, Options), priority);
	}

	/// <summary>The job's request. Fails the job when the request is for another type of job, or when the job's data cannot be read as it.</summary>
	public static TRequest Request<TRequest>(this Job job)
		where TRequest : notnull
	{
		if (JobAttribute.TypeOf<TRequest>() != job.Type)
		{
			throw new JobFailedException($"{job.Type} job {job.Id} does not carry {typeof(TRequest).Name}, which is for {JobAttribute.TypeOf<TRequest>()} jobs");
		}

		try
		{
			return JsonSerializer.Deserialize<TRequest>(job.Data, Options) ?? throw new JsonException("The data is null");
		}
		catch (JsonException exception)
		{
			throw new JobFailedException($"{job.Type} job {job.Id} has no {typeof(TRequest).Name} that can be read: {exception.Message}");
		}
	}

	/// <summary>Queues a job carrying the request, as work someone is waiting on.</summary>
	public static Task Enqueue<TRequest>(this IJobStore jobStore, TRequest request, CancellationToken ct)
		where TRequest : notnull
	{
		return jobStore.Enqueue(request.ToJob(), ct);
	}

	/// <summary>Queues a job carrying the request, at the priority given.</summary>
	public static Task Enqueue<TRequest>(this IJobStore jobStore, TRequest request, JobPriority priority, CancellationToken ct)
		where TRequest : notnull
	{
		return jobStore.Enqueue(request.ToJob(priority), ct);
	}
}
