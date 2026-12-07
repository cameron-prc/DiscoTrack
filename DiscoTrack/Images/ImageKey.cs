namespace DiscoTrack.Images;

/// <summary>Which picture: the album or artist it shows.</summary>
public record ImageKey(ImageSubject Subject, Guid Id);
