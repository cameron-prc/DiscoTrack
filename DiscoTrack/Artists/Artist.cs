using DiscoTrack.Common;
using DiscoTrack.ExternalIds;

namespace DiscoTrack.Artists;

public class Artist
{
	public ArtistId Id { get; init; } = ArtistId.New();
	public IReadOnlyList<ExternalId> ExternalIds { get; set; } = [];
	public required string Name { get; set; }
	public string? Disambiguation { get; set; }
	public bool Tracked { get; set; }
	public IReadOnlyDictionary<Provider, DateTimeOffset> LastScannedAt { get; set; } = new Dictionary<Provider, DateTimeOffset>();

	public string DisplayName
		=> Disambiguation is null ? Name : $"{Name} ({Disambiguation})";

	public void SetExternalId(ExternalId externalId)
	{
		SetExternalIds([externalId]);
	}

	public void SetExternalIds(IReadOnlyCollection<ExternalId> externalIds)
	{
		var providers = externalIds.Select(externalId => externalId.Provider).ToHashSet();

		ExternalIds = ExternalIds
			.Where(existing => !providers.Contains(existing.Provider) || externalIds.Contains(existing))
			.Concat(externalIds.Except(ExternalIds))
			.ToList();
	}

	public void SetLastScannedAt(Provider provider, DateTimeOffset scannedAt)
	{
		LastScannedAt = LastScannedAt
			.Where(scan => scan.Key != provider)
			.Append(KeyValuePair.Create(provider, scannedAt))
			.ToDictionary();
	}

	public void RemoveExternalIds(Provider provider)
	{
		ExternalIds = ExternalIds
			.Where(existing => existing.Provider != provider)
			.ToList();
	}

	/// <summary>
	/// A hash of everything the catalogue stores of the artist. A save writes all of it, when the artist was last scanned included,
	/// so two copies with the same hash are stored the same.
	/// </summary>
	public string Hash()
	{
		return Hasher.Hash(
		[
			Name,
			Disambiguation,
			Tracked.ToString(),
			.. ExternalIds.Select(externalId => externalId.Hash()).Order(StringComparer.Ordinal),
			.. LastScannedAt.Select(Hash).Order(StringComparer.Ordinal),
		]);
	}

	// The same moment hashes the same whatever offset it is held in
	private static string Hash(KeyValuePair<Provider, DateTimeOffset> scan)
	{
		return Hasher.Hash([scan.Key.ToString(), scan.Value.UtcTicks.ToString()]);
	}

	public override string ToString()
	{
		return $"{Name} ({Id})";
	}
}
