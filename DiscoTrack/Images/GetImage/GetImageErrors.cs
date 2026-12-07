namespace DiscoTrack.Images.GetImage;

public interface IGetImageError;

/// <summary>There is no picture: the album or artist is not in the catalogue, is not in the library, or the library has none for it.</summary>
public record UnableToFindImageError : IGetImageError;

public record UnableToReadCatalogueError(string Message) : IGetImageError;

public record UnableToReadImageSourceError(string Message) : IGetImageError;
