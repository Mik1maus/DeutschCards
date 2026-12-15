// ============================================================================
// ФАЙЛ: SrsEngine.cs
// ЗАЧЕМ НУЖЕН: «Мозг» интервального повторения (Spaced Repetition System).
// Мы используем упрощённый, но научно доказанный гибрид систем Лейтнера и SM-2:
//   - Нажал «Знаю» -> слово откладывается всё дальше: 1д -> 3д -> 7д -> 18д -> ... (до 180 дней).
//   - Нажал «Повторить» -> слово вернётся через 10 минут И прямо в текущей тренировке через пару карт!
// Алгоритм полностью детерминированный (время передаётся аргументом nowUtc),
// поэтому его суперлегко тестировать и понимать.
// ============================================================================

using DeutschCards.Core.Models;

namespace DeutschCards.Core.Services;

/// <summary>
/// Интерфейс движка интервального повторения.
/// </summary>
public interface ISrsEngine
{
    UserCardProgress ApplyReview(
        UserCardProgress? current,
        string userId,
        string cardId,
        ReviewOutcome outcome,
        DateTimeOffset nowUtc);

    List<VocabCard> BuildStudyQueue(
        IReadOnlyList<VocabCard> allCards,
        IReadOnlyDictionary<string, UserCardProgress> progressByCardId,
        DateTimeOffset nowUtc,
        int maxNewCards = 20,
        bool cramMode = false,
        string? categoryFilter = null,
        string? cefrFilter = null,
        bool? personalOnly = null);

    void RequeueForCurrentSession(
        List<VocabCard> queue,
        VocabCard missedCard,
        Dictionary<string, int> sessionRetryCounts,
        int maxIntraSessionRetries = 3);

    StudyDeckStats ComputeStats(
        IReadOnlyList<VocabCard> cards,
        IReadOnlyDictionary<string, UserCardProgress> progressByCardId,
        DateTimeOffset nowUtc);
}

/// <summary>
/// Реализация гибридного движка Leitner-SM2 для 2-кнопочного обучения («Знаю» / «Повторить»).
/// </summary>
public sealed class SrsEngine : ISrsEngine
{
    private const double MinEaseFactor = 1.30;
    private const double MaxEaseFactor = 3.00;
    private const double DefaultEaseFactor = 2.50;
    private const int MaxBoxLevel = 6;
    private const int MaxIntervalDays = 180;

    /// <summary>
    /// Пересчитывает состояние карточки после нажатия «Знаю» или «Повторить».
    /// Возвращает НОВЫЙ объект прогресса (не мутируя исходный).
    /// </summary>
    public UserCardProgress ApplyReview(
        UserCardProgress? current,
        string userId,
        string cardId,
        ReviewOutcome outcome,
        DateTimeOffset nowUtc)
    {
        // Шаг 1: Если слова раньше не было в прогрессе, создаём стартовую запись
        var next = current is null
            ? UserCardProgress.CreateInitial(userId, cardId, nowUtc)
            : current.Clone();

        next.UserId = userId;
        next.CardId = cardId;
        next.TotalReviews += 1;
        next.LastReviewedAtUtc = nowUtc;
        next.UpdatedAtUtc = nowUtc;

        // Защита от некорректного ease_factor из повреждённых данных
        if (next.EaseFactor < MinEaseFactor || next.EaseFactor > MaxEaseFactor)
        {
            next.EaseFactor = DefaultEaseFactor;
        }

        if (outcome == ReviewOutcome.Know)
        {
            // Шаг 2A: Пользователь знает слово!
            next.CorrectReviews += 1;
            next.RepetitionCount += 1;
            next.BoxLevel = Math.Min(MaxBoxLevel, next.BoxLevel + 1);
            next.EaseFactor = Math.Min(MaxEaseFactor, Math.Round(next.EaseFactor + 0.05, 2));

            // Расчёт интервала: 1 день -> 3 дня -> 7 дней -> умножаем на коэффициент лёгкости
            next.IntervalDays = next.RepetitionCount switch
            {
                1 => 1,
                2 => 3,
                3 => 7,
                _ => Math.Min(
                    MaxIntervalDays,
                    Math.Max(next.IntervalDays + 1, (int)Math.Round(next.IntervalDays * next.EaseFactor)))
            };

            next.NextReviewAtUtc = nowUtc.AddDays(next.IntervalDays);
        }
        else
        {
            // Шаг 2B: Пользователь нажал «Повторить» — сбрасываем серию, но сохраняем статистику промаха
            if (next.RepetitionCount > 0)
            {
                next.LapseCount += 1;
            }

            next.RepetitionCount = 0;
            next.BoxLevel = next.BoxLevel <= 1 ? 0 : 1;
            next.EaseFactor = Math.Max(MinEaseFactor, Math.Round(next.EaseFactor - 0.20, 2));
            next.IntervalDays = 0;
            next.NextReviewAtUtc = nowUtc.AddMinutes(10);
        }

        return next;
    }

    /// <summary>
    /// Собирает очередь карточек на тренировку:
    ///   - В обычном режиме: сначала слова, пора повторять которые уже наступила (due),
    ///     перемежая их порцией новых слов (чтобы мозг не уставал от одних новинок).
    ///   - В режиме «Учить ещё» (cramMode = true): возвращает все отфильтрованные карточки,
    ///     сортируя трудные и невыученные вперёд.
    /// </summary>
    public List<VocabCard> BuildStudyQueue(
        IReadOnlyList<VocabCard> allCards,
        IReadOnlyDictionary<string, UserCardProgress> progressByCardId,
        DateTimeOffset nowUtc,
        int maxNewCards = 20,
        bool cramMode = false,
        string? categoryFilter = null,
        string? cefrFilter = null,
        bool? personalOnly = null)
    {
        // Шаг 1: Применяем фильтры (тема, уровень A1/A2/B1, личные/общие)
        var filtered = allCards.Where(card =>
        {
            if (!string.IsNullOrWhiteSpace(categoryFilter) &&
                !string.Equals(card.Category, categoryFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(cefrFilter) &&
                !string.Equals(card.CefrLevel, cefrFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (personalOnly.HasValue && card.IsPersonal != personalOnly.Value)
            {
                return false;
            }

            return true;
        }).ToList();

        if (filtered.Count == 0)
        {
            return new List<VocabCard>();
        }

        // Режим свободной тренировки («Учить ещё» — например, в длинной поездке в автобусе)
        if (cramMode)
        {
            return filtered
                .OrderBy(c => progressByCardId.TryGetValue(c.Id, out var p) ? p.BoxLevel : -1)
                .ThenBy(c => progressByCardId.TryGetValue(c.Id, out var p) ? p.NextReviewAtUtc : DateTimeOffset.MinValue)
                .ThenBy(c => c.Word, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Шаг 2: Делим слова на «Пора повторить» (due) и «Новые» (new)
        var dueCards = new List<(VocabCard Card, DateTimeOffset NextReview)>();
        var newCards = new List<VocabCard>();

        foreach (var card in filtered)
        {
            if (!progressByCardId.TryGetValue(card.Id, out var progress) || progress.IsNew)
            {
                newCards.Add(card);
            }
            else if (progress.IsDue(nowUtc))
            {
                dueCards.Add((card, progress.NextReviewAtUtc));
            }
        }

        var orderedDue = dueCards
            .OrderBy(x => x.NextReview)
            .Select(x => x.Card)
            .ToList();

        var cappedNew = newCards
            .Take(Math.Max(0, maxNewCards))
            .ToList();

        // Шаг 3: Чередуем 3 повторения -> 1 новое слово (комфортный ритм для памяти)
        var result = new List<VocabCard>(orderedDue.Count + cappedNew.Count);
        int dueIdx = 0;
        int newIdx = 0;

        while (dueIdx < orderedDue.Count || newIdx < cappedNew.Count)
        {
            for (int k = 0; k < 3 && dueIdx < orderedDue.Count; k++)
            {
                result.Add(orderedDue[dueIdx++]);
            }

            if (newIdx < cappedNew.Count)
            {
                result.Add(cappedNew[newIdx++]);
            }
        }

        return result;
    }

    /// <summary>
    /// Если ты нажал «Повторить», возвращаем эту карточку чуть дальше в текущей очереди
    /// (через 4 карточки или в конец, если осталось меньше), чтобы закрепить слово прямо сейчас.
    /// </summary>
    public void RequeueForCurrentSession(
        List<VocabCard> queue,
        VocabCard missedCard,
        Dictionary<string, int> sessionRetryCounts,
        int maxIntraSessionRetries = 3)
    {
        sessionRetryCounts.TryGetValue(missedCard.Id, out var alreadyRetried);
        if (alreadyRetried >= maxIntraSessionRetries)
        {
            return;
        }

        sessionRetryCounts[missedCard.Id] = alreadyRetried + 1;
        var insertIndex = Math.Min(4, queue.Count);
        queue.Insert(insertIndex, missedCard);
    }

    /// <summary>
    /// Считает статистику колоды: сколько всего слов, сколько на повторение, сколько выучено.
    /// </summary>
    public StudyDeckStats ComputeStats(
        IReadOnlyList<VocabCard> cards,
        IReadOnlyDictionary<string, UserCardProgress> progressByCardId,
        DateTimeOffset nowUtc)
    {
        int due = 0;
        int newCount = 0;
        int learning = 0;
        int mastered = 0;
        int reviewedToday = 0;
        var todayUtcDate = nowUtc.UtcDateTime.Date;

        foreach (var card in cards)
        {
            if (!progressByCardId.TryGetValue(card.Id, out var p) || p.IsNew)
            {
                newCount++;
                continue;
            }

            if (p.LastReviewedAtUtc.HasValue && p.LastReviewedAtUtc.Value.UtcDateTime.Date == todayUtcDate)
            {
                reviewedToday++;
            }

            if (p.IsDue(nowUtc))
            {
                due++;
            }

            if (p.IsMastered)
            {
                mastered++;
            }
            else
            {
                learning++;
            }
        }

        return new StudyDeckStats
        {
            TotalCards = cards.Count,
            DueNowCount = due,
            NewCount = newCount,
            LearningCount = learning,
            MasteredCount = mastered,
            ReviewedTodayCount = reviewedToday
        };
    }
}
