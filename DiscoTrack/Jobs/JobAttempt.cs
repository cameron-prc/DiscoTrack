namespace DiscoTrack.Jobs;

/// <summary>One run of a job: when it ran, how it ended and what went wrong.</summary>
public record JobAttempt(Guid JobId, int Number, DateTime StartedAt, DateTime FinishedAt, JobAttemptOutcome Outcome, IReadOnlyList<string> Errors);
