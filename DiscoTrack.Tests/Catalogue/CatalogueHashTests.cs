using DiscoTrack.Albums;
using DiscoTrack.Artists;
using DiscoTrack.ExternalIds;
using DiscoTrack.Tracks;

namespace DiscoTrack.Tests.Catalogue;

public class CatalogueHashTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private static Artist Tool()
	{
		return new Artist { Id = new ArtistId(Guid.Parse("01938a6c-0000-7000-8000-000000000001")), Name = "Tool" };
	}

	private static Album Lateralus(params AlbumArtist[] credits)
	{
		return new Album { Id = new AlbumId(Guid.Parse("01938a6c-0000-7000-8000-000000000002")), Title = "Lateralus", Year = 2001, Artists = credits };
	}

	private static Track TheGrudge(Album album)
	{
		return new Track { Id = new TrackId(Guid.Parse("01938a6c-0000-7000-8000-000000000003")), AlbumId = album.Id, Title = "The Grudge", DiscNumber = 1, Position = 1 };
	}

	[Fact]
	public void Two_copies_of_an_artist_holding_the_same_things_in_another_order_hash_the_same()
	{
		var first = Tool();
		first.ExternalIds = [new SubsonicId("art-tool"), new MusicBrainzArtistId("66fc5bf8")];
		first.SetLastScannedAt(Provider.MusicBrainzArtist, Now);
		first.SetLastScannedAt(Provider.Subsonic, Now.AddHours(1));
		var second = Tool();
		second.ExternalIds = [new MusicBrainzArtistId("66fc5bf8"), new SubsonicId("art-tool")];
		second.SetLastScannedAt(Provider.Subsonic, Now.AddHours(1).ToOffset(TimeSpan.FromHours(13)));
		second.SetLastScannedAt(Provider.MusicBrainzArtist, Now);

		Assert.Equal(first.Hash(), second.Hash());
	}

	[Fact]
	public void An_external_id_hashes_by_whose_it_is_as_well_as_what_it_is()
	{
		Assert.Equal(new SpotifyArtistId("abc").Hash(), new SpotifyArtistId("abc").Hash());
		Assert.NotEqual(new SpotifyArtistId("abc").Hash(), new SpotifyArtistId("abd").Hash());
		Assert.NotEqual(new SpotifyArtistId("abc").Hash(), new SpotifyAlbumId("abc").Hash());
	}

	[Fact]
	public void Anything_stored_of_an_artist_changes_its_hash()
	{
		var unchanged = Tool().Hash();
		var renamed = Tool();
		renamed.Name = "TOOL";
		var described = Tool();
		described.Disambiguation = "";
		var tracked = Tool();
		tracked.Tracked = true;
		var identified = Tool();
		identified.SetExternalId(new MusicBrainzArtistId("66fc5bf8"));
		var scanned = Tool();
		scanned.SetLastScannedAt(Provider.MusicBrainzArtist, Now);
		var scannedLater = Tool();
		scannedLater.SetLastScannedAt(Provider.MusicBrainzArtist, Now.AddSeconds(1));

		Assert.Equal(7, new[] { unchanged, renamed.Hash(), described.Hash(), tracked.Hash(), identified.Hash(), scanned.Hash(), scannedLater.Hash() }.Distinct().Count());
	}

	[Fact]
	public void An_albums_hash_follows_what_is_stored_of_it_and_who_is_credited_where_but_not_what_its_artists_are_called()
	{
		var tool = Tool();
		var unchanged = Lateralus(new AlbumArtist { Artist = tool, Position = 1 }).Hash();
		var renamedArtist = Tool();
		renamedArtist.Name = "TOOL";
		var retitled = Lateralus(new AlbumArtist { Artist = tool, Position = 1 });
		retitled.Title = "Lateralus (remaster)";
		var identified = Lateralus(new AlbumArtist { Artist = tool, Position = 1 });
		identified.SetExternalIds([new MusicBrainzReleaseGroupId("7c3218d7")]);

		Assert.Equal(unchanged, Lateralus(new AlbumArtist { Artist = renamedArtist, Position = 1 }).Hash());
		Assert.NotEqual(unchanged, Lateralus().Hash());
		Assert.NotEqual(unchanged, Lateralus(new AlbumArtist { Artist = tool, Position = 2 }).Hash());
		Assert.NotEqual(unchanged, retitled.Hash());
		Assert.NotEqual(unchanged, identified.Hash());
	}

	[Fact]
	public void A_tracks_hash_follows_what_is_stored_of_it()
	{
		var album = Lateralus();
		var unchanged = TheGrudge(album).Hash();
		var timed = TheGrudge(album);
		timed.DurationMs = 516000;
		var identified = TheGrudge(album);
		identified.AddExternalIds([new SpotifyTrackId("spotify-the-grudge")]);
		var credited = TheGrudge(album);
		credited.Artists = [new TrackArtist { Artist = Tool(), Position = 1 }];

		Assert.Equal(unchanged, TheGrudge(album).Hash());
		Assert.Equal(4, new[] { unchanged, timed.Hash(), identified.Hash(), credited.Hash() }.Distinct().Count());
	}
}
