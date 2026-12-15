// ============================================================================
// ФАЙЛ: VocabCard.cs
// ЗАЧЕМ НУЖЕН: Главная модель данных — одна учебная карточка немецкого слова.
// Атрибуты [JsonPropertyName("...")] связывают C#-свойства (PascalCase)
// с колонками базы данных Supabase и JSON-файлов (snake_case).
// ============================================================================

using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DeutschCards.Core.Models;

/// <summary>
/// Карточка немецкого слова (общая для всей группы или личная карточка ученика).
/// </summary>
public sealed partial class VocabCard
{
    /// <summary>Уникальный идентификатор карточки (UUID в виде строки).</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>ID учебной группы в Supabase (null в локальном офлайн-демо режиме).</summary>
    [JsonPropertyName("group_id")]
    public string? GroupId { get; set; }

    /// <summary>ID пользователя, который создал карточку.</summary>
    [JsonPropertyName("created_by")]
    public string? CreatedBy { get; set; }

    /// <summary>
    /// Если true — это личное слово ученика (видно только ему).
    /// Если false — это слово из общей колоды всей группы курсов.
    /// </summary>
    [JsonPropertyName("is_personal")]
    public bool IsPersonal { get; set; }

    /// <summary>Часть речи (существительное, глагол, прилагательное, фраза).</summary>
    [JsonPropertyName("part_of_speech")]
    public PartOfSpeech PartOfSpeech { get; set; } = PartOfSpeech.Noun;

    /// <summary>Немецкий артикль (der, die, das, die_pl или пусто для глаголов/фраз).</summary>
    [JsonPropertyName("article")]
    public GermanArticle Article { get; set; } = GermanArticle.None;

    /// <summary>Само немецкое слово БЕЗ артикля (например, "Tisch", а не "der Tisch").</summary>
    [JsonPropertyName("word")]
    public string Word { get; set; } = string.Empty;

    /// <summary>Форма множественного числа (например, "die Tische" или "-e").</summary>
    [JsonPropertyName("plural_form")]
    public string PluralForm { get; set; } = string.Empty;

    /// <summary>Три формы глагола для глаголов (например, "gehen — ging — ist gegangen").</summary>
    [JsonPropertyName("verb_forms")]
    public string VerbForms { get; set; } = string.Empty;

    /// <summary>Короткая грамматическая подсказка (например, "отделяемая приставка" или "+ Dativ").</summary>
    [JsonPropertyName("grammar_note")]
    public string GrammarNote { get; set; } = string.Empty;

    /// <summary>Перевод на русский язык (основной базовый перевод).</summary>
    [JsonPropertyName("translation_ru")]
    public string TranslationRu { get; set; } = string.Empty;

    /// <summary>
    /// Переводы слова на все языки группы (ru, uk, tr, ar, en).
    /// Каждый одногруппник выбирает свой родной язык в шапке приложения!
    /// </summary>
    [JsonPropertyName("translations")]
    public Dictionary<string, string> Translations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Возвращает перевод карточки на выбранный язык (например "tr" или "ar").
    /// Если перевода на этот язык ещё нет, аккуратно откатывается к русскому или английскому.
    /// </summary>
    public string GetTranslation(string? langCode)
    {
        var code = string.IsNullOrWhiteSpace(langCode) ? "ru" : langCode.Trim().ToLowerInvariant();
        if (Translations.TryGetValue(code, out var found) && !string.IsNullOrWhiteSpace(found))
        {
            return found;
        }

        if (code == "ru" && !string.IsNullOrWhiteSpace(TranslationRu))
        {
            return TranslationRu;
        }

        if (!string.IsNullOrWhiteSpace(TranslationRu))
        {
            return TranslationRu;
        }

        return Translations.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
    }

    /// <summary>Живой пример предложения на немецком языке.</summary>
    [JsonPropertyName("example_de")]
    public string ExampleDe { get; set; } = string.Empty;

    /// <summary>Перевод примера на русский язык.</summary>
    [JsonPropertyName("example_ru")]
    public string ExampleRu { get; set; } = string.Empty;

    /// <summary>Уровень владения языком (A1, A2, B1, B2).</summary>
    [JsonPropertyName("cefr_level")]
    public string CefrLevel { get; set; } = "A1";

    /// <summary>Тематическая категория (например, «Дом и мебель», «Учёба и универ»).</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = "Общее";

    /// <summary>Личная заметка или ассоциация для запоминания.</summary>
    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    /// <summary>Откуда пришла карточка: seed, manual, notebooklm_import, gemini_photo, gemini_text, suggestion, share_target.</summary>
    [JsonPropertyName("source")]
    public string Source { get; set; } = "manual";

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    // ------------------------------------------------------------------------
    // Вычисляемые свойства ([JsonIgnore] — в JSON не пишутся, считаются на лету)
    // ------------------------------------------------------------------------

    /// <summary>Есть ли у карточки артикль.</summary>
    [JsonIgnore]
    public bool HasArticle => Article != GermanArticle.None;

    /// <summary>Текст артикля для показа на экране ("der", "die", "das", "die (Pl.)" или "").</summary>
    [JsonIgnore]
    public string DisplayArticlePrefix => Article.ToDisplayText();

    /// <summary>Текст артикля для озвучки ("die (Pl.)" превращается в "die").</summary>
    [JsonIgnore]
    public string SpokenArticlePrefix => Article.ToSpokenText();

    /// <summary>CSS-класс цвета артикля для интерфейса.</summary>
    [JsonIgnore]
    public string ArticleCssClass => Article.ToCssClass();

    /// <summary>HEX-цвет артикля.</summary>
    [JsonIgnore]
    public string ArticleColorHex => Article.ToColorHex();

    /// <summary>Полная строка слова для отображения: например "der Tisch" или "aufstehen".</summary>
    [JsonIgnore]
    public string FullDisplayWord => HasArticle
        ? $"{DisplayArticlePrefix} {Word}".Trim()
        : Word.Trim();

    /// <summary>
    /// Чистая строка для произношения немецким диктором (TTS).
    /// Убирает пометки в скобках вроде "(Pl.)", точки разделения приставок "·" ("auf·stehen" -> "aufstehen")
    /// и двойные пробелы, чтобы голос звучал естественно.
    /// </summary>
    [JsonIgnore]
    public string SpokenGermanWord
    {
        get
        {
            var cleanedWord = CleanForSpeech(Word);
            if (string.IsNullOrWhiteSpace(cleanedWord))
            {
                return string.Empty;
            }

            var spokenArticle = SpokenArticlePrefix;
            if (string.IsNullOrEmpty(spokenArticle))
            {
                return cleanedWord;
            }

            // Если вдруг слово уже начинается с артикля, не дублируем его вслух
            if (cleanedWord.StartsWith(spokenArticle + " ", StringComparison.OrdinalIgnoreCase))
            {
                return cleanedWord;
            }

            return $"{spokenArticle} {cleanedWord}";
        }
    }

    /// <summary>
    /// Ключ для поиска дубликатов при импорте 300+ слов.
    /// ВАЖНО: включает и артикль, и нормализованное слово!
    /// Почему? В немецком "der See" (озеро) и "die See" (море) — это РАЗНЫЕ слова!
    /// </summary>
    [JsonIgnore]
    public string DuplicateKey => $"{Article.ToWireValue()}:{NormalizeForKey(Word)}";

    /// <summary>Строка с грамматическими формами (мн. число или 3 формы глагола).</summary>
    [JsonIgnore]
    public string GrammarSummary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(PluralForm))
            {
                parts.Add($"Pl.: {PluralForm.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(VerbForms))
            {
                parts.Add(VerbForms.Trim());
            }

            if (!string.IsNullOrWhiteSpace(GrammarNote))
            {
                parts.Add(GrammarNote.Trim());
            }

            return string.Join(" • ", parts);
        }
    }

    /// <summary>Создаёт независимую копию карточки (удобно при редактировании в модальном окне).</summary>
    public VocabCard Clone() => new()
    {
        Id = Id,
        GroupId = GroupId,
        CreatedBy = CreatedBy,
        IsPersonal = IsPersonal,
        PartOfSpeech = PartOfSpeech,
        Article = Article,
        Word = Word,
        PluralForm = PluralForm,
        VerbForms = VerbForms,
        GrammarNote = GrammarNote,
        TranslationRu = TranslationRu,
        Translations = new Dictionary<string, string>(Translations, StringComparer.OrdinalIgnoreCase),
        ExampleDe = ExampleDe,
        ExampleRu = ExampleRu,
        CefrLevel = CefrLevel,
        Category = Category,
        Notes = Notes,
        Source = Source,
        CreatedAtUtc = CreatedAtUtc,
        UpdatedAtUtc = UpdatedAtUtc
    };

    /// <summary>Нормализация слова для надёжного сравнения дубликатов (NFC для умлаутов ä/ö/ü/ß).</summary>
    public static string NormalizeForKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        // Приводим к Unicode NFC, чтобы буква "ä" (один символ) совпадала с "a + умлаут" (два символа)
        var nfc = text.Normalize(NormalizationForm.FormC).Trim();
        nfc = nfc.Replace("·", "").Replace("|", "");
        nfc = MultiWhitespaceRegex().Replace(nfc, " ");
        return nfc.ToLowerInvariant();
    }

    /// <summary>Очищает немецкое слово от технических пометок перед передачей в озвучку.</summary>
    public static string CleanForSpeech(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = ParentheticalRegex().Replace(text, " ");
        cleaned = cleaned.Replace("·", "").Replace("|", "");
        cleaned = MultiWhitespaceRegex().Replace(cleaned, " ").Trim();
        return cleaned;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex ParentheticalRegex();
}
