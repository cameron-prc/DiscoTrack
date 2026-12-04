using DiscoTrack.Jobs;

namespace DiscoTrack.Tests.Jobs;

public class LanePausesTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private readonly LanePauses _pauses = new();

	[Fact]
	public void No_lane_is_paused_to_begin_with()
	{
		Assert.Empty(_pauses.Current(Now));
	}

	[Fact]
	public void A_paused_lane_is_reported_with_when_its_pause_ends_until_that_time_has_passed()
	{
		_pauses.Pause(JobLane.MusicBrainz, Now.AddMinutes(1));

		Assert.Equal(Now.AddMinutes(1), Assert.Single(_pauses.Current(Now)).Value);
		Assert.Equal(JobLane.MusicBrainz, Assert.Single(_pauses.Current(Now.AddSeconds(59))).Key);
		Assert.Empty(_pauses.Current(Now.AddMinutes(1)));
	}

	[Fact]
	public void A_shorter_pause_does_not_cut_a_longer_one_short()
	{
		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(5));

		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(1));

		Assert.Equal(Now.AddMinutes(5), _pauses.Current(Now)[JobLane.Spotify]);
	}

	[Fact]
	public void A_longer_pause_extends_a_shorter_one_and_lanes_pause_separately()
	{
		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(1));
		_pauses.Pause(JobLane.MusicBrainz, Now.AddMinutes(2));

		_pauses.Pause(JobLane.Spotify, Now.AddMinutes(5));

		var current = _pauses.Current(Now);
		Assert.Equal(Now.AddMinutes(5), current[JobLane.Spotify]);
		Assert.Equal(Now.AddMinutes(2), current[JobLane.MusicBrainz]);
	}
}
