using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Cultivation photos. The grower's flow: shoot on a phone whenever, then upload later
/// from the row editor — so the timestamp is the upload time. Bytes live on disk
/// (<see cref="MediaStorageService"/>); the DB holds only the key. Mirrors the
/// harvest/observation shape but with a multipart upload and a streaming content route.
/// </summary>
public static class ImageEndpoints
{
    private const long MaxBytes = 10 * 1024 * 1024; // 10 MB — plenty for a phone photo.

    public static void MapImageEndpoints(this IEndpointRouteBuilder app)
    {
        // A cultivation's photos, newest first.
        app.MapGet("/api/cultivations/{id}/images", async (string id, TwinDbContext db) =>
        {
            // SQLite can't ORDER BY a DateTimeOffset column — filter in the DB, sort in memory.
            var images = (await db.CultivationImages
                    .Where(i => i.CultivationId == id)
                    .ToListAsync())
                .OrderByDescending(i => i.CapturedAtUtc)
                .Select(ToSummary)
                .ToList();
            return Results.Ok(images);
        })
        .WithName("ListImages").WithTags("Images");

        // Upload a photo (multipart). Timestamp = upload time.
        app.MapPost("/api/cultivations/{id}/images", async (
            string id, IFormFile? file, TwinDbContext db, MediaStorageService media) =>
        {
            if (file is null || file.Length == 0)
                return ApiResults.BadRequest("IMAGE_EMPTY", "No file uploaded.");
            if (file.Length > MaxBytes)
                return ApiResults.BadRequest("IMAGE_TOO_LARGE", $"File exceeds {MaxBytes / (1024 * 1024)} MB.");
            if (!MediaStorageService.IsSupported(file.ContentType))
                return ApiResults.BadRequest("IMAGE_BAD_TYPE", "Only JPEG, PNG or WebP images are supported.");

            await using var stream = file.OpenReadStream();
            var key = await media.SaveAsync(id, stream, file.ContentType);

            var image = new CultivationImage
            {
                CultivationId = id,
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Path = key,
            };
            db.CultivationImages.Add(image);
            await db.SaveChangesAsync();

            return Results.Created($"/api/cultivations/{id}/images", ToSummary(image));
        })
        .WithName("UploadImage").WithTags("Images")
        .DisableAntiforgery(); // caller is our own HttpClient, not a browser <form>

        // Stream the bytes. Served through the app (not a static dir) so a stored key can
        // never point outside the media root.
        app.MapGet("/api/images/{imageId:int}/content", async (
            int imageId, TwinDbContext db, MediaStorageService media) =>
        {
            var image = await db.CultivationImages.FindAsync(imageId);
            if (image is null)
                return ApiResults.NotFound("IMAGE_NOT_FOUND", $"No image {imageId}");

            var path = media.ResolvePath(image.Path);
            if (path is null)
                return ApiResults.NotFound("IMAGE_FILE_MISSING", $"Image {imageId} has no file on disk");

            return Results.File(path, MediaStorageService.ContentTypeForKey(image.Path), enableRangeProcessing: true);
        })
        .WithName("GetImageContent").WithTags("Images");

        // Delete a photo (DB row + file on disk).
        app.MapDelete("/api/images/{imageId:int}", async (
            int imageId, TwinDbContext db, MediaStorageService media) =>
        {
            var image = await db.CultivationImages.FindAsync(imageId);
            if (image is null)
                return ApiResults.NotFound("IMAGE_NOT_FOUND", $"No image {imageId}");

            media.Delete(image.Path);
            db.CultivationImages.Remove(image);
            await db.SaveChangesAsync();
            return Results.NoContent();
        })
        .WithName("DeleteImage").WithTags("Images");
    }

    private static ImageSummary ToSummary(CultivationImage i) => new(
        i.Id, i.CultivationId, i.CapturedAtUtc, $"/api/images/{i.Id}/content", i.Note);
}

/// <summary>One photo as the API reports it (single constructor — dashboard-deserializable).
/// <c>ContentPath</c> is the same-origin URL the browser loads the bytes from.</summary>
public record ImageSummary(
    int Id, string CultivationId, DateTimeOffset CapturedAtUtc, string ContentPath, string? Note);
