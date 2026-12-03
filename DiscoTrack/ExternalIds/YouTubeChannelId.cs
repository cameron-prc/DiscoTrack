namespace DiscoTrack.ExternalIds;

public sealed record YouTubeChannelId(string Value) : ExternalId(Value)
{
	public override Provider Provider
	{
		get { return Provider.YouTubeChannel; }
	}
}
