using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Playlists;

namespace DiscoTrack.Jobs;

/// <summary>One run of a piece of work. Work that is tried again gets a new job for each try, all sharing a base id.</summary>
public class Job
{
	public const string StoppedError = "The app stopped while the job was running";

	public Guid Id { get; }

	/// <summary>The first job of this work. A job that is tried again keeps the base id of the job before it.</summary>
	public Guid BaseId { get; }

	/// <summary>Which try at the work this job is, counting from one.</summary>
	public int Attempt { get; }
	public JobStatus Status { get; private set; }
	public JobType Type { get; }
	public JobLane Lane { get; }
	public JobPriority Priority { get; }
	public AlbumId? AlbumId { get; }
	public ArtistId? ArtistId { get; }
	public PlaylistId? PlaylistId { get; }

	/// <summary>The job is not started before this time. Set on a job that is another try at work that failed.</summary>
	public DateTime? NotBefore { get; }

	/// <summary>What went wrong, one each. Empty unless the job failed.</summary>
	public IReadOnlyList<string> Errors { get; private set; } = [];

	public DateTime CreatedAt { get; }
	public DateTime UpdatedAt { get; private set; }
	public DateTime? StartedAt { get; }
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
		BaseId = Id;
		Attempt = 1;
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
		Guid baseId,
		JobType type,
		JobLane lane,
		JobPriority priority,
		JobStatus status,
		Guid? targetId,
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
		Lane = lane;
		Priority = priority;
		Status = status;
		Attempt = attempt;
		NotBefore = notBefore;
		Errors = errors;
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

	/// <summary>The same work as a new job on its first attempt, asked for by someone. This job is left as it is.</summary>
	public Job Fresh()
	{
		var id = Guid.CreateVersion7();
		var now = DateTime.UtcNow;

		return new Job(id, id, Type, Lane, JobPriority.Requested, JobStatus.Pending, TargetId, 1, null, [], now, now, null, null);
	}

	public void MarkAsCompleted()
	{
		var now = DateTime.UtcNow;

		Status = JobStatus.Completed;
		FinishedAt = now;
		UpdatedAt = now;
	}

	/// <summary>
	/// Ends the job as failed. A failure that may pass gives the job that tries the work again after a wait,
	/// until the attempts run out. Null when the work is not tried again.
	/// </summary>
	public Job? Fail(IReadOnlyList<string> errors, bool mayPass, DateTime now)
	{
		var ended = DateTime.UtcNow;

		Status = JobStatus.Failed;
		Errors = errors;
		FinishedAt = ended;
		UpdatedAt = ended;

		if (!mayPass || Attempt >= JobRetryPolicy.MaxAttempts)
		{
			return null;
		}

		return new Job(Guid.CreateVersion7(), BaseId, Type, Lane, Priority, JobStatus.Pending, TargetId, Attempt + 1, now + JobRetryPolicy.DelayAfter(Attempt), [], ended, ended, null, null);
	}

	/// <summary>Ends a job the app stopped part way through. It counts as an attempt, so work that stops the app is not tried for ever.</summary>
	public Job? FailAsStopped(DateTime now)
	{
		return Fail([StoppedError], mayPass: true, now);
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
