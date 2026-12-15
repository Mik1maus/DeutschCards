// ============================================================================
// ФАЙЛ: ImageResizeInteropService.cs
// ЗАЧЕМ НУЖЕН: Сжимает фото страницы учебника до отправки на сервер Gemini,
// чтобы снимок с камеры телефона весил ~200 КБ вместо 6 МБ.
// ============================================================================

using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace DeutschCards.Web.Services;

public sealed class ResizedImagePayload
{
    public string Base64 { get; set; } = string.Empty;
    public string MimeType { get; set; } = "image/jpeg";
    public string PreviewUrl { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class ImageResizeInteropService
{
    private readonly IJSRuntime _js;

    public ImageResizeInteropService(IJSRuntime js)
    {
        _js = js;
    }

    /// <summary>Читает выбранное фото с камеры/галереи и уменьшает его до <= 1600px.</summary>
    public async Task<ResizedImagePayload> ResizeBrowserFileAsync(IBrowserFile file, int maxDimension = 1600)
    {
        const long maxUploadBytes = 15 * 1024 * 1024;
        await using var stream = file.OpenReadStream(maxUploadBytes);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        var rawBase64 = Convert.ToBase64String(ms.ToArray());
        var dataUrl = $"data:{file.ContentType};base64,{rawBase64}";

        return await _js.InvokeAsync<ResizedImagePayload>("deutschImage.resizeDataUrl", dataUrl, maxDimension, 0.82);
    }
}
