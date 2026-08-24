using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using SSGreenhouse.Server.Endpoints;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// Cultivation photos: a real multipart upload must land on disk, list back, stream its
/// bytes, and disappear on delete. Runs against the real host with a throwaway media root
/// (see <see cref="DashboardFactory"/>).
/// </summary>
public class ImageEndpointTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public ImageEndpointTests(DashboardFactory factory) => _factory = factory;

    // A 1×1 PNG — smallest thing the server will accept as image/png.
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private static MultipartFormDataContent FileForm(byte[] bytes, string contentType, string fileName = "photo.png")
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(content, "file", fileName);
        return form;
    }

    [Fact]
    public async Task Uploading_a_photo_stores_and_lists_it()
    {
        var client = _factory.CreateClient();

        var post = await client.PostAsync("/api/cultivations/img-1/images", FileForm(TinyPng, "image/png"));
        post.EnsureSuccessStatusCode();
        var created = await post.Content.ReadFromJsonAsync<ImageSummary>();
        Assert.NotNull(created);
        Assert.Equal($"/api/images/{created!.Id}/content", created.ContentPath);

        var list = await client.GetFromJsonAsync<List<ImageSummary>>("/api/cultivations/img-1/images");
        var item = Assert.Single(list!);
        Assert.Equal(created.Id, item.Id);
    }

    [Fact]
    public async Task The_content_endpoint_streams_the_bytes_as_an_image()
    {
        var client = _factory.CreateClient();
        var post = await client.PostAsync("/api/cultivations/img-content/images", FileForm(TinyPng, "image/png"));
        var created = await post.Content.ReadFromJsonAsync<ImageSummary>();

        var content = await client.GetAsync(created!.ContentPath);
        content.EnsureSuccessStatusCode();
        Assert.Equal("image/png", content.Content.Headers.ContentType!.MediaType);
        var bytes = await content.Content.ReadAsByteArrayAsync();
        Assert.Equal(TinyPng, bytes);
    }

    [Fact]
    public async Task Deleting_a_photo_removes_the_row_and_its_content()
    {
        var client = _factory.CreateClient();
        var post = await client.PostAsync("/api/cultivations/img-del/images", FileForm(TinyPng, "image/png"));
        var created = await post.Content.ReadFromJsonAsync<ImageSummary>();

        var delete = await client.DeleteAsync($"/api/images/{created!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var content = await client.GetAsync(created.ContentPath);
        Assert.Equal(HttpStatusCode.NotFound, content.StatusCode);

        var list = await client.GetFromJsonAsync<List<ImageSummary>>("/api/cultivations/img-del/images");
        Assert.Empty(list!);
    }

    [Fact]
    public async Task A_non_image_upload_is_rejected()
    {
        var response = await _factory.CreateClient().PostAsync(
            "/api/cultivations/img-bad/images", FileForm("not an image"u8.ToArray(), "text/plain", "note.txt"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_empty_file_is_rejected()
    {
        var response = await _factory.CreateClient().PostAsync(
            "/api/cultivations/img-empty/images", FileForm([], "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
