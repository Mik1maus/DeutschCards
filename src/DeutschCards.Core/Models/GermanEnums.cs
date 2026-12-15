// ============================================================================
// ФАЙЛ: GermanEnums.cs
// ЗАЧЕМ НУЖЕН: Здесь собраны перечисления (enum) — фиксированные списки
// допустимых значений (артикли, части речи, роли пользователей и т.д.).
// Использование enum защищает код от опечаток: компилятор C# сам проверит,
// что мы не написали "derr" вместо "der".
// ============================================================================

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeutschCards.Core.Models;

/// <summary>
/// Артикль немецкого существительного.
/// В немецком род слова критически важен, поэтому мы храним артикль отдельным полем,
/// чтобы красить карточку в нужный цвет (синий / красный / зелёный / фиолетовый)
/// и уметь прятать артикль в режиме тренировки!
/// </summary>
[JsonConverter(typeof(GermanArticleJsonConverter))]
public enum GermanArticle
{
    /// <summary>Без артикля (глаголы, прилагательные, устойчивые фразы).</summary>
    None = 0,

    /// <summary>Мужской род (maskulin) — синий цвет (#1D4ED8).</summary>
    Der = 1,

    /// <summary>Женский род (feminin) — красный цвет (#DC2626).</summary>
    Die = 2,

    /// <summary>Средний род (neutrum) — зелёный цвет (#15803D).</summary>
    Das = 3,

    /// <summary>Только множественное число, например «die Eltern» — фиолетовый цвет (#7C3AED).</summary>
    DiePlural = 4
}

/// <summary>
/// Часть речи немецкого слова.
/// </summary>
[JsonConverter(typeof(PartOfSpeechJsonConverter))]
public enum PartOfSpeech
{
    Noun = 0,
    Verb = 1,
    Adjective = 2,
    Phrase = 3,
    Other = 4
}

/// <summary>
/// Роль пользователя внутри учебной группы.
/// Admin — создатель группы (ты): может редактировать общую колоду и одобрять слова.
/// Student — одногруппник: учит общую колоду со своим прогрессом, добавляет личные слова и предлагает слова админу.
/// </summary>
[JsonConverter(typeof(UserRoleJsonConverter))]
public enum UserRole
{
    Student = 0,
    Admin = 1
}

/// <summary>
/// Результат ответа на карточке: у нас простая 2-кнопочная система для автобуса.
/// </summary>
public enum ReviewOutcome
{
    /// <summary>Кнопка «Повторить» — слово вернётся через пару карточек и через 10 минут.</summary>
    Repeat = 0,

    /// <summary>Кнопка «Знаю» — интервал до следующего повторения увеличивается (1д -> 3д -> 7д...).</summary>
    Know = 1
}

/// <summary>
/// Статус предложенного одногруппником слова.
/// </summary>
[JsonConverter(typeof(SuggestionStatusJsonConverter))]
public enum SuggestionStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

/// <summary>
/// Удобные методы-расширения (extension methods) для работы с артиклями и частями речи.
/// </summary>
public static class GermanEnumExtensions
{
    /// <summary>Как артикль хранится в JSON и в базе данных Supabase.</summary>
    public static string ToWireValue(this GermanArticle article) => article switch
    {
        GermanArticle.Der => "der",
        GermanArticle.Die => "die",
        GermanArticle.Das => "das",
        GermanArticle.DiePlural => "die_pl",
        _ => ""
    };

    /// <summary>Преобразует строку из базы или пользовательского ввода в enum GermanArticle.</summary>
    public static GermanArticle ParseArticle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return GermanArticle.None;
        }

        var normalized = raw.Trim().ToLowerInvariant();
        return normalized switch
        {
            "der" => GermanArticle.Der,
            "die" => GermanArticle.Die,
            "das" => GermanArticle.Das,
            "die_pl" or "die (pl.)" or "die (pl)" or "die pl" or "pl" => GermanArticle.DiePlural,
            _ => GermanArticle.None
        };
    }

    /// <summary>Как артикль красиво показывается на карточке пользователю.</summary>
    public static string ToDisplayText(this GermanArticle article) => article switch
    {
        GermanArticle.Der => "der",
        GermanArticle.Die => "die",
        GermanArticle.Das => "das",
        GermanArticle.DiePlural => "die (Pl.)",
        _ => ""
    };

    /// <summary>
    /// Как артикль передаётся в голосовой синтезатор (TTS).
    /// Важно: для "die (Pl.)" мы говорим просто "die", иначе робот вслух прочитает «пэ эль»!
    /// </summary>
    public static string ToSpokenText(this GermanArticle article) => article switch
    {
        GermanArticle.Der => "der",
        GermanArticle.Die => "die",
        GermanArticle.Das => "das",
        GermanArticle.DiePlural => "die",
        _ => ""
    };

    /// <summary>CSS-класс для раскраски карточки (синий/красный/зелёный/фиолетовый).</summary>
    public static string ToCssClass(this GermanArticle article) => article switch
    {
        GermanArticle.Der => "article-der",
        GermanArticle.Die => "article-die",
        GermanArticle.Das => "article-das",
        GermanArticle.DiePlural => "article-die-pl",
        _ => "article-none"
    };

    /// <summary>HEX-цвет артикля (удобно для inline-стилей и тестов).</summary>
    public static string ToColorHex(this GermanArticle article) => article switch
    {
        GermanArticle.Der => "#1D4ED8",
        GermanArticle.Die => "#DC2626",
        GermanArticle.Das => "#15803D",
        GermanArticle.DiePlural => "#7C3AED",
        _ => "#475569"
    };

    /// <summary>Читаемое русское название части речи для интерфейса.</summary>
    public static string ToRussianLabel(this PartOfSpeech pos) => pos switch
    {
        PartOfSpeech.Noun => "существительное",
        PartOfSpeech.Verb => "глагол",
        PartOfSpeech.Adjective => "прилагательное",
        PartOfSpeech.Phrase => "фраза",
        _ => "слово"
    };

    public static string ToWireValue(this PartOfSpeech pos) => pos switch
    {
        PartOfSpeech.Noun => "noun",
        PartOfSpeech.Verb => "verb",
        PartOfSpeech.Adjective => "adjective",
        PartOfSpeech.Phrase => "phrase",
        _ => "other"
    };

    public static PartOfSpeech ParsePartOfSpeech(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return PartOfSpeech.Noun;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "noun" or "существительное" or "сущ" => PartOfSpeech.Noun,
            "verb" or "глагол" or "гл" => PartOfSpeech.Verb,
            "adjective" or "adj" or "прилагательное" or "прил" => PartOfSpeech.Adjective,
            "phrase" or "фраза" or "выражение" => PartOfSpeech.Phrase,
            _ => PartOfSpeech.Other
        };
    }

    public static string ToWireValue(this UserRole role) => role == UserRole.Admin ? "admin" : "student";

    public static string ToRussianLabel(this UserRole role) => role == UserRole.Admin ? "Админ" : "Ученик";

    public static string ToWireValue(this SuggestionStatus status) => status switch
    {
        SuggestionStatus.Approved => "approved",
        SuggestionStatus.Rejected => "rejected",
        _ => "pending"
    };
}

// ----------------------------------------------------------------------------
// Кастомные JSON-конвертеры: учат System.Text.Json переводить наши C# enum
// в аккуратные строчки ("der", "die_pl", "noun", "admin"), которые понимает
// база PostgreSQL / Supabase и наш файл seed-words.json.
// ----------------------------------------------------------------------------

public sealed class GermanArticleJsonConverter : JsonConverter<GermanArticle>
{
    public override GermanArticle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String
            ? GermanEnumExtensions.ParseArticle(reader.GetString())
            : GermanArticle.None;

    public override void Write(Utf8JsonWriter writer, GermanArticle value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToWireValue());
}

public sealed class PartOfSpeechJsonConverter : JsonConverter<PartOfSpeech>
{
    public override PartOfSpeech Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String
            ? GermanEnumExtensions.ParsePartOfSpeech(reader.GetString())
            : PartOfSpeech.Other;

    public override void Write(Utf8JsonWriter writer, PartOfSpeech value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToWireValue());
}

public sealed class UserRoleJsonConverter : JsonConverter<UserRole>
{
    public override UserRole Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return string.Equals(text?.Trim(), "admin", StringComparison.OrdinalIgnoreCase)
            ? UserRole.Admin
            : UserRole.Student;
    }

    public override void Write(Utf8JsonWriter writer, UserRole value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToWireValue());
}

public sealed class SuggestionStatusJsonConverter : JsonConverter<SuggestionStatus>
{
    public override SuggestionStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString()?.Trim().ToLowerInvariant() : null;
        return text switch
        {
            "approved" => SuggestionStatus.Approved,
            "rejected" => SuggestionStatus.Rejected,
            _ => SuggestionStatus.Pending
        };
    }

    public override void Write(Utf8JsonWriter writer, SuggestionStatus value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToWireValue());
}
