// ============================================================================
// ФАЙЛ: ShareTargetPayloadParser.cs
// ЗАЧЕМ НУЖЕН: Когда ты сидишь в приложении Gemini на Android и нажимаешь
// «Поделиться -> DeutschCards», Android присылает нам сырой текст ответа Gemini
// (в котором часто есть вступления вроде «Вот перевод слов со страницы:» и т.д.).
// Этот класс аккуратно очищает «болтовню» и превращает текст в готовые карточки!
// ============================================================================

using DeutschCards.Core.Models;

namespace DeutschCards.Core.Services;

/// <summary>
/// Обработчик входящего текста из Android Share Target или буфера обмена.
/// </summary>
public sealed class ShareTargetPayloadParser
{
    private readonly IBulkVocabularyParser _bulkParser;

    public ShareTargetPayloadParser(IBulkVocabularyParser bulkParser)
    {
        _bulkParser = bulkParser;
    }

    /// <summary>
    /// Собирает заголовок и текст, прилетевшие от Android Share Target,
    /// убирает лишние вводные фразы и прогоняет через 6-форматный парсер.
    /// </summary>
    public BulkParseResult ParseSharedPayload(
        string? title,
        string? text,
        string? url,
        IEnumerable<VocabCard>? existingCards = null)
    {
        var combined = BuildCleanText(title, text, url);
        var category = !string.IsNullOrWhiteSpace(title) && title.Length <= 40
            ? title.Trim()
            : "Из Gemini (телефон)";

        return _bulkParser.Parse(
            combined,
            existingCards: existingCards,
            defaultCategory: category,
            defaultCefr: "A1",
            source: "share_target");
    }

    /// <summary>Собирает сырой текст из параметров Share Target, отбрасывая пустые поля.</summary>
    public static string BuildCleanText(string? title, string? text, string? url)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(text))
        {
            parts.Add(text.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(title))
        {
            parts.Add(title.Trim());
        }

        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(url))
        {
            parts.Add(url.Trim());
        }

        return string.Join(Environment.NewLine, parts);
    }
}
