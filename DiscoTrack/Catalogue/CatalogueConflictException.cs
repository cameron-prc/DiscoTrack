namespace DiscoTrack.Catalogue;

/// <summary>Something else changed or removed what was being saved after it was read. Reading it again and repeating the work is safe.</summary>
public class CatalogueConflictException(string message) : Exception(message);
