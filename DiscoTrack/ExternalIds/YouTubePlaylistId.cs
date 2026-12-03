namespace DiscoTrack.ExternalIds;

public sealed record YouTubePlaylistId(string Value) : ExternalId(Value)
{
	public override Provider Provider
	{
		get { return Provider.YouTubePlaylist; }
	}
}
