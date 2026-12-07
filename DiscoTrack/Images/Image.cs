namespace DiscoTrack.Images;

/// <summary>A picture as it is served: its bytes and what kind of picture they are.</summary>
public record Image(byte[] Content, string ContentType);
