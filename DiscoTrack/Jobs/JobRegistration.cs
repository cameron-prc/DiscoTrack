namespace DiscoTrack.Jobs;

/// <summary>One type of job: the worker it runs on, and how a job of the type is run with the services of its scope.</summary>
public record JobRegistration(JobType Type, JobWorkerName Worker, Func<IServiceProvider, Job, CancellationToken, Task> Run);
