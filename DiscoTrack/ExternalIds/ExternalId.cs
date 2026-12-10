using DiscoTrack.Common;

namespace DiscoTrack.ExternalIds;

public abstract record ExternalId(string Value)
{
	public abstract Provider Provider { get; }

	/// <summary>A hash of whose id it is and what it is. The same value under another provider hashes differently.</summary>
	public string Hash()
	{
		return Hasher.Hash([Provider.ToString(), Value]);
	}

	public sealed override string ToString()
	{
		return Value;
	}
}
