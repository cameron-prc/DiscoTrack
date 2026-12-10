using DiscoTrack.Jobs;

namespace DiscoTrack.Tests.Jobs;

public class LanePausesTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly LanePauses _pauses = new();

	[Fact]
	public void Every_job_type_runs_in_exactly_one_lane()
	{
		var types = Enum.GetValues<JobLane>().SelectMany(lane => _pauses.JobTypesIn(lane)).ToList();

		Assert.Equal(Enum.GetValues<JobType>().Order(), types.Order());
	}

	[Fact]
	public void A_job_runs_in_the_lane_of_the_provider_it_calls()
	{
		Assert.Equal([JobType.SyncAlbumWithDiscography, JobType.SyncArtistWithDiscography], _pauses.JobTypesIn(JobLane.MusicBrainz).Order());
		Assert.Equal([JobType.SyncListenHistory, JobType.SyncPlaylists, JobType.SyncPlaylist], _pauses.JobTypesIn(JobLane.Spotify).Order());
		Assert.Equal(
			[JobType.SyncLibrary, JobType.SyncAllArtistsWithDiscography, JobType.SyncDueArtistsWithDiscography, JobType.TrimJobHistory],
			_pauses.JobTypesIn(JobLane.Local).Order());
	}

	[Fact]
	public void No_lane_is_paused_to_begin_with()
	{
		Assert.All(Enum.GetValues<JobLane>(), lane => Assert.Null(_pauses.PausedUntil(lane, Now)));
	}

	[Fact]
	public void A_paused_lane_is_reported_with_when_its_pause_ends_until_that_time_has_passed()
	{
		_pauses.Pause(JobLane.MusicBrainz, Now.AddMinutes(1));

		Assert.Equal(Now.AddMinutes(1), _pauses.PausedUntil(JobLane.MusicBrainz, Now));
		Assert.Equal(Now.AddMinutes(1), _pauses.PausedUntil(JobLane.MusicBrainz, Now.AddSeconds(59)));
		Assert.Null(_pauses.PausedUntil(JobLane.MusicBrainz, Now.AddMinutes(1)));
	}

	[Fact]
	public void A_shorter_pause_does_not_cut_a_longer_one_short()
	{
		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(5));

		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(1));

		Assert.Equal(Now.AddMinutes(5), _pauses.PausedUntil(JobLane.Spotify, Now));
	}

	[Fact]
	public void A_longer_pause_extends_a_shorter_one_and_lanes_pause_separately()
	{
		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(1));
		_pauses.Pause(JobLane.MusicBrainz, Now.AddMinutes(2));

		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(5));

		Assert.Equal(Now.AddMinutes(5), _pauses.PausedUntil(JobLane.Spotify, Now));
		Assert.Equal(Now.AddMinutes(2), _pauses.PausedUntil(JobLane.MusicBrainz, Now));
		Assert.Null(_pauses.PausedUntil(JobLane.Local, Now));
	}
}
