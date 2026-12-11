namespace DiscoTrack.Jobs;

/// <summary>
/// One run of a piece of work, as it is stored. Work that is tried again gets a new job for each try, all sharing a base id.
/// What the job is to do is its request, a record of its own marked with <see cref="JobAttribute"/> and read from the job's data.
/// </summary>
public class Job
{
	public const string StoppedError = "The app stopped while the job was running";

	public Guid Id { get; }

	/// <summary>The first job of this work. A job that is tried again keeps the base id of the job before it.</summary>
	public Guid BaseId { get; }

	public int Attempt { get; }
	public JobStatus Status { get; private set; }
	public JobType Type { get; }
	public JobPriority Priority { get; }
	public string Data { get; }

	public DateTime? NotBefore { get; }

	public IReadOnlyList<string> Errors { get; private set; } = [];

	public DateTime CreatedAt { get; }
	public DateTime UpdatedAt { get; private set; }
	public DateTime? StartedAt { get; }
	public DateTime? FinishedAt { get; private set; }

	/// <summary>A new job of the type, with its request as text. A job is usually made from its request record instead.</summary>
	public Job(JobType jobType, string data = "{}", JobPriority priority = JobPriority.Requested) : this(jobType, priority, DateTime.UtcNow, data)
	{
	}

	// A new job waiting to run. Without a base id it is the first job of its work.
	internal Job(JobType type, JobPriority priority, DateTime now, string data, Guid? baseId = null, int attempt = 1, DateTime? notBefore = null)
	{
		Id = Guid.CreateVersion7();
		BaseId = baseId ?? Id;
		Attempt = attempt;
		Type = type;
		Priority = priority;
		Status = JobStatus.Pending;
		Data = data;
		NotBefore = notBefore;

		CreatedAt = now;
		UpdatedAt = now;
	}

	/// <summary>A job as it was stored.</summary>
	public Job(
		Guid id,
		Guid baseId,
		JobType type,
		JobPriority priority,
		JobStatus status,
		string data,
		int attempt,
		DateTime? notBefore,
		IReadOnlyList<string> errors,
		DateTime createdAt,
		DateTime updatedAt,
		DateTime? startedAt,
		DateTime? finishedAt)
	{
		Id = id;
		BaseId = baseId;
		Type = type;
		Priority = priority;
		Status = status;
		Data = data;
		Attempt = attempt;
		NotBefore = notBefore;
		Errors = errors;
		CreatedAt = createdAt;
		UpdatedAt = updatedAt;
		StartedAt = startedAt;
		FinishedAt = finishedAt;
	}

	public void MarkAsCompleted()
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Completed;
		FinishedAt = now;
		UpdatedAt = now;
	}

	/// <summary>Ends the job as failed. Whether the work is tried again is for <see cref="JobRetryPolicy"/> to say.</summary>
	public void Fail(IReadOnlyList<string> errors)
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Failed;
		Errors = errors;
		FinishedAt = now;
		UpdatedAt = now;
	}
}

public enum JobType
{
	SyncLibrary,
	SyncAlbumWithDiscography,
	SyncArtistWithDiscography,
	SyncAllArtistsWithDiscography,
	SyncDueArtistsWithDiscography,
	SyncListenHistory,
	SyncPlaylists,
	SyncPlaylist,
	TrimJobHistory
}

public enum JobStatus
{
	Pending,
	Running,
	Completed,
	Failed
}

/// <summary>Which pending job runs first. A higher priority always goes ahead of a lower one; within one, the oldest goes first.</summary>
public enum JobPriority
{
	/// <summary>Work another job fanned out, or a backfill.</summary>
	Bulk = 0,

	/// <summary>Work that runs on a schedule.</summary>
	Scheduled = 1,

	/// <summary>Work someone asked for and is waiting on.</summary>
	Requested = 2
}
