// ============================================================================
// ФАЙЛ: WebSpeechTtsService.cs
// ЗАЧЕМ НУЖЕН: C#-сервис немецкой озвучки слов и примеров предложений.
// Вызывает встроенный голосовой движок телефона/браузера через IJSRuntime,
// поэтому озвучка стоит 0$, срабатывает мгновенно и работает в автобусе офлайн!
// ============================================================================

using DeutschCards.Core.Models;
using Microsoft.JSInterop;

namespace DeutschCards.Web.Services;

public sealed class TtsStatus
{
    public bool Supported { get; set; }
    public bool HasGermanVoice { get; set; }
    public string VoiceName { get; set; } = string.Empty;
}

public sealed class TtsSpeakResult
{
    public bool Ok { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string VoiceName { get; set; } = string.Empty;
}

public sealed class WebSpeechTtsService
{
    private readonly IJSRuntime _js;

    /// <summary>Если true — диктор читает медленно (0.70x), чтобы разобрать каждый звук.</summary>
    public bool IsSlowMode { get; private set; }

    public double CurrentRate => IsSlowMode ? 0.70 : 0.95;

    public WebSpeechTtsService(IJSRuntime js)
    {
        _js = js;
    }

    public void ToggleSpeed() => IsSlowMode = !IsSlowMode;

    /// <summary>Озвучивает немецкое слово вместе с артиклем (но без пометки "(Pl.)").</summary>
    public async Task<TtsSpeakResult> SpeakCardWordAsync(VocabCard card)
    {
        var phrase = card.SpokenGermanWord;
        return await SpeakTextAsync(phrase);
    }

    /// <summary>Озвучивает немецкое предложение-пример.</summary>
    public async Task<TtsSpeakResult> SpeakCardExampleAsync(VocabCard card)
    {
        return await SpeakTextAsync(card.ExampleDe, "de-DE");
    }

    /// <summary>Озвучивает перевод карточки на родном языке ученика (ru-RU, uk-UA, tr-TR, ar-SA, en-US).</summary>
    public async Task<TtsSpeakResult> SpeakTranslationAsync(string? translationText, string ttsLocale)
    {
        return await SpeakTextAsync(translationText, ttsLocale);
    }

    public async Task<TtsSpeakResult> SpeakTextAsync(string? text, string lang = "de-DE")
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new TtsSpeakResult { Ok = false, Reason = "Пустой текст" };
        }

        try
        {
            return await _js.InvokeAsync<TtsSpeakResult>("deutschTts.speak", text, CurrentRate, lang);
        }
        catch (Exception ex)
        {
            return new TtsSpeakResult { Ok = false, Reason = ex.Message };
        }
    }

    public async Task StopAsync()
    {
        try
        {
            await _js.InvokeVoidAsync("deutschTts.stop");
        }
        catch
        {
            // Игнорируем, если страница уже закрывается
        }
    }

    public async Task<TtsStatus> GetStatusAsync()
    {
        try
        {
            return await _js.InvokeAsync<TtsStatus>("deutschTts.getStatus");
        }
        catch
        {
            return new TtsStatus { Supported = false };
        }
    }
}
