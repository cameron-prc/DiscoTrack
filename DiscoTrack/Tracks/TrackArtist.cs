using DiscoTrack.Artists;
using DiscoTrack.Common;

namespace DiscoTrack.Tracks;

public class TrackArtist
{
	public Artist Artist { get; set; } = null!;
	public int Position { get; set; }   // 1 = primary

	/// <summary>A hash of who is credited and where. What is stored of the artist is not part of it.</summary>
	public string Hash()
	{
		return Hasher.Hash([Position.ToString(), Artist.Id.ToString()]);
	}
}
