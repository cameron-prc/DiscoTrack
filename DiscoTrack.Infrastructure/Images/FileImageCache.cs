using DiscoTrack.Images;

namespace DiscoTrack.Infrastructure.Images;

/// <summary>Keeps each picture as a file named after the album or artist it shows, in a folder per kind.</summary>
public class FileImageCache(ImageSettings settings) : IImageCache
{
	// A file with this extension records that the source was asked and had no picture
	private const string MissingExtension = ".none";
	private const string UnknownExtension = ".img";
	private const string UnknownContentType = "application/octet-stream";

	private static readonly IReadOnlyDictionary<string, string> ExtensionsByContentType = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["image/jpeg"] = ".jpg",
		["image/png"] = ".png",
		["image/webp"] = ".webp",
		["image/gif"] = ".gif",
	};

	public async Task<CachedImage?> Get(ImageKey key, CancellationToken ct)
	{
		var file = Files(key).FirstOrDefault();

		if (file is null)
		{
			return null;
		}

		var checkedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
		var extension = Path.GetExtension(file);

		if (extension == MissingExtension)
		{
			return new CachedImage(null, checkedAt);
		}

		var contentType = ExtensionsByContentType.FirstOrDefault(known => known.Value == extension).Key ?? UnknownContentType;

		return new CachedImage(new Image(await File.ReadAllBytesAsync(file, ct), contentType), checkedAt);
	}

	public async Task Save(ImageKey key, Image? image, CancellationToken ct)
	{
		var extension = image is null
			? MissingExtension
			: ExtensionsByContentType.GetValueOrDefault(image.ContentType, UnknownExtension);
		var file = Path.Combine(Folder(key), key.Id + extension);
		var partFile = file + "." + Guid.NewGuid().ToString("N") + ".part";

		Directory.CreateDirectory(Folder(key));

		// Written beside the file and moved into place, so a picture is never read half written
		await File.WriteAllBytesAsync(partFile, image?.Content ?? [], ct);

		foreach (var held in Files(key))
		{
			File.Delete(held);
		}

		File.Move(partFile, file, overwrite: true);
	}

	private IEnumerable<string> Files(ImageKey key)
	{
		return Directory.Exists(Folder(key))
			? Directory.EnumerateFiles(Folder(key), key.Id + ".*").Where(file => !file.EndsWith(".part", StringComparison.Ordinal))
			: [];
	}

	private string Folder(ImageKey key)
	{
		return Path.Combine(settings.Path, key.Subject.ToString().ToLowerInvariant());
	}
}
