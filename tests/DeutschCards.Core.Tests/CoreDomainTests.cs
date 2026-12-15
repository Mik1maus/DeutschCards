// ============================================================================
// ФАЙЛ: CoreDomainTests.cs
// ЗАЧЕМ НУЖЕН: Автоматические тесты (xUnit) для всего C#-ядра DeutschCards.Core.
// Проверяют:
//   - корректность модели VocabCard, озвучки (без "(Pl.)") и ключа дубликатов ("der See" != "die See");
//   - математику умного повторения SrsEngine («Знаю» / «Повторить», возврат в сессию, статистику);
//   - все 6 форматов 300+ импортера BulkVocabularyParser + автопереворот RU<->DE;
//   - Android Share Target парсер и идемпотентное слияние офлайн-прогресса SyncReconciler;
//   - целостность и уникальность стартового словаря seed-words.json (>= 320 карточек!).
// ============================================================================

using System.Text.Json;
using DeutschCards.Core.Models;
using DeutschCards.Core.Services;
using Xunit;

namespace DeutschCards.Core.Tests;

public sealed class CoreDomainTests
{
    private readonly SrsEngine _srs = new();
    private readonly BulkVocabularyParser _parser = new();

    [Fact]
    public void VocabCard_SpokenWord_StripsPluralTagAndMiddleDot()
    {
        var eltern = new VocabCard
        {
            Article = GermanArticle.DiePlural,
            Word = "Eltern (Pl.)",
            PartOfSpeech = PartOfSpeech.Noun
        };

        Assert.Equal("die (Pl.)", eltern.DisplayArticlePrefix);
        Assert.Equal("die Eltern", eltern.SpokenGermanWord);

        var verb = new VocabCard
        {
            Article = GermanArticle.None,
            Word = "auf·stehen",
            PartOfSpeech = PartOfSpeech.Verb
        };

        Assert.Equal("aufstehen", verb.SpokenGermanWord);
    }

    [Fact]
    public void VocabCard_DuplicateKey_DistinguishesDerSeeAndDieSee()
    {
        var lake = new VocabCard { Article = GermanArticle.Der, Word = "See" };
        var sea = new VocabCard { Article = GermanArticle.Die, Word = "See" };

        Assert.NotEqual(lake.DuplicateKey, sea.DuplicateKey);
        Assert.Equal("der:see", lake.DuplicateKey);
        Assert.Equal("die:see", sea.DuplicateKey);
    }

    [Fact]
    public void SrsEngine_KnowProgression_FollowsLeitnerSm2Intervals()
    {
        var t0 = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        var p1 = _srs.ApplyReview(null, "u1", "c1", ReviewOutcome.Know, t0);
        Assert.Equal(1, p1.IntervalDays);
        Assert.Equal(1, p1.BoxLevel);
        Assert.Equal(2.55, p1.EaseFactor);
        Assert.Equal(t0.AddDays(1), p1.NextReviewAtUtc);

        var p2 = _srs.ApplyReview(p1, "u1", "c1", ReviewOutcome.Know, t0.AddDays(1));
        Assert.Equal(3, p2.IntervalDays);
        Assert.Equal(2, p2.BoxLevel);

        var p3 = _srs.ApplyReview(p2, "u1", "c1", ReviewOutcome.Know, t0.AddDays(4));
        Assert.Equal(7, p3.IntervalDays);
        Assert.Equal(3, p3.BoxLevel);
        Assert.True(p3.IsMastered);

        var p4 = _srs.ApplyReview(p3, "u1", "c1", ReviewOutcome.Know, t0.AddDays(11));
        Assert.True(p4.IntervalDays >= 18 && p4.IntervalDays <= 180);
    }

    [Fact]
    public void SrsEngine_RepeatOutcome_ResetsAndSchedulesIn10Minutes()
    {
        var t0 = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        var learned = _srs.ApplyReview(null, "u1", "c1", ReviewOutcome.Know, t0);
        var missed = _srs.ApplyReview(learned, "u1", "c1", ReviewOutcome.Repeat, t0.AddDays(1));

        Assert.Equal(0, missed.RepetitionCount);
        Assert.Equal(1, missed.LapseCount);
        Assert.Equal(0, missed.IntervalDays);
        Assert.Equal(t0.AddDays(1).AddMinutes(10), missed.NextReviewAtUtc);
        Assert.True(missed.EaseFactor < learned.EaseFactor);
    }

    [Fact]
    public void SrsEngine_RequeueInSession_ReinsertsUpToMaxRetries()
    {
        var cards = Enumerable.Range(1, 6)
            .Select(i => new VocabCard { Id = $"c{i}", Word = $"Wort{i}" })
            .ToList();
        var missed = new VocabCard { Id = "missed", Word = "Fehler" };
        var retries = new Dictionary<string, int>();

        _srs.RequeueForCurrentSession(cards, missed, retries, maxIntraSessionRetries: 2);
        Assert.Equal("missed", cards[4].Id);

        _srs.RequeueForCurrentSession(cards, missed, retries, maxIntraSessionRetries: 2);
        _srs.RequeueForCurrentSession(cards, missed, retries, maxIntraSessionRetries: 2);
        Assert.Equal(2, retries["missed"]);
    }

    [Fact]
    public void BulkParser_ParsesAllSixFormatsAndSwapsRuDeColumns()
    {
        var input = """
            | Слово | Перевод | Пример |
            |---|---|---|
            | der Tisch | стол | Der Tisch ist neu. |
            die Lampe	лампа	Die Lampe leuchtet.
            das Haus;дом;Das Haus ist groß.
            1. **der Hund (-e)** — собака
            Пример: Der Hund spielt im Park. — Собака играет в парке.
            die Katze: кошка
            книга,das Buch
            """;

        var result = _parser.Parse(input);

        Assert.Equal(6, result.Items.Count);
        Assert.Equal(GermanArticle.Der, result.Items[0].Card.Article);
        Assert.Equal("Tisch", result.Items[0].Card.Word);
        Assert.Equal("стол", result.Items[0].Card.TranslationRu);

        Assert.Equal("-e", result.Items[3].Card.PluralForm);
        Assert.Equal("Der Hund spielt im Park.", result.Items[3].Card.ExampleDe);
        Assert.Equal("Собака играет в парке.", result.Items[3].Card.ExampleRu);

        // Проверка авто-разворота колонок RU -> DE ("книга,das Buch")
        Assert.Equal(GermanArticle.Das, result.Items[5].Card.Article);
        Assert.Equal("Buch", result.Items[5].Card.Word);
        Assert.Equal("книга", result.Items[5].Card.TranslationRu);
    }

    [Fact]
    public void BulkParser_DetectsDuplicatesAndMissingArticles()
    {
        var existing = new[]
        {
            new VocabCard { Article = GermanArticle.Der, Word = "Tisch", TranslationRu = "стол" }
        };

        var input = """
            der Tisch — стол
            Fenster — окно
            """;

        var result = _parser.Parse(input, existing);
        Assert.Equal(2, result.Items.Count);
        Assert.True(result.Items[0].IsDuplicate);
        Assert.False(result.Items[0].Selected);

        Assert.False(result.Items[1].IsDuplicate);
        Assert.True(result.Items[1].MissingArticleWarning);
    }

    [Fact]
    public void ShareTargetParser_ParsesGeminiSharedText()
    {
        var shareParser = new ShareTargetPayloadParser(_parser);
        var result = shareParser.ParseSharedPayload(
            title: "Страница 42",
            text: "1. der Schlüssel — ключ\n2. die Tür — дверь",
            url: null);

        Assert.Equal(2, result.Items.Count);
        Assert.Equal("Страница 42", result.Items[0].Card.Category);
        Assert.Equal("share_target", result.Items[0].Card.Source);
    }

    [Fact]
    public void SyncReconciler_MergesOfflineAndCloudProgressWithoutDataLoss()
    {
        var t1 = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddHours(1);

        var local = new Dictionary<string, UserCardProgress>
        {
            ["c1"] = new() { UserId = "u1", CardId = "c1", BoxLevel = 2, TotalReviews = 4, CorrectReviews = 3, UpdatedAtUtc = t2 },
            ["c2"] = new() { UserId = "u1", CardId = "c2", BoxLevel = 1, TotalReviews = 2, CorrectReviews = 1, UpdatedAtUtc = t1 }
        };

        var remote = new[]
        {
            new UserCardProgress { UserId = "u1", CardId = "c1", BoxLevel = 1, TotalReviews = 2, CorrectReviews = 2, UpdatedAtUtc = t1 },
            new UserCardProgress { UserId = "u1", CardId = "c2", BoxLevel = 3, TotalReviews = 5, CorrectReviews = 5, UpdatedAtUtc = t2 }
        };

        var merged = SyncReconciler.MergeProgress(local, remote);
        Assert.Equal(2, merged["c1"].BoxLevel); // Локальный свежее (автобус победил)
        Assert.Equal(3, merged["c2"].BoxLevel); // Облачный свежее (ноутбук победил)
    }

    [Fact]
    public void SeedDataset_ContainsAtLeast320UniqueValidGermanCards()
    {
        var seedPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "DeutschCards.Web", "wwwroot", "data", "seed-words.json"));

        Assert.True(File.Exists(seedPath), $"Не найден файл словаря: {seedPath}");

        var json = File.ReadAllText(seedPath);
        var cards = JsonSerializer.Deserialize<List<VocabCard>>(json);

        Assert.NotNull(cards);
        Assert.True(cards!.Count >= 500, $"Ожидалось >= 500 слов из Lektion 0–7, найдено {cards.Count}");

        var uniqueKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards)
        {
            Assert.False(string.IsNullOrWhiteSpace(card.Word));
            Assert.False(string.IsNullOrWhiteSpace(card.TranslationRu));
            foreach (var lang in new[] { "ru", "uk", "tr", "ar", "en" })
            {
                Assert.False(string.IsNullOrWhiteSpace(card.GetTranslation(lang)), $"Нет перевода ({lang}) для {card.Word}");
            }
            Assert.True(uniqueKeys.Add(card.DuplicateKey), $"Найден дубликат: {card.DuplicateKey}");
        }

        // Проверяем, что в словаре есть все 4 цветных артикля (der, die, das, die (Pl.))
        Assert.Contains(cards, c => c.Article == GermanArticle.Der);
        Assert.Contains(cards, c => c.Article == GermanArticle.Die);
        Assert.Contains(cards, c => c.Article == GermanArticle.Das);
        Assert.Contains(cards, c => c.Article == GermanArticle.DiePlural);
    }
}
