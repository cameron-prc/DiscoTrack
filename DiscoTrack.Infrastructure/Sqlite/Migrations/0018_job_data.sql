-- What a job works on is now whatever its handler needs, stored as JSON text only the handler reads.
-- It is an empty object for a job that needs nothing, and is still what tells one piece of work from another.
ALTER TABLE Jobs RENAME COLUMN Target TO Data;

-- Jobs already stored held a bare id. They are rewritten as the data their handlers now read.
UPDATE Jobs SET Data = json_object('AlbumId', json_object('Value', Data)) WHERE Type = 'SyncAlbumWithDiscography' AND Data <> '';
UPDATE Jobs SET Data = json_object('ArtistId', json_object('Value', Data)) WHERE Type = 'SyncArtistWithDiscography' AND Data <> '';
UPDATE Jobs SET Data = json_object('PlaylistId', json_object('Value', Data)) WHERE Type = 'SyncPlaylist' AND Data <> '';
UPDATE Jobs SET Data = '{}' WHERE Data = '';
