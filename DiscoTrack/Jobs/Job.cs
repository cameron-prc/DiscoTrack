using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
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

	/// <summary>How many times the job has been started. The queue counts a start as it hands the job out.</summary>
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

	public void MarkAsCompleted()
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Completed;
		LastError = null;
		FinishedAt = now;
		UpdatedAt = now;
	}

	/// <summary>
	/// Ends the attempt as failed. A failure that may pass puts the job back to start again after a wait,
	/// until its attempts run out. Returns how the attempt ended.
	/// </summary>
	public JobAttemptOutcome Fail(IReadOnlyList<string> errors, bool mayPass, DateTime now)
	{
		// The job carries what went wrong on its last attempt, so a list of jobs can say why without reading the attempts
		LastError = string.Join("; ", errors);
		UpdatedAt = DateTime.UtcNow;

		if (mayPass && Attempts < JobRetryPolicy.MaxAttempts)
		{
			Status = JobStatus.Pending;
			NotBefore = now + JobRetryPolicy.DelayAfter(Attempts);

			return JobAttemptOutcome.WillRetry;
		}

		Status = JobStatus.Failed;
		FinishedAt = UpdatedAt;

		return JobAttemptOutcome.Failed;
	}

	/// <summary>Puts a job that was stopped part way back as it was before it started. The attempt does not count.</summary>
	public void MarkAsInterrupted()
	{
		Status = JobStatus.Pending;
		Attempts = Math.Max(0, Attempts - 1);
		UpdatedAt = DateTime.UtcNow;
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

/// <summary>Whose limits a job runs under. When a provider asks for a pause, only the jobs in its lane wait.</summary>
public enum JobLane
{
	Local,
	MusicBrainz,
	Spotify,
	YouTube
}

public static class JobLanes
{
	public static JobLane For(JobType type)
	{
		return type switch
		{
			JobType.SyncAlbumWithDiscography => JobLane.MusicBrainz,
			JobType.SyncArtistWithDiscography => JobLane.MusicBrainz,
			JobType.SyncListenHistory => JobLane.Spotify,
			_ => JobLane.Local,
		};
	}

	public static JobLane ForPlaylist(Provider playlistProvider)
	{
		return playlistProvider == Provider.YouTubePlaylist ? JobLane.YouTube : JobLane.Spotify;
	}
}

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
}
