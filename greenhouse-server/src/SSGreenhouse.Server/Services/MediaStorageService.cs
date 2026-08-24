namespace SSGreenhouse.Server.Services;

/// <summary>
/// Stores cultivation photos on the local filesystem — the right fit for an offline,
/// self-sufficient Pi (no cloud, survives reboots, one folder to back up). The database
/// keeps only a relative key; the bytes live under a configurable media root
/// (<c>Media:Root</c>, resolved against the content root). Bytes are served by streaming
/// through an endpoint rather than exposing the folder, so a stored key can never escape
/// the root (path-traversal guard in <see cref="ResolvePath"/>).
/// </summary>
public sealed class MediaStorageService
{
    private readonly string _root;

    private static readonly Dictionary<string, string> ExtByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
    };

    private static readonly Dictionary<string, string> ContentTypeByExt = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
    };

    public MediaStorageService(IHostEnvironment env, IConfiguration config)
    {
        var configured = config["Media:Root"] ?? "media";
        _root = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(env.ContentRootPath, configured);
        Directory.CreateDirectory(_root);
    }

    public static bool IsSupported(string? contentType) =>
        contentType is not null && ExtByContentType.ContainsKey(contentType);

    public static string ContentTypeForKey(string key) =>
        ContentTypeByExt.GetValueOrDefault(Path.GetExtension(key), "application/octet-stream");

    /// <summary>Writes the stream under <c>{cultivation}/{guid}{ext}</c> and returns that
    /// relative key. Caller must have validated the content type via <see cref="IsSupported"/>.</summary>
    public async Task<string> SaveAsync(string cultivationId, Stream content, string contentType, CancellationToken ct = default)
    {
        var ext = ExtByContentType[contentType];
        var folder = Sanitize(cultivationId);
        Directory.CreateDirectory(Path.Combine(_root, folder));

        var key = $"{folder}/{Guid.NewGuid():N}{ext}";
        await using var file = File.Create(Path.Combine(_root, key));
        await content.CopyToAsync(file, ct);
        return key;
    }

    /// <summary>Resolves a stored key to an absolute path, or null if it escapes the root
    /// or the file is gone. This is the traversal guard for the content endpoint.</summary>
    public string? ResolvePath(string key)
    {
        var rootFull = Path.GetFullPath(_root);
        var abs = Path.GetFullPath(Path.Combine(_root, key));
        if (!abs.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return null;
        return File.Exists(abs) ? abs : null;
    }

    public void Delete(string key)
    {
        var abs = ResolvePath(key);
        if (abs is null)
            return;
        try { File.Delete(abs); }
        catch (IOException) { /* best effort — the DB row is the source of truth */ }
    }

    // Cultivation ids are slugs (row-1, test-greenhouse-01); keep only safe chars so a
    // hand-crafted id can never build a path outside its own folder.
    private static string Sanitize(string value)
    {
        var chars = value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        var safe = new string(chars);
        return string.IsNullOrEmpty(safe) ? "_" : safe;
    }
}
