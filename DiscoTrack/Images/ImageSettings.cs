namespace DiscoTrack.Images;

public class ImageSettings
{
	public const string Section = "Images";

	/// <summary>The folder fetched pictures are kept in.</summary>
	public string Path { get; set; } = "images";

	/// <summary>The longest side, in pixels, pictures are asked for at.</summary>
	public int Size { get; set; } = 600;

	/// <summary>How long a picture the source did not have is left before the source is asked again.</summary>
	public TimeSpan RecheckMissingAfter { get; set; } = TimeSpan.FromDays(1);
}
