using MudBlazor.Services;
using DiscoTrack;
using DiscoTrack.Infrastructure;
using DiscoTrack.Infrastructure.Sqlite;
using DiscoTrack.Infrastructure.Sqlite.Migrations;
using DiscoTrack.Connections;
using DiscoTrack.Web;
using DiscoTrack.Web.Components;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
		.AddInteractiveServerComponents();

builder.Services
	.AddSqlite(builder.Configuration)
	.AddSqliteCatalogue()
	.AddSubsonicLibrarySource(builder.Configuration)
	.AddImages()
	.AddSubsonicImages(builder.Configuration)
	.AddMusicBrainzDiscographySource(builder.Configuration)
	.AddProviderTokens(builder.Configuration)
	.AddSpotifyConnection(builder.Configuration)
	.AddSpotifyListenHistorySource()
	.AddSqliteListenHistory()
	.AddSpotifyPlaylistSource()
	.AddYouTubeConnection(builder.Configuration)
	.AddYouTubePlaylistSource()
	.AddSqlitePlaylists()
	.AddJobs()
	.AddSqliteJobQueue()
	.AddJobSchedules(builder.Configuration)
	.AddJobBackgroundService(builder.Configuration)
	.AddMudServices();

var app = builder.Build();

Migrator.Migrate(builder.Configuration.GetConnectionString(SqliteOptions.ConnectionStringName)!);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
	app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapGet("/oauth/{provider}/callback", async (string provider, string? code, string? state, string? error, IEnumerable<IProviderConnection> connections, CancellationToken ct) =>
{
	var connection = connections.FirstOrDefault(candidate => string.Equals(candidate.Name, provider, StringComparison.OrdinalIgnoreCase));

	if (connection is null)
	{
		return Results.NotFound();
	}

	var result = await connection.CompleteAuthorisation(code, state, error, ct);
	var page = $"/{connection.Name.ToLowerInvariant()}";

	return Results.Redirect(result.IsRight ? page : $"{page}?failure={Uri.EscapeDataString(result.GetLeft[0].GetType().Name)}");
});

app.MapImages();
app.MapStaticAssets();
app.MapRazorComponents<App>()
		.AddInteractiveServerRenderMode();

app.Run();
