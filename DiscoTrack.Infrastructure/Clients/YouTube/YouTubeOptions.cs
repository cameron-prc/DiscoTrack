namespace DiscoTrack.Infrastructure.Clients.YouTube;

public class YouTubeOptions
{
	public const string Section = "YouTube";

	public string ClientId { get; set; } = "";
	public string ClientSecret { get; set; } = "";

	/// <summary>Must match a redirect address registered for the Google OAuth client exactly.</summary>
	public string RedirectUri { get; set; } = "";

	public string AuthoriseUrl { get; set; } = "https://accounts.google.com/o/oauth2/v2/auth";
	public string TokenUrl { get; set; } = "https://oauth2.googleapis.com/token";
	public string ApiBaseUrl { get; set; } = "https://www.googleapis.com/youtube/v3/";

	public bool IsConfigured
		=> ClientId.Length > 0 && ClientSecret.Length > 0 && RedirectUri.Length > 0;
}
