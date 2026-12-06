using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.Playlists;

namespace DiscoTrack.Jobs;

public class Job
{
	public Guid Id { get; }
	public JobStatus Status { get; private set; }
	public JobType Type { get; }
	public JobLane Lane { get; }
	public JobPriority Priority { get; }
	public AlbumId? AlbumId { get; }
	public ArtistId? ArtistId { get; }
	public PlaylistId? PlaylistId { get; }

	/// <summary>How many times the job has been started.</summary>
	public int Attempts { get; private set; }

	/// <summary>The job is not started before this time. Set while it waits to be tried again.</summary>
	public DateTime? NotBefore { get; private set; }
	public string? LastError { get; private set; }

	public DateTime CreatedAt { get; }
	public DateTime UpdatedAt { get; private set; }
	public DateTime? StartedAt { get; private set; }
	public DateTime? FinishedAt { get; private set; }

	/// <summary>What the job works on, when it works on one thing. Two jobs of a type with the same target are the same work.</summary>
	public Guid? TargetId
	{
		get { return AlbumId?.Value ?? ArtistId?.Value ?? PlaylistId?.Value; }
	}

	public Job(JobType jobType, AlbumId? albumId = null, JobPriority priority = JobPriority.Requested)
	{
		var now = DateTime.UtcNow;

		Id = Guid.CreateVersion7();
		Type = jobType;
		Lane = JobLanes.For(jobType);
		Priority = priority;
		AlbumId = albumId;
		Status = JobStatus.Pending;

		CreatedAt = now;
		UpdatedAt = now;
	}

	public Job(JobType jobType, ArtistId artistId, JobPriority priority = JobPriority.Requested) : this(jobType, priority: priority)
	{
		ArtistId = artistId;
	}

	public Job(JobType jobType, Playlist playlist, JobPriority priority = JobPriority.Requested) : this(jobType, priority: priority)
	{
		PlaylistId = playlist.Id;
		Lane = JobLanes.ForPlaylist(playlist.ExternalId.Provider);
	}

	/// <summary>A job as it was stored.</summary>
	public Job(
		Guid id,
		JobType type,
		JobLane lane,
		JobPriority priority,
		JobStatus status,
		Guid? targetId,
		int attempts,
		DateTime? notBefore,
		string? lastError,
		DateTime createdAt,
		DateTime updatedAt,
		DateTime? startedAt,
		DateTime? finishedAt)
	{
		Id = id;
		Type = type;
		Lane = lane;
		Priority = priority;
		Status = status;
		Attempts = attempts;
		NotBefore = notBefore;
		LastError = lastError;
		CreatedAt = createdAt;
		UpdatedAt = updatedAt;
		StartedAt = startedAt;
		FinishedAt = finishedAt;

		if (targetId is not { } target)
		{
			return;
		}

		switch (type)
		{
			case JobType.SyncAlbumWithDiscography:
				AlbumId = new AlbumId(target);
				break;
			case JobType.SyncArtistWithDiscography:
				ArtistId = new ArtistId(target);
				break;
			case JobType.SyncPlaylist:
				PlaylistId = new PlaylistId(target);
				break;
		}
	}

	/// <summary>The same work as a new job, asked for by someone. This job is left as it is.</summary>
	public Job Fresh()
	{
		var now = DateTime.UtcNow;

		return new Job(Guid.CreateVersion7(), Type, Lane, JobPriority.Requested, JobStatus.Pending, TargetId, 0, null, null, now, now, null, null);
	}

	public void MarkAsStarted()
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Running;
		Attempts++;
		NotBefore = null;
		StartedAt = now;
		FinishedAt = null;
		UpdatedAt = now;
	}

	public void MarkAsCompleted()
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Completed;
		LastError = null;
		FinishedAt = now;
		UpdatedAt = now;
	}

	public void MarkAsFailed(string? error = null)
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Failed;
		LastError = error;
		FinishedAt = now;
		UpdatedAt = now;
	}

	/// <summary>Puts the job back to be started again once the given time has passed.</summary>
	public void MarkForRetry(DateTime notBefore, string error)
	{
		Status = JobStatus.Pending;
		NotBefore = notBefore;
		LastError = error;
		UpdatedAt = DateTime.UtcNow;
	}

	/// <summary>Puts a job that was stopped part way back as it was before it started. The attempt does not count.</summary>
	public void MarkAsInterrupted()
	{
		Status = JobStatus.Pending;
		Attempts = Math.Max(0, Attempts - 1);
		UpdatedAt = DateTime.UtcNow;
	}
}
