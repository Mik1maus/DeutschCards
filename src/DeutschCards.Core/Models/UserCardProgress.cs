// ============================================================================
// ФАЙЛ: UserCardProgress.cs
// ЗАЧЕМ НУЖЕН: Хранит личный прогресс изучения конкретной карточки
// конкретным пользователем.
// Благодаря тому, что ключ — это пара (UserId, CardId), вы с одногруппниками
// учите одну общую колоду слов, но у каждого СВОЯ статистика и интервалы!
// ============================================================================

using System.Text.Json.Serialization;

namespace DeutschCards.Core.Models;

/// <summary>
/// Личный прогресс пользователя по одной карточке для алгоритма интервального повторения (SRS).
/// </summary>
public sealed class UserCardProgress
{
    /// <summary>ID пользователя (в Демо-режиме "demo-admin" или "demo-student", в облаке — UUID из Supabase).</summary>
    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    /// <summary>ID карточки, к которой относится этот прогресс.</summary>
    [JsonPropertyName("card_id")]
    public string CardId { get; set; } = string.Empty;

    /// <summary>Уровень коробки Лейтнера от 0 (новое/забытое) до 6 (выучено надолго).</summary>
    [JsonPropertyName("box_level")]
    public int BoxLevel { get; set; }

    /// <summary>Сколько раз подряд пользователь уверенно нажал «Знаю».</summary>
    [JsonPropertyName("repetition_count")]
    public int RepetitionCount { get; set; }

    /// <summary>Сколько раз слово забывалось после того, как уже было выучено.</summary>
    [JsonPropertyName("lapse_count")]
    public int LapseCount { get; set; }

    /// <summary>Коэффициент лёгкости слова (SM-2): по умолчанию 2.50, от 1.30 (трудное) до 3.00 (лёгкое).</summary>
    [JsonPropertyName("ease_factor")]
    public double EaseFactor { get; set; } = 2.50;

    /// <summary>Текущий интервал до следующего повторения в днях.</summary>
    [JsonPropertyName("interval_days")]
    public int IntervalDays { get; set; }

    /// <summary>Дата и время (UTC), когда карточку нужно показать снова.</summary>
    [JsonPropertyName("next_review_at")]
    public DateTimeOffset NextReviewAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Когда последний раз отвечали на эту карточку.</summary>
    [JsonPropertyName("last_reviewed_at")]
    public DateTimeOffset? LastReviewedAtUtc { get; set; }

    /// <summary>Общее число повторений карточки.</summary>
    [JsonPropertyName("total_reviews")]
    public int TotalReviews { get; set; }

    /// <summary>Сколько из них были успешными («Знаю»).</summary>
    [JsonPropertyName("correct_reviews")]
    public int CorrectReviews { get; set; }

    /// <summary>Время последнего изменения записи (нужно для честной синхронизации после офлайна в автобусе).</summary>
    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Считаем слово уверенно освоенным, если оно дошло минимум до 3-й коробки (интервал >= 7 дней).</summary>
    [JsonIgnore]
    public bool IsMastered => BoxLevel >= 3 && IntervalDays >= 7;

    /// <summary>Была ли карточка хотя бы раз открыта в тренировке.</summary>
    [JsonIgnore]
    public bool IsNew => TotalReviews == 0;

    /// <summary>Пора ли повторять карточку прямо сейчас.</summary>
    public bool IsDue(DateTimeOffset nowUtc) => !IsNew && NextReviewAtUtc <= nowUtc;

    /// <summary>Создаёт стартовую запись прогресса для нового слова.</summary>
    public static UserCardProgress CreateInitial(string userId, string cardId, DateTimeOffset nowUtc) => new()
    {
        UserId = userId,
        CardId = cardId,
        BoxLevel = 0,
        RepetitionCount = 0,
        LapseCount = 0,
        EaseFactor = 2.50,
        IntervalDays = 0,
        NextReviewAtUtc = nowUtc,
        LastReviewedAtUtc = null,
        TotalReviews = 0,
        CorrectReviews = 0,
        UpdatedAtUtc = nowUtc
    };

    public UserCardProgress Clone() => new()
    {
        UserId = UserId,
        CardId = CardId,
        BoxLevel = BoxLevel,
        RepetitionCount = RepetitionCount,
        LapseCount = LapseCount,
        EaseFactor = EaseFactor,
        IntervalDays = IntervalDays,
        NextReviewAtUtc = NextReviewAtUtc,
        LastReviewedAtUtc = LastReviewedAtUtc,
        TotalReviews = TotalReviews,
        CorrectReviews = CorrectReviews,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// <summary>
/// Сводная статистика прогресса для отображения на экране обучения.
/// </summary>
public sealed class StudyDeckStats
{
    public int TotalCards { get; init; }
    public int DueNowCount { get; init; }
    public int NewCount { get; init; }
    public int LearningCount { get; init; }
    public int MasteredCount { get; init; }
    public int ReviewedTodayCount { get; init; }

    /// <summary>Процент выученных слов (0..100).</summary>
    public int MasteredPercent => TotalCards == 0
        ? 0
        : (int)Math.Round(MasteredCount * 100.0 / TotalCards);
}
