// ============================================================================
// ФАЙЛ: SyncReconciler.cs
// ЗАЧЕМ НУЖЕН: Решает главную проблему офлайн-приложений («учил слова в автобусе
// без интернета, а потом пришёл домой и открыл ноутбук»).
// SyncReconciler честно объединяет локальный прогресс и облачный прогресс
// из Supabase без потери выученных слов!
// ============================================================================

using DeutschCards.Core.Models;

namespace DeutschCards.Core.Services;

/// <summary>
/// Чистая логика слияния (reconciliation) локальных и облачных данных.
/// </summary>
public static class SyncReconciler
{
    /// <summary>
    /// Объединяет локальный и облачный прогресс по всем карточкам одного пользователя.
    /// Правило (Last-Write-Wins с защитой от потери):
    ///   - Берём запись с более свежим UpdatedAtUtc;
    ///   - Если время одинаковое — берём ту, где больше повторений (TotalReviews).
    /// </summary>
    public static Dictionary<string, UserCardProgress> MergeProgress(
        IReadOnlyDictionary<string, UserCardProgress> localProgress,
        IEnumerable<UserCardProgress> remoteProgress)
    {
        var merged = new Dictionary<string, UserCardProgress>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in localProgress)
        {
            merged[kv.Key] = kv.Value.Clone();
        }

        foreach (var remote in remoteProgress)
        {
            if (string.IsNullOrWhiteSpace(remote.CardId))
            {
                continue;
            }

            if (!merged.TryGetValue(remote.CardId, out var local))
            {
                merged[remote.CardId] = remote.Clone();
                continue;
            }

            // Выигрывает более свежая запись; при равенстве — та, где больше повторений
            bool remoteWins = remote.UpdatedAtUtc > local.UpdatedAtUtc
                || (remote.UpdatedAtUtc == local.UpdatedAtUtc && remote.TotalReviews > local.TotalReviews);

            if (remoteWins)
            {
                var winner = remote.Clone();
                // Никогда не уменьшаем счётчик общих повторений при слиянии
                winner.TotalReviews = Math.Max(local.TotalReviews, remote.TotalReviews);
                winner.CorrectReviews = Math.Max(local.CorrectReviews, remote.CorrectReviews);
                merged[remote.CardId] = winner;
            }
        }

        return merged;
    }

    /// <summary>
    /// Схлопывает очередь офлайн-мутаций (Outbox): если в автобусе ты ответил на одно
    /// и то же слово 3 раза подряд, в облако достаточно отправить только последний результат!
    /// </summary>
    public static List<PendingSyncMutation> CompactOutbox(IEnumerable<PendingSyncMutation> mutations)
    {
        var latestByKey = new Dictionary<string, PendingSyncMutation>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in mutations.OrderBy(x => x.CreatedAtUtc))
        {
            var compoundKey = $"{m.MutationType}:{m.EntityKey}";
            latestByKey[compoundKey] = m;
        }

        return latestByKey.Values
            .OrderBy(x => x.CreatedAtUtc)
            .ToList();
    }
}
