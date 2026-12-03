namespace DiscoTrack.ExternalIds;

public sealed record YouTubeVideoId(string Value) : ExternalId(Value)
{
	public override Provider Provider
	{
		get { return Provider.YouTubeVideo; }
	}
}
