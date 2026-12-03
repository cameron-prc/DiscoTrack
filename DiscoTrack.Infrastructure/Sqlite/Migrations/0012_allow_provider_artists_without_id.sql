-- A provider can name an artist without giving an id for it, so Provider and Value become optional.
CREATE TABLE PlayArtistsNamed (
    PlayId TEXT NOT NULL REFERENCES Plays(Id) ON DELETE CASCADE,
    Position INTEGER NOT NULL,
    Provider TEXT NULL,
    Value TEXT NULL,
    Name TEXT NOT NULL,
    PRIMARY KEY (PlayId, Position)
);

INSERT INTO PlayArtistsNamed (PlayId, Position, Provider, Value, Name)
SELECT PlayId, Position, Provider, Value, Name FROM PlayArtists;

DROP TABLE PlayArtists;

ALTER TABLE PlayArtistsNamed RENAME TO PlayArtists;

CREATE TABLE PlaylistItemArtistsNamed (
    PlaylistId TEXT NOT NULL,
    ItemPosition INTEGER NOT NULL,
    Position INTEGER NOT NULL,
    Provider TEXT NULL,
    Value TEXT NULL,
    Name TEXT NOT NULL,
    PRIMARY KEY (PlaylistId, ItemPosition, Position),
    FOREIGN KEY (PlaylistId, ItemPosition) REFERENCES PlaylistItems(PlaylistId, Position) ON DELETE CASCADE
);

INSERT INTO PlaylistItemArtistsNamed (PlaylistId, ItemPosition, Position, Provider, Value, Name)
SELECT PlaylistId, ItemPosition, Position, Provider, Value, Name FROM PlaylistItemArtists;

DROP TABLE PlaylistItemArtists;

ALTER TABLE PlaylistItemArtistsNamed RENAME TO PlaylistItemArtists;
