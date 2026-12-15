# 🧭 Шпаргалка по C#-коду DeutschCards (для изучения проекта)

Этот проект специально написан **чисто, без «магических» фреймворков** и с русскими комментариями в каждом файле, чтобы ты мог спокойно открыть его в Visual Studio / Rider / VS Code и разобраться, как устроено настоящее боевое C#-приложение.

---

## В каком порядке лучше читать код (от простого к сложному)

### 1. Модели данных (`src/DeutschCards.Core/Models/`)
Начни с них — это обычные C#-классы, описывающие сущности из жизни:
- [`GermanEnums.cs`](../src/DeutschCards.Core/Models/GermanEnums.cs) — перечисления `enum` (`GermanArticle`, `PartOfSpeech`, `UserRole`) и методы-расширения (например, почему `die (Pl.)` озвучивается как `die`).
- [`VocabCard.cs`](../src/DeutschCards.Core/Models/VocabCard.cs) — одна карточка слова. Обрати внимание на вычисляемые свойства `SpokenGermanWord` (очистка строки перед озвучкой) и `DuplicateKey` (почему `der See` и `die See` не считаются дубликатами!).
- [`UserCardProgress.cs`](../src/DeutschCards.Core/Models/UserCardProgress.cs) — личный прогресс изучения одного слова одним пользователем.
- [`GroupModels.cs`](../src/DeutschCards.Core/Models/GroupModels.cs) — учебная группа, предложения слов от друзей и очередь офлайн-синхронизации (`PendingSyncMutation`).

### 2. Бизнес-логика и алгоритмы (`src/DeutschCards.Core/Services/`)
Здесь вообще нет привязки к браузеру — это чистый C#, который можно запускать и тестировать где угодно:
- [`SrsEngine.cs`](../src/DeutschCards.Core/Services/SrsEngine.cs) — алгоритм умного повторения (Leitner + SM-2). Посмотри метод `ApplyReview` — вся математика расписана по шагам.
- [`BulkVocabularyParser.cs`](../src/DeutschCards.Core/Services/BulkVocabularyParser.cs) — парсер списков из NotebookLM/Gemini (регулярные выражения `[GeneratedRegex]`, разбор CSV, автоопределение русского/немецкого).
- [`SyncReconciler.cs`](../src/DeutschCards.Core/Services/SyncReconciler.cs) — как приложение не теряет выученные в автобусе слова, когда потом синхронизируется с ноутбуком.

### 3. Тесты (`tests/DeutschCards.Core.Tests/CoreDomainTests.cs`)
Открой [`CoreDomainTests.cs`](../tests/DeutschCards.Core.Tests/CoreDomainTests.cs) — на тестах проще всего увидеть, как вызывать классы из `DeutschCards.Core` и что они возвращают. Запустить тесты можно одной командой:
```bash
dotnet test DeutschCards.sln
```

### 4. Веб-приложение на Blazor WebAssembly (`src/DeutschCards.Web/`)
Blazor позволяет писать интерфейс браузера на C# + HTML (`.razor` файлы) вместо JavaScript:
- [`Program.cs`](../src/DeutschCards.Web/Program.cs) — регистрация сервисов (Dependency Injection).
- [`Services/WebSpeechTtsService.cs`](../src/DeutschCards.Web/Services/WebSpeechTtsService.cs) + [`wwwroot/js/ttsInterop.js`](../src/DeutschCards.Web/wwwroot/js/ttsInterop.js) — пример того, как C# вызывает встроенную функцию браузера (`IJSRuntime`).
- [`Services/SupabaseApiClient.cs`](../src/DeutschCards.Web/Services/SupabaseApiClient.cs) — обычные HTTP-запросы (`HttpClient`) к облачной базе данных без сторонних SDK.
- [`Services/HybridDeckAndProgressService.cs`](../src/DeutschCards.Web/Services/HybridDeckAndProgressService.cs) — главный сервис состояния (объединяет офлайн-демо и облачный режим).
- [`Pages/StudyPage.razor`](../src/DeutschCards.Web/Pages/StudyPage.razor) — главный экран карточек. Посмотри, как `@if (_isFlipped)` и `@onclick="AnswerAsync"` работают прямо на C#!

### 5. Безопасность на стороне сервера (`supabase/`)
- [`supabase/schema.sql`](../supabase/schema.sql) — таблицы PostgreSQL и **RLS (Row Level Security)**: правила прямо в базе данных, которые на уровне сервера не дают ученику удалить общую карточку или подсмотреть чужой прогресс.
- [`supabase/functions/gemini-extract/index.ts`](../supabase/functions/gemini-extract/index.ts) — серверная прослойка, прячущая секретный `GEMINI_API_KEY`.
