// ============================================================================
// ФАЙЛ: LocalStoreService.cs
// ЗАЧЕМ НУЖЕН: Удобный C#-сервис для сохранения карточек, прогресса и настроек
// прямо в память телефона/браузера (IndexedDB + localStorage), чтобы всё
// открывалось мгновенно даже в авиарежиме!
// ============================================================================

using System.Text.Json;
using Microsoft.JSInterop;

namespace DeutschCards.Web.Services;

public sealed class LocalStoreService
{
    private readonly IJSRuntime _js;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public LocalStoreService(IJSRuntime js)
    {
        _js = js;
    }

    public async Task<T?> GetAsync<T>(string key)
    {
        try
        {
            var raw = await _js.InvokeAsync<string?>("deutschStorage.getItem", key);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return default;
            }

            return JsonSerializer.Deserialize<T>(raw, JsonOptions);
        }
        catch
        {
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value)
    {
        try
        {
            var json = JsonSerializer.Serialize(value, JsonOptions);
            await _js.InvokeVoidAsync("deutschStorage.setItem", key, json);
        }
        catch
        {
            // Не роняем интерфейс, если хранилище переполнено
        }
    }

    public async Task RemoveAsync(string key)
    {
        try
        {
            await _js.InvokeVoidAsync("deutschStorage.removeItem", key);
        }
        catch
        {
        }
    }

    public async Task<bool> IsOnlineAsync()
    {
        try
        {
            return await _js.InvokeAsync<bool>("deutschStorage.isOnline");
        }
        catch
        {
            return true;
        }
    }

    public async Task<string> ReadClipboardAsync()
    {
        try
        {
            return await _js.InvokeAsync<string>("deutschStorage.readClipboardText") ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public async Task<bool> CopyTextAsync(string text)
    {
        try
        {
            return await _js.InvokeAsync<bool>("deutschStorage.copyText", text);
        }
        catch
        {
            return false;
        }
    }

    public async Task DownloadFileAsync(string filename, string content, string mimeType = "application/json;charset=utf-8")
    {
        await _js.InvokeVoidAsync("deutschStorage.downloadTextFile", filename, content, mimeType);
    }
}
