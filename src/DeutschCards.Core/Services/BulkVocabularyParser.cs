// ============================================================================
// ФАЙЛ: BulkVocabularyParser.cs
// ЗАЧЕМ НУЖЕН: Умный 6-форматный парсер списков немецких слов из NotebookLM,
// чата Gemini, Google Таблиц, CSV и Markdown!
// Ты просто копируешь свои 300+ слов «как есть» — и этот C#-класс сам:
//   1) понимает формат (таблица Markdown, TSV, CSV через ; или ,, списки с тире, блоки с "Пример:");
//   2) выделяет артикль (der / die / das / die (Pl.)) в отдельное поле;
//   3) вытаскивает множественное число из скобок вроде "der Hund (-e)";
//   4) если колонки перепутаны (сначала русский, потом немецкий) — сам меняет их местами;
//   5) отмечает дубликаты и предупреждает, если у существительного забыт артикль.
// ============================================================================

using System.Text;
using System.Text.RegularExpressions;
using DeutschCards.Core.Models;

namespace DeutschCards.Core.Services;

/// <summary>
/// Одна распознанная строка предпросмотра перед импортом в колоду.
/// </summary>
public sealed class ParsedCardDraft
{
    public VocabCard Card { get; init; } = new();
    public bool IsDuplicate { get; set; }
    public bool MissingArticleWarning { get; set; }
    public bool Selected { get; set; } = true;
    public string RawLine { get; init; } = string.Empty;
}

/// <summary>
/// Итоговый результат массового разбора текста.
/// </summary>
public sealed class BulkParseResult
{
    public List<ParsedCardDraft> Items { get; init; } = new();
    public string DetectedFormat { get; set; } = "Автоопределение";
    public int SkippedEmptyOrHeaderLines { get; set; }
    public int DuplicateCount => Items.Count(i => i.IsDuplicate);
    public int MissingArticleCount => Items.Count(i => i.MissingArticleWarning);
}

/// <summary>
/// Интерфейс парсера списков слов.
/// </summary>
public interface IBulkVocabularyParser
{
    BulkParseResult Parse(
        string rawText,
        IEnumerable<VocabCard>? existingCards = null,
        string defaultCategory = "Импорт NotebookLM",
        string defaultCefr = "A1",
        string source = "notebooklm_import");
}

/// <summary>
/// Реализация 6-форматного парсера немецких слов.
/// </summary>
public sealed partial class BulkVocabularyParser : IBulkVocabularyParser
{
    public BulkParseResult Parse(
        string rawText,
        IEnumerable<VocabCard>? existingCards = null,
        string defaultCategory = "Импорт NotebookLM",
        string defaultCefr = "A1",
        string source = "notebooklm_import")
    {
        var result = new BulkParseResult();
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return result;
        }

        // Собираем ключи уже существующих слов (Article:NormalizedWord), чтобы пометить дубликаты
        var knownKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (existingCards is not null)
        {
            foreach (var c in existingCards)
            {
                knownKeys.Add(c.DuplicateKey);
            }
        }

        var lines = rawText
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');

        var detectedFormats = new HashSet<string>();
        ParsedCardDraft? lastDraft = null;

        for (int i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                result.SkippedEmptyOrHeaderLines++;
                continue;
            }

            // Пропускаем разделители Markdown-таблиц вида |---|---|
            if (MarkdownDividerRegex().IsMatch(rawLine))
            {
                result.SkippedEmptyOrHeaderLines++;
                continue;
            }

            // Проверяем, не является ли строка продолжением предыдущего слова (блок Gemini: "Пример: ..." / "Beispiel: ...")
            if (lastDraft is not null && TryAttachFollowUpLine(lastDraft.Card, rawLine))
            {
                detectedFormats.Add("Многострочный блок Gemini");
                continue;
            }

            // Пробуем разобрать строку как новую карточку в одном из 6 форматов
            if (!TryExtractFields(rawLine, out var germanRaw, out var russianRaw, out var pluralRaw, out var exampleDe, out var exampleRu, out var category, out var cefr, out var formatName))
            {
                result.SkippedEmptyOrHeaderLines++;
                continue;
            }

            // Пропускаем строки-заголовки таблиц (например "Слово | Перевод" или "Word,Translation")
            if (IsHeaderRow(germanRaw, russianRaw))
            {
                result.SkippedEmptyOrHeaderLines++;
                continue;
            }

            // Авто-исправление перепутанных колонок: если слева кириллица, а справа латиница — меняем местами!
            if (LooksRussian(germanRaw) && !LooksRussian(russianRaw))
            {
                (germanRaw, russianRaw) = (russianRaw, germanRaw);
            }

            // Убираем Markdown-выделение **жирный** и нумерацию списка "1. " / "- " / "• "
            germanRaw = CleanMarkdownAndBullets(germanRaw);
            russianRaw = CleanMarkdownAndBullets(russianRaw);

            if (string.IsNullOrWhiteSpace(germanRaw) || string.IsNullOrWhiteSpace(russianRaw))
            {
                result.SkippedEmptyOrHeaderLines++;
                continue;
            }

            // Выделяем артикль, множественное число в скобках и часть речи
            var (article, cleanWord, extractedPlural, pos) = ParseGermanTerm(germanRaw);
            if (string.IsNullOrWhiteSpace(pluralRaw) && !string.IsNullOrWhiteSpace(extractedPlural))
            {
                pluralRaw = extractedPlural;
            }

            var card = new VocabCard
            {
                Id = Guid.NewGuid().ToString(),
                PartOfSpeech = pos,
                Article = article,
                Word = cleanWord,
                PluralForm = pluralRaw.Trim(),
                TranslationRu = russianRaw.Trim(),
                ExampleDe = exampleDe.Trim(),
                ExampleRu = exampleRu.Trim(),
                Category = string.IsNullOrWhiteSpace(category) ? defaultCategory : category.Trim(),
                CefrLevel = string.IsNullOrWhiteSpace(cefr) ? defaultCefr : cefr.Trim().ToUpperInvariant(),
                Source = source,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            var isDup = !knownKeys.Add(card.DuplicateKey);

            // Предупреждение: в немецком все существительные пишутся с Заглавной буквы.
            // Если слово одно, начинается с заглавной и без артикля — подскажем студенту!
            var missingArticle = article == GermanArticle.None
                && pos == PartOfSpeech.Noun
                && !cleanWord.Contains(' ')
                && cleanWord.Length > 1
                && char.IsUpper(cleanWord[0]);

            var draft = new ParsedCardDraft
            {
                Card = card,
                IsDuplicate = isDup,
                MissingArticleWarning = missingArticle,
                Selected = !isDup,
                RawLine = rawLine
            };

            result.Items.Add(draft);
            detectedFormats.Add(formatName);
            lastDraft = draft;
        }

        result.DetectedFormat = detectedFormats.Count switch
        {
            0 => "Слова не найдены",
            1 => detectedFormats.First(),
            _ => string.Join(" + ", detectedFormats)
        };

        return result;
    }

    /// <summary>
    /// Прикрепляет строки-продолжения вида «Пример: ...», «Beispiel: ...», «Перевод примера: ...», «Мн. ч.: ...»
    /// к последней распознанной карточке.
    /// </summary>
    private static bool TryAttachFollowUpLine(VocabCard card, string line)
    {
        var clean = CleanMarkdownAndBullets(line);

        var exampleDeMatch = ExampleDePrefixRegex().Match(clean);
        if (exampleDeMatch.Success)
        {
            var body = exampleDeMatch.Groups[1].Value.Trim();
            // Иногда Gemini пишет пример и его русский перевод в одной строке через тире
            var split = DashSeparatorRegex().Split(body, 2);
            if (split.Length == 2 && LooksRussian(split[1]))
            {
                card.ExampleDe = split[0].Trim();
                card.ExampleRu = split[1].Trim();
            }
            else
            {
                card.ExampleDe = body;
            }

            return true;
        }

        var exampleRuMatch = ExampleRuPrefixRegex().Match(clean);
        if (exampleRuMatch.Success)
        {
            card.ExampleRu = exampleRuMatch.Groups[1].Value.Trim();
            return true;
        }

        var pluralMatch = PluralPrefixRegex().Match(clean);
        if (pluralMatch.Success)
        {
            card.PluralForm = pluralMatch.Groups[1].Value.Trim();
            return true;
        }

        var verbMatch = VerbFormsPrefixRegex().Match(clean);
        if (verbMatch.Success)
        {
            card.VerbForms = verbMatch.Groups[1].Value.Trim();
            card.PartOfSpeech = PartOfSpeech.Verb;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Определяет формат строки и вытаскивает из неё поля (слово, перевод, мн. число, пример, тему).
    /// </summary>
    private static bool TryExtractFields(
        string line,
        out string german,
        out string russian,
        out string plural,
        out string exampleDe,
        out string exampleRu,
        out string category,
        out string cefr,
        out string formatName)
    {
        german = russian = plural = exampleDe = exampleRu = category = cefr = formatName = string.Empty;

        // Формат 1: Markdown-таблица ("| der Tisch | стол | Der Tisch ist groß. |")
        if (line.Contains('|'))
        {
            var trimmed = line.Trim('|');
            var cols = trimmed.Split('|').Select(c => c.Trim()).ToArray();
            if (cols.Length >= 2)
            {
                formatName = "Markdown-таблица";
                MapTabularColumns(cols, out german, out russian, out plural, out exampleDe, out exampleRu, out category, out cefr);
                return true;
            }
        }

        // Формат 2: TSV (копирование напрямую из Google Таблиц / Excel)
        if (line.Contains('\t'))
        {
            var cols = line.Split('\t').Select(c => c.Trim()).ToArray();
            if (cols.Length >= 2)
            {
                formatName = "TSV (Таблицы)";
                MapTabularColumns(cols, out german, out russian, out plural, out exampleDe, out exampleRu, out category, out cefr);
                return true;
            }
        }

        // Формат 3: CSV с точкой с запятой (частый формат европейского Excel и NotebookLM)
        if (line.Contains(';'))
        {
            var cols = ParseCsvRow(line, ';');
            if (cols.Length >= 2)
            {
                formatName = "CSV (;)";
                MapTabularColumns(cols, out german, out russian, out plural, out exampleDe, out exampleRu, out category, out cefr);
                return true;
            }
        }

        // Формат 4: Список через тире / стрелку ("der Hund (-e) — собака", "1. gehen - идти")
        var dashMatch = DashLineRegex().Match(line);
        if (dashMatch.Success)
        {
            formatName = "Список через тире";
            german = dashMatch.Groups[1].Value.Trim();
            russian = dashMatch.Groups[2].Value.Trim();
            return true;
        }

        // Формат 5: Список через двоеточие или знак равенства ("der Tisch: стол", "lernen = учить")
        var colonMatch = ColonOrEqualsRegex().Match(line);
        if (colonMatch.Success)
        {
            formatName = "Список через двоеточие";
            german = colonMatch.Groups[1].Value.Trim();
            russian = colonMatch.Groups[2].Value.Trim();
            return true;
        }

        // Формат 6: Классический CSV через запятую ("der Tisch,стол,Der Tisch steht hier.")
        if (line.Contains(','))
        {
            var cols = ParseCsvRow(line, ',');
            if (cols.Length >= 2)
            {
                formatName = "CSV (,)";
                MapTabularColumns(cols, out german, out russian, out plural, out exampleDe, out exampleRu, out category, out cefr);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Раскладывает колонки таблицы (2..7 колонок) по полям карточки.
    /// Умеет узнавать как формат (Слово | Перевод | Пример), так и формат с отдельной колонкой артикля (der | Tisch | стол).
    /// </summary>
    private static void MapTabularColumns(
        string[] cols,
        out string german,
        out string russian,
        out string plural,
        out string exampleDe,
        out string exampleRu,
        out string category,
        out string cefr)
    {
        plural = exampleDe = exampleRu = category = cefr = string.Empty;

        // Проверяем: вдруг первая колонка — это отдельный артикль ("der" | "Tisch" | "стол")?
        int offset = 0;
        if (cols.Length >= 3 && IsStandaloneArticle(cols[0]))
        {
            german = $"{cols[0].Trim()} {cols[1].Trim()}";
            russian = cols[2].Trim();
            offset = 3;
        }
        else
        {
            german = cols[0].Trim();
            russian = cols[1].Trim();
            offset = 2;
        }

        // Оставшиеся колонки аккуратно распределяем (пример, перевод примера, мн. число, уровень, тема)
        for (int i = offset; i < cols.Length; i++)
        {
            var val = cols[i].Trim();
            if (string.IsNullOrWhiteSpace(val))
            {
                continue;
            }

            if (CefrRegex().IsMatch(val))
            {
                cefr = val.ToUpperInvariant();
            }
            else if (string.IsNullOrEmpty(plural) && (val.StartsWith("Pl", StringComparison.OrdinalIgnoreCase) || val.StartsWith("-") || val.StartsWith("¨")))
            {
                plural = val.Replace("Pl.:", "", StringComparison.OrdinalIgnoreCase).Replace("Pl:", "", StringComparison.OrdinalIgnoreCase).Trim();
            }
            else if (string.IsNullOrEmpty(exampleDe) && !LooksRussian(val) && val.Contains(' '))
            {
                exampleDe = val;
            }
            else if (string.IsNullOrEmpty(exampleRu) && LooksRussian(val) && val.Contains(' '))
            {
                exampleRu = val;
            }
            else if (string.IsNullOrEmpty(category))
            {
                category = val;
            }
        }
    }

    /// <summary>
    /// Разбирает немецкое выражение вроде «der Hund (-e)» или «die Eltern (Pl.)» или «aufstehen»
    /// на артикль, чистое слово, множественное число и часть речи.
    /// </summary>
    public static (GermanArticle Article, string CleanWord, string PluralForm, PartOfSpeech Pos) ParseGermanTerm(string rawGerman)
    {
        var text = CleanMarkdownAndBullets(rawGerman).Trim();
        var article = GermanArticle.None;
        var plural = string.Empty;

        // 1. Проверяем пометку (Pl.) / (Plural) — тогда это die (Pl.)
        var hasPluralTag = PluralTagRegex().IsMatch(text);
        if (hasPluralTag)
        {
            text = PluralTagRegex().Replace(text, " ").Trim();
        }

        // 2. Вытаскиваем множественное число из скобок в конце, например: "der Tisch (-e)" или "das Haus (¨-er)"
        var parenMatch = TrailingPluralParenRegex().Match(text);
        if (parenMatch.Success)
        {
            plural = parenMatch.Groups[1].Value.Trim();
            text = text[..parenMatch.Index].Trim();
        }

        // 3. Также поддерживаем словарный формат через запятую внутри колонки: "der Tisch, -e"
        var commaPluralMatch = CommaPluralSuffixRegex().Match(text);
        if (commaPluralMatch.Success && string.IsNullOrEmpty(plural))
        {
            plural = commaPluralMatch.Groups[1].Value.Trim();
            text = text[..commaPluralMatch.Index].Trim();
        }

        // 4. Выделяем ведущий артикль (der / die / das)
        var articleMatch = LeadingArticleRegex().Match(text);
        if (articleMatch.Success)
        {
            var artToken = articleMatch.Groups[1].Value.ToLowerInvariant();
            text = articleMatch.Groups[2].Value.Trim();
            article = artToken switch
            {
                "der" => GermanArticle.Der,
                "die" => hasPluralTag ? GermanArticle.DiePlural : GermanArticle.Die,
                "das" => GermanArticle.Das,
                _ => GermanArticle.None
            };
        }
        else if (hasPluralTag)
        {
            article = GermanArticle.DiePlural;
        }

        // 5. Определяем часть речи по простым правилам немецкого языка
        var pos = InferPartOfSpeech(article, text);

        return (article, text, plural, pos);
    }

    private static PartOfSpeech InferPartOfSpeech(GermanArticle article, string word)
    {
        if (article != GermanArticle.None)
        {
            return PartOfSpeech.Noun;
        }

        if (word.Contains(' '))
        {
            return PartOfSpeech.Phrase;
        }

        if (word.Length > 2 && char.IsUpper(word[0]))
        {
            return PartOfSpeech.Noun;
        }

        var lower = word.ToLowerInvariant();
        if (lower.EndsWith("en") || lower.EndsWith("eln") || lower.EndsWith("ern") || lower is "sein" or "tun")
        {
            return PartOfSpeech.Verb;
        }

        return PartOfSpeech.Adjective;
    }

    /// <summary>Убирает Markdown-звёздочки (**слово**), бэктики и маркеры списков ("1. ", "- ", "• ").</summary>
    public static string CleanMarkdownAndBullets(string input)
    {
        var s = input.Trim();
        s = LeadingBulletRegex().Replace(s, "");
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        return s.Trim();
    }

    /// <summary>Парсит одну строку CSV с поддержкой значений в кавычках ("слово, с запятой").</summary>
    private static string[] ParseCsvRow(string line, char delimiter)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == delimiter && !inQuotes)
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString().Trim());
        return fields.ToArray();
    }

    private static bool IsStandaloneArticle(string token)
    {
        var t = token.Trim().ToLowerInvariant();
        return t is "der" or "die" or "das" or "die (pl.)" or "die (pl)" or "die_pl";
    }

    private static bool IsHeaderRow(string col1, string col2)
    {
        var c1 = CleanMarkdownAndBullets(col1).ToLowerInvariant();
        var c2 = CleanMarkdownAndBullets(col2).ToLowerInvariant();
        return (c1 is "word" or "слово" or "немецкий" or "german" or "deutsch" or "термин" or "артикль" or "article")
            && (c2 is "translation" or "перевод" or "русский" or "russian" or "слово" or "word" or "значение");
    }

    /// <summary>Определяет, содержит ли строка преимущественно русские (кириллические) буквы.</summary>
    public static bool LooksRussian(string text)
    {
        int cyrillic = 0;
        int latin = 0;
        foreach (char ch in text)
        {
            if (ch is >= 'А' and <= 'я' or 'Ё' or 'ё')
            {
                cyrillic++;
            }
            else if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or 'ä' or 'ö' or 'ü' or 'Ä' or 'Ö' or 'Ü' or 'ß')
            {
                latin++;
            }
        }

        return cyrillic > latin;
    }

    [GeneratedRegex(@"^\|?[\s:\-]+\|[\s:\-|]+$")]
    private static partial Regex MarkdownDividerRegex();

    [GeneratedRegex(@"^\s*(?:[-*•–—]\s+|\d+[.)]\s+)+")]
    private static partial Regex LeadingBulletRegex();

    [GeneratedRegex(@"^(.+?)\s+(?:—|–|-|->|→)\s+(.+)$")]
    private static partial Regex DashLineRegex();

    [GeneratedRegex(@"\s+(?:—|–|-)\s+")]
    private static partial Regex DashSeparatorRegex();

    [GeneratedRegex(@"^([^:=]+?)\s*(?::|=)\s*(.+)$")]
    private static partial Regex ColonOrEqualsRegex();

    [GeneratedRegex(@"^(der|die|das)\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingArticleRegex();

    [GeneratedRegex(@"\(\s*(?:Pl\.?|Plural)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex PluralTagRegex();

    [GeneratedRegex(@"\s*\(([^)]{1,24})\)\s*$")]
    private static partial Regex TrailingPluralParenRegex();

    [GeneratedRegex(@",\s*(?:Pl\.?\s*)?([\-¨äöüÄÖÜa-zA-Z\s]{1,20})$")]
    private static partial Regex CommaPluralSuffixRegex();

    [GeneratedRegex(@"^(?:A1|A2|B1|B2|C1|C2)$", RegexOptions.IgnoreCase)]
    private static partial Regex CefrRegex();

    [GeneratedRegex(@"^(?:Пример|Beispiel|Example)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ExampleDePrefixRegex();

    [GeneratedRegex(@"^(?:Перевод(?:\s+примера)?|Translation)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ExampleRuPrefixRegex();

    [GeneratedRegex(@"^(?:Мн\.?\s*ч\.?|Plural|Pl\.?)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PluralPrefixRegex();

    [GeneratedRegex(@"^(?:Формы|Verbformen|3\s*формы)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex VerbFormsPrefixRegex();
}
