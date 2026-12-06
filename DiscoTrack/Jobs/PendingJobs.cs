namespace DiscoTrack.Jobs;

/// <summary>How many jobs of a type are waiting, with the ones that run next.</summary>
public record PendingJobs(JobType Type, int Count, IReadOnlyList<Job> Next);
