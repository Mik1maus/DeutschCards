// ============================================================================
// ФАЙЛ: GroupModels.cs
// ЗАЧЕМ НУЖЕН: Модели для групповой работы (ты + одногруппники с курсов),
// предложений новых слов, настроек подключения к Supabase и очереди
// офлайн-синхронизации (когда учишь слова в автобусе без интернета).
// ============================================================================

using System.Text.Json.Serialization;

namespace DeutschCards.Core.Models;

/// <summary>
/// Учебная группа курсов немецкого языка (например, «Курсы A2 — Группа 3»).
/// </summary>
public sealed class CourseGroup
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Код приглашения вида DE-XXXX-XXXX.
    /// Кидаешь его другу с курсов — и он попадает именно в твою закрытую группу.
    /// </summary>
    [JsonPropertyName("invite_code")]
    public string InviteCode { get; set; } = string.Empty;

    [JsonPropertyName("created_by")]
    public string? CreatedBy { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Профиль пользователя (хранит имя, ID группы и роль: Admin или Student).
/// </summary>
public sealed class UserProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("group_id")]
    public string? GroupId { get; set; }

    [JsonPropertyName("role")]
    public UserRole Role { get; set; } = UserRole.Student;

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Предложенное одногруппником слово с урока.
/// Ученик не может сломать общую колоду напрямую — его слово попадает сюда в статус Pending,
/// а Админ (ты) одной кнопкой проверяет артикль и одобряет его для всей группы!
/// </summary>
public sealed class WordSuggestion
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    [JsonPropertyName("group_id")]
    public string? GroupId { get; set; }

    [JsonPropertyName("suggested_by")]
    public string? SuggestedBy { get; set; }

    [JsonPropertyName("suggested_by_name")]
    public string SuggestedByName { get; set; } = "Одногруппник";

    [JsonPropertyName("part_of_speech")]
    public PartOfSpeech PartOfSpeech { get; set; } = PartOfSpeech.Noun;

    [JsonPropertyName("article")]
    public GermanArticle Article { get; set; } = GermanArticle.None;

    [JsonPropertyName("word")]
    public string Word { get; set; } = string.Empty;

    [JsonPropertyName("plural_form")]
    public string PluralForm { get; set; } = string.Empty;

    [JsonPropertyName("verb_forms")]
    public string VerbForms { get; set; } = string.Empty;

    [JsonPropertyName("translation_ru")]
    public string TranslationRu { get; set; } = string.Empty;

    [JsonPropertyName("example_de")]
    public string ExampleDe { get; set; } = string.Empty;

    [JsonPropertyName("example_ru")]
    public string ExampleRu { get; set; } = string.Empty;

    [JsonPropertyName("cefr_level")]
    public string CefrLevel { get; set; } = "A1";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "С урока";

    [JsonPropertyName("status")]
    public SuggestionStatus Status { get; set; } = SuggestionStatus.Pending;

    [JsonPropertyName("admin_comment")]
    public string AdminComment { get; set; } = string.Empty;

    [JsonPropertyName("approved_card_id")]
    public string? ApprovedCardId { get; set; }

    [JsonPropertyName("reviewed_by")]
    public string? ReviewedBy { get; set; }

    [JsonPropertyName("reviewed_at")]
    public DateTimeOffset? ReviewedAtUtc { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Конвертирует одобренное предложение в полноценную карточку общей колоды.</summary>
    public VocabCard ToSharedCard(string? groupId, string? createdBy) => new()
    {
        Id = Guid.NewGuid().ToString(),
        GroupId = groupId,
        CreatedBy = createdBy,
        IsPersonal = false,
        PartOfSpeech = PartOfSpeech,
        Article = Article,
        Word = Word.Trim(),
        PluralForm = PluralForm.Trim(),
        VerbForms = VerbForms.Trim(),
        TranslationRu = TranslationRu.Trim(),
        ExampleDe = ExampleDe.Trim(),
        ExampleRu = ExampleRu.Trim(),
        CefrLevel = string.IsNullOrWhiteSpace(CefrLevel) ? "A1" : CefrLevel.Trim(),
        Category = string.IsNullOrWhiteSpace(Category) ? "С урока" : Category.Trim(),
        Source = "suggestion",
        CreatedAtUtc = DateTimeOffset.UtcNow,
        UpdatedAtUtc = DateTimeOffset.UtcNow
    };
}

/// <summary>
/// Запись в очереди офлайн-синхронизации (Outbox pattern).
/// Если ты учишь слова в автобусе без интернета, все ответы складываются в эту очередь
/// и автоматически улетают в облако Supabase, как только появляется сеть.
/// </summary>
public sealed class PendingSyncMutation
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Тип операции: "upsert_progress", "create_card", "create_suggestion".</summary>
    [JsonPropertyName("mutation_type")]
    public string MutationType { get; set; } = "upsert_progress";

    /// <summary>Идентификатор сущности (например, card_id) для схлопывания повторных изменений.</summary>
    [JsonPropertyName("entity_key")]
    public string EntityKey { get; set; } = string.Empty;

    /// <summary>Сериализованные данные в JSON.</summary>
    [JsonPropertyName("payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Настройки подключения к бесплатному проекту Supabase (URL + публичный ключ).
/// Хранятся либо в appsettings.json, либо задаются прямо в браузере в разделе «Группа и вход».
/// </summary>
public sealed class CloudConfig
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("publishableKey")]
    public string PublishableKey { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Url) &&
        !string.IsNullOrWhiteSpace(PublishableKey) &&
        Uri.TryCreate(Url.Trim(), UriKind.Absolute, out _);

    public string NormalizedUrl => Url.Trim().TrimEnd('/');
}

/// <summary>
/// Сохранённая сессия авторизации Supabase Auth (access + refresh токены).
/// </summary>
public sealed class AuthSession
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;

    [JsonPropertyName("expires_at_utc")]
    public DateTimeOffset ExpiresAtUtc { get; set; }

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(AccessToken) && !string.IsNullOrWhiteSpace(UserId);

    /// <summary>Пора ли обновить токен (обновляем за 90 секунд до истечения).</summary>
    public bool NeedsRefresh(DateTimeOffset nowUtc) =>
        !string.IsNullOrWhiteSpace(RefreshToken) && ExpiresAtUtc <= nowUtc.AddSeconds(90);
}

/// <summary>
/// Результат работы защищённой серверной функции Gemini (распознавание фото книги или текста чата).
/// </summary>
public sealed class AiExtractResponse
{
    [JsonPropertyName("modelUsed")]
    public string ModelUsed { get; set; } = string.Empty;

    [JsonPropertyName("cards")]
    public List<VocabCard> Cards { get; set; } = new();
}
