// ============================================================================
// ФАЙЛ: HybridDeckAndProgressService.cs
// ЗАЧЕМ НУЖЕН: Главный «дирижёр» всего приложения DeutschCards!
// Он объединяет два режима работы бесшовно:
//   1) РЕЖИМ ДЕМО / ОФЛАЙН (работает СРАЗУ из коробки без регистрации!):
//      - 366 встроенных немецких слов из wwwroot/data/seed-words.json;
//      - Переключатель ролей «Админ <-> Ученик» с отдельным прогрессом для каждого;
//      - Всё сохраняется в память телефона (IndexedDB / localStorage).
//   2) РЕЖИМ ОБЛАКА ГРУППЫ (Supabase за 0$):
//      - Общая колода для тебя и ребят с курсов по инвайт-коду DE-XXXX-XXXX;
//      - Раздельный прогресс каждого, личные слова, модерация предложений;
//      - Офлайн-очередь Outbox: учишь в автобусе без сети -> дома само синхронизируется!
// ============================================================================

using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DeutschCards.Core.Models;
using DeutschCards.Core.Services;
using Microsoft.Extensions.Configuration;

namespace DeutschCards.Web.Services;

public sealed class HybridDeckAndProgressService
{
    private const string CloudConfigKey = "deutschcards:cloud_config";
    private const string SessionKey = "deutschcards:auth_session";
    private const string DemoCardsKey = "deutschcards:demo_cards";
    private const string DemoSuggestionsKey = "deutschcards:demo_suggestions";
    private const string DemoRoleKey = "deutschcards:demo_role";
    private const string OutboxKey = "deutschcards:outbox";

    private readonly HttpClient _localAssetsHttp;
    private readonly LocalStoreService _store;
    private readonly SupabaseApiClient _supabase;
    private readonly ISrsEngine _srs;
    private readonly IConfiguration _config;

    private bool _initialized;

    public event Action? StateChanged;

    public CloudConfig CloudConfig { get; private set; } = new();
    public AuthSession? Session { get; private set; }
    public UserProfile? Profile { get; private set; }
    public CourseGroup? Group { get; private set; }
    public bool IsOnline { get; private set; } = true;

    /// <summary>Включён ли облачный режим Supabase (иначе — локальный Демо-режим).</summary>
    public bool IsCloudMode => CloudConfig.IsConfigured;

    /// <summary>Выбранная роль в Демо-режиме (переключается в 1 клик в шапке).</summary>
    public UserRole DemoRole { get; private set; } = UserRole.Admin;

    /// <summary>Текущая активная роль пользователя.</summary>
    public UserRole ActiveRole => IsCloudMode
        ? (Profile?.Role ?? UserRole.Student)
        : DemoRole;

    public bool IsAdmin => ActiveRole == UserRole.Admin;

    /// <summary>Идентификатор текущего пользователя (используется как ключ для личного прогресса).</summary>
    public string ActiveUserId => IsCloudMode && Session is not null && Session.IsAuthenticated
        ? Session.UserId
        : (DemoRole == UserRole.Admin ? "demo-admin" : "demo-student");

    public string ActiveDisplayName => IsCloudMode && Profile is not null
        ? Profile.DisplayName
        : (DemoRole == UserRole.Admin ? "Ты (Админ)" : "Друг с курсов (Ученик)");

    public List<VocabCard> AllCards { get; private set; } = new();
    public Dictionary<string, UserCardProgress> ProgressByCardId { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<WordSuggestion> Suggestions { get; private set; } = new();
    public List<PendingSyncMutation> PendingOutbox { get; private set; } = new();

    public string LastStatusMessage { get; private set; } = string.Empty;

    public HybridDeckAndProgressService(
        HttpClient localAssetsHttp,
        LocalStoreService store,
        SupabaseApiClient supabase,
        ISrsEngine srs,
        IConfiguration config)
    {
        _localAssetsHttp = localAssetsHttp;
        _store = store;
        _supabase = supabase;
        _srs = srs;
        _config = config;
    }

    /// <summary>
    /// Карточки, видимые текущему пользователю:
    ///   - все общие карточки группы (IsPersonal == false)
    ///   - плюс ТОЛЬКО свои личные карточки (IsPersonal == true и CreatedBy == ActiveUserId)
    /// </summary>
    public IReadOnlyList<VocabCard> VisibleCards => AllCards
        .Where(c => !c.IsPersonal || string.Equals(c.CreatedBy, ActiveUserId, StringComparison.OrdinalIgnoreCase))
        .ToList();

    public IReadOnlyList<string> AvailableCategories => VisibleCards
        .Select(c => c.Category)
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(x => x)
        .ToList();

    public IReadOnlyList<string> AvailableCefrLevels => VisibleCards
        .Select(c => c.CefrLevel)
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(x => x)
        .ToList();

    /// <summary>Запускается один раз при открытии приложения.</summary>
    public async Task InitializeAsync()
    {
        if (_initialized) return;

        IsOnline = await _store.IsOnlineAsync();

        // 1. Загружаем настройки облака (приоритет: localStorage -> appsettings.json)
        var savedCloud = await _store.GetAsync<CloudConfig>(CloudConfigKey);
        if (savedCloud is not null && savedCloud.IsConfigured)
        {
            CloudConfig = savedCloud;
        }
        else
        {
            CloudConfig = new CloudConfig
            {
                Url = _config["Supabase:Url"] ?? string.Empty,
                PublishableKey = _config["Supabase:PublishableKey"] ?? string.Empty
            };
        }

        // 2. Восстанавливаем роль для Демо-режима и очередь офлайн-синхронизации
        var savedDemoRole = await _store.GetAsync<string>(DemoRoleKey);
        DemoRole = string.Equals(savedDemoRole, "student", StringComparison.OrdinalIgnoreCase)
            ? UserRole.Student
            : UserRole.Admin;

        PendingOutbox = await _store.GetAsync<List<PendingSyncMutation>>(OutboxKey) ?? new();

        if (IsCloudMode)
        {
            Session = await _store.GetAsync<AuthSession>(SessionKey);
            await LoadCachedCardsAndProgressAsync();
            if (Session is not null && Session.IsAuthenticated && IsOnline)
            {
                await SyncWithCloudAsync();
            }
        }
        else
        {
            await LoadDemoDataAsync();
        }

        _initialized = true;
        NotifyStateChanged();
    }

    // ------------------------------------------------------------------------
    // ПЕРЕКЛЮЧЕНИЕ РОЛИ В ДЕМО-РЕЖИМЕ (Админ <-> Ученик с раздельным прогрессом)
    // ------------------------------------------------------------------------

    public async Task ToggleDemoRoleAsync()
    {
        if (IsCloudMode) return;
        DemoRole = DemoRole == UserRole.Admin ? UserRole.Student : UserRole.Admin;
        await _store.SetAsync(DemoRoleKey, DemoRole.ToWireValue());
        await LoadProgressForActiveUserAsync();
        LastStatusMessage = $"Режим переключён: {ActiveDisplayName}. У каждой роли свой отдельный прогресс!";
        NotifyStateChanged();
    }

    // ------------------------------------------------------------------------
    // ОБУЧЕНИЕ И СОХРАНЕНИЕ ПРОГРЕССА (SRS)
    // ------------------------------------------------------------------------

    public StudyDeckStats GetStats() => _srs.ComputeStats(VisibleCards, ProgressByCardId, DateTimeOffset.UtcNow);

    public List<VocabCard> BuildStudyQueue(
        int maxNew = 20,
        bool cramMode = false,
        string? categoryFilter = null,
        string? cefrFilter = null,
        bool? personalOnly = null)
    {
        return _srs.BuildStudyQueue(
            VisibleCards,
            ProgressByCardId,
            DateTimeOffset.UtcNow,
            maxNewCards: maxNew,
            cramMode: cramMode,
            categoryFilter: categoryFilter,
            cefrFilter: cefrFilter,
            personalOnly: personalOnly);
    }

    public void RequeueMissedCard(List<VocabCard> queue, VocabCard card, Dictionary<string, int> retryCounts)
    {
        _srs.RequeueForCurrentSession(queue, card, retryCounts);
    }

    /// <summary>Фиксирует ответ («Знаю» или «Повторить»), сразу сохраняет офлайн и при наличии сети шлёт в Supabase.</summary>
    public async Task<UserCardProgress> RecordReviewAsync(VocabCard card, ReviewOutcome outcome)
    {
        ProgressByCardId.TryGetValue(card.Id, out var current);
        var updated = _srs.ApplyReview(current, ActiveUserId, card.Id, outcome, DateTimeOffset.UtcNow);
        ProgressByCardId[card.Id] = updated;

        await SaveProgressForActiveUserAsync();

        if (IsCloudMode && Session is not null && Session.IsAuthenticated)
        {
            IsOnline = await _store.IsOnlineAsync();
            bool pushed = false;

            if (IsOnline && await EnsureFreshTokenAsync())
            {
                var res = await _supabase.UpsertProgressAsync(CloudConfig, Session.AccessToken, new[] { updated });
                pushed = res.Success;
            }

            if (!pushed)
            {
                // Нет сети (автобус!) — кладём в очередь Outbox, чтобы доотправить позже
                PendingOutbox.Add(new PendingSyncMutation
                {
                    MutationType = "upsert_progress",
                    EntityKey = card.Id,
                    PayloadJson = JsonSerializer.Serialize(updated),
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });
                PendingOutbox = SyncReconciler.CompactOutbox(PendingOutbox);
                await _store.SetAsync(OutboxKey, PendingOutbox);
            }
        }

        NotifyStateChanged();
        return updated;
    }

    // ------------------------------------------------------------------------
    // ДОБАВЛЕНИЕ, ИМПОРТ И УДАЛЕНИЕ КАРТОЧЕК
    // ------------------------------------------------------------------------

    public async Task<(bool Ok, string Message)> AddCardsAsync(IEnumerable<VocabCard> cardsToAdd, bool asPersonal)
    {
        var list = cardsToAdd.Select(c =>
        {
            var copy = c.Clone();
            if (string.IsNullOrWhiteSpace(copy.Id)) copy.Id = Guid.NewGuid().ToString();
            copy.IsPersonal = asPersonal;
            copy.CreatedBy = ActiveUserId;
            copy.GroupId = Group?.Id;
            copy.CreatedAtUtc = DateTimeOffset.UtcNow;
            copy.UpdatedAtUtc = DateTimeOffset.UtcNow;
            return copy;
        }).ToList();

        if (list.Count == 0)
        {
            return (false, "Нет карточек для добавления.");
        }

        if (!asPersonal && !IsAdmin)
        {
            return (false, "Только Админ может добавлять слова напрямую в общую колоду. Используй «Предложить слово» или «Личное слово».");
        }

        if (IsCloudMode)
        {
            if (Session is null || !Session.IsAuthenticated || Group is null)
            {
                return (false, "Сначала войди в аккаунт и вступи в группу на вкладке «Группа и вход».");
            }

            if (!await EnsureFreshTokenAsync())
            {
                return (false, "Сессия истекла — войди заново.");
            }

            var res = await _supabase.InsertCardsAsync(CloudConfig, Session.AccessToken, list);
            if (!res.Success)
            {
                return (false, res.ErrorMessage);
            }

            AllCards.AddRange(res.Data!);
            await SaveCachedCardsAsync();
            NotifyStateChanged();
            return (true, $"Сохранено в облако группы: {res.Data!.Count} шт.");
        }

        AllCards.AddRange(list);
        await _store.SetAsync(DemoCardsKey, AllCards);
        NotifyStateChanged();
        return (true, $"Добавлено в словарь: {list.Count} шт.");
    }

    public async Task<(bool Ok, string Message)> DeleteCardAsync(VocabCard card)
    {
        bool canDelete = card.IsPersonal
            ? string.Equals(card.CreatedBy, ActiveUserId, StringComparison.OrdinalIgnoreCase)
            : IsAdmin;

        if (!canDelete)
        {
            return (false, "Ученик не может удалять слова из общей колоды группы.");
        }

        if (IsCloudMode && Session is not null && Session.IsAuthenticated)
        {
            if (!await EnsureFreshTokenAsync()) return (false, "Сессия истекла.");
            var res = await _supabase.DeleteCardAsync(CloudConfig, Session.AccessToken, card.Id);
            if (!res.Success) return (false, res.ErrorMessage);
        }

        AllCards.RemoveAll(c => c.Id == card.Id);
        if (IsCloudMode)
        {
            await SaveCachedCardsAsync();
        }
        else
        {
            await _store.SetAsync(DemoCardsKey, AllCards);
        }

        NotifyStateChanged();
        return (true, "Карточка удалена.");
    }

    // ------------------------------------------------------------------------
    // ПРЕДЛОЖЕНИЯ СЛОВ ОТ ОДНОГРУППНИКОВ И МОДЕРАЦИЯ АДМИНОМ
    // ------------------------------------------------------------------------

    public async Task<(bool Ok, string Message)> SuggestWordAsync(WordSuggestion suggestion)
    {
        suggestion.Id = Guid.NewGuid().ToString();
        suggestion.GroupId = Group?.Id;
        suggestion.SuggestedBy = ActiveUserId;
        suggestion.SuggestedByName = ActiveDisplayName;
        suggestion.Status = SuggestionStatus.Pending;
        suggestion.CreatedAtUtc = DateTimeOffset.UtcNow;

        if (IsCloudMode)
        {
            if (Session is null || !Session.IsAuthenticated || Group is null)
            {
                return (false, "Сначала войди в группу на вкладке «Группа и вход».");
            }

            if (!await EnsureFreshTokenAsync()) return (false, "Сессия истекла.");
            var res = await _supabase.CreateSuggestionAsync(CloudConfig, Session.AccessToken, suggestion);
            if (!res.Success) return (false, res.ErrorMessage);
            Suggestions.Insert(0, res.Data!);
            NotifyStateChanged();
            return (true, "Слово отправлено Админу на одобрение!");
        }

        Suggestions.Insert(0, suggestion);
        await _store.SetAsync(DemoSuggestionsKey, Suggestions);
        NotifyStateChanged();
        return (true, "Слово отправлено Админу! Переключи роль вверху на «Админ», чтобы одобрить его.");
    }

    public async Task<(bool Ok, string Message)> ApproveSuggestionAsync(WordSuggestion suggestion)
    {
        if (!IsAdmin) return (false, "Одобрять слова может только Админ.");

        if (IsCloudMode)
        {
            if (Session is null || !await EnsureFreshTokenAsync()) return (false, "Требуется вход.");
            var res = await _supabase.ApproveSuggestionAsync(CloudConfig, Session.AccessToken, suggestion);
            if (!res.Success) return (false, res.ErrorMessage);
            AllCards.Add(res.Data!);
            suggestion.Status = SuggestionStatus.Approved;
            suggestion.ApprovedCardId = res.Data!.Id;
            await SaveCachedCardsAsync();
            NotifyStateChanged();
            return (true, $"Слово «{res.Data!.FullDisplayWord}» добавлено в общую колоду всей группы!");
        }

        var createdCard = suggestion.ToSharedCard(null, ActiveUserId);
        AllCards.Add(createdCard);
        suggestion.Status = SuggestionStatus.Approved;
        suggestion.ApprovedCardId = createdCard.Id;
        suggestion.ReviewedAtUtc = DateTimeOffset.UtcNow;

        await _store.SetAsync(DemoCardsKey, AllCards);
        await _store.SetAsync(DemoSuggestionsKey, Suggestions);
        NotifyStateChanged();
        return (true, $"Слово «{createdCard.FullDisplayWord}» одобрено и добавлено в общую колоду!");
    }

    public async Task<(bool Ok, string Message)> RejectSuggestionAsync(WordSuggestion suggestion, string reason = "Дубликат или опечатка")
    {
        if (!IsAdmin) return (false, "Отклонять слова может только Админ.");

        if (IsCloudMode)
        {
            if (Session is null || !await EnsureFreshTokenAsync()) return (false, "Требуется вход.");
            var res = await _supabase.RejectSuggestionAsync(CloudConfig, Session.AccessToken, suggestion.Id, reason);
            if (!res.Success) return (false, res.ErrorMessage);
        }

        suggestion.Status = SuggestionStatus.Rejected;
        suggestion.AdminComment = reason;
        suggestion.ReviewedAtUtc = DateTimeOffset.UtcNow;

        if (!IsCloudMode)
        {
            await _store.SetAsync(DemoSuggestionsKey, Suggestions);
        }

        NotifyStateChanged();
        return (true, "Предложение отклонено.");
    }

    // ------------------------------------------------------------------------
    // НАСТРОЙКА ОБЛАКА SUPABASE, ВХОД, ГРУППЫ И СИНХРОНИЗАЦИЯ
    // ------------------------------------------------------------------------

    public async Task<(bool Ok, string Message)> SaveCloudConfigAsync(string url, string publishableKey)
    {
        var cfg = new CloudConfig { Url = url.Trim(), PublishableKey = publishableKey.Trim() };
        if (!cfg.IsConfigured)
        {
            return (false, "Укажи корректный Supabase Project URL (начинается с https://) и Publishable / anon ключ.");
        }

        CloudConfig = cfg;
        await _store.SetAsync(CloudConfigKey, cfg);
        Session = await _store.GetAsync<AuthSession>(SessionKey);
        NotifyStateChanged();
        return (true, "Облако Supabase подключено! Теперь войди или зарегистрируйся ниже.");
    }

    public async Task SwitchToDemoModeAsync()
    {
        CloudConfig = new CloudConfig();
        Session = null;
        Profile = null;
        Group = null;
        await _store.RemoveAsync(CloudConfigKey);
        await _store.RemoveAsync(SessionKey);
        await LoadDemoDataAsync();
        NotifyStateChanged();
    }

    public async Task<ApiResult<AuthSession>> SignUpAsync(string email, string password, string displayName)
    {
        var res = await _supabase.SignUpAsync(CloudConfig, email, password, displayName);
        if (res.Success && res.Data is not null)
        {
            Session = res.Data;
            await _store.SetAsync(SessionKey, Session);
            await SyncWithCloudAsync();
        }
        NotifyStateChanged();
        return res;
    }

    public async Task<ApiResult<AuthSession>> SignInAsync(string email, string password)
    {
        var res = await _supabase.SignInAsync(CloudConfig, email, password);
        if (res.Success && res.Data is not null)
        {
            Session = res.Data;
            await _store.SetAsync(SessionKey, Session);
            await SyncWithCloudAsync();
        }
        NotifyStateChanged();
        return res;
    }

    public async Task SignOutAsync()
    {
        if (IsCloudMode && Session is not null)
        {
            await _supabase.SignOutAsync(CloudConfig, Session.AccessToken);
        }

        Session = null;
        Profile = null;
        Group = null;
        await _store.RemoveAsync(SessionKey);
        NotifyStateChanged();
    }

    public async Task<(bool Ok, string Message)> CreateCourseGroupAsync(string groupName)
    {
        if (Session is null || !await EnsureFreshTokenAsync()) return (false, "Сначала войди в аккаунт.");
        var res = await _supabase.CreateGroupAsync(CloudConfig, Session.AccessToken, groupName, Session.DisplayName);
        if (!res.Success) return (false, res.ErrorMessage);

        Group = res.Data;
        await SyncWithCloudAsync();
        return (true, $"Группа «{Group!.Name}» создана! Код для друзей: {Group.InviteCode}");
    }

    public async Task<(bool Ok, string Message)> JoinCourseGroupAsync(string inviteCode)
    {
        if (Session is null || !await EnsureFreshTokenAsync()) return (false, "Сначала войди в аккаунт.");
        var res = await _supabase.JoinGroupByInviteAsync(CloudConfig, Session.AccessToken, inviteCode, Session.DisplayName);
        if (!res.Success) return (false, res.ErrorMessage);

        await SyncWithCloudAsync();
        return (true, $"Ты успешно вступил в группу «{res.Data.GroupName}»!");
    }

    public async Task<(bool Ok, string Message)> RegenerateInviteCodeAsync()
    {
        if (Session is null || !await EnsureFreshTokenAsync()) return (false, "Требуется вход.");
        var res = await _supabase.RegenerateInviteCodeAsync(CloudConfig, Session.AccessToken);
        if (!res.Success) return (false, res.ErrorMessage);

        if (Group is not null) Group.InviteCode = res.Data!;
        NotifyStateChanged();
        return (true, $"Новый код группы: {res.Data}");
    }

    /// <summary>1-клик перенос всех локальных слов (включая 366 базовых или твой импорт) в облачную группу.</summary>
    public async Task<(bool Ok, string Message)> UploadLocalDemoCardsToCloudAsync()
    {
        if (!IsCloudMode || Session is null || Group is null || !IsAdmin)
        {
            return (false, "Нужно быть Админом в облачной группе Supabase.");
        }

        var demoCards = await _store.GetAsync<List<VocabCard>>(DemoCardsKey) ?? await FetchSeedCardsAsync();
        var existingKeys = new HashSet<string>(AllCards.Select(c => c.DuplicateKey), StringComparer.OrdinalIgnoreCase);

        var toUpload = demoCards
            .Where(c => !c.IsPersonal && existingKeys.Add(c.DuplicateKey))
            .Select(c =>
            {
                var copy = c.Clone();
                copy.Id = Guid.NewGuid().ToString();
                copy.GroupId = Group.Id;
                copy.CreatedBy = Session.UserId;
                copy.IsPersonal = false;
                return copy;
            })
            .ToList();

        if (toUpload.Count == 0)
        {
            return (true, "Все локальные слова уже есть в облачной колоде!");
        }

        return await AddCardsAsync(toUpload, asPersonal: false);
    }

    /// <summary>Полная синхронизация с облаком Supabase: доотправка Outbox + загрузка свежих карточек и прогресса.</summary>
    public async Task<(bool Ok, string Message)> SyncWithCloudAsync()
    {
        if (!IsCloudMode || Session is null || !Session.IsAuthenticated)
        {
            return (false, "Облако не подключено или ты не вошёл в аккаунт.");
        }

        IsOnline = await _store.IsOnlineAsync();
        if (!IsOnline)
        {
            NotifyStateChanged();
            return (false, "Нет интернета (режим автобуса) — работаем с локальной копией.");
        }

        if (!await EnsureFreshTokenAsync())
        {
            return (false, "Сессия истекла — войди снова.");
        }

        // 1. Загружаем профиль и группу
        var profRes = await _supabase.GetProfileAsync(CloudConfig, Session.AccessToken, Session.UserId);
        if (profRes.Success)
        {
            Profile = profRes.Data;
        }

        if (Profile?.GroupId is not null)
        {
            var grpRes = await _supabase.GetGroupAsync(CloudConfig, Session.AccessToken, Profile.GroupId);
            if (grpRes.Success) Group = grpRes.Data;
        }
        else
        {
            Group = null;
        }

        // 2. Отправляем накопившийся офлайн-прогресс (Outbox)
        if (PendingOutbox.Count > 0)
        {
            var progressUpdates = PendingOutbox
                .Where(m => m.MutationType == "upsert_progress")
                .Select(m => JsonSerializer.Deserialize<UserCardProgress>(m.PayloadJson))
                .Where(p => p is not null)
                .Cast<UserCardProgress>()
                .ToList();

            if (progressUpdates.Count > 0)
            {
                var pushRes = await _supabase.UpsertProgressAsync(CloudConfig, Session.AccessToken, progressUpdates);
                if (pushRes.Success)
                {
                    PendingOutbox.Clear();
                    await _store.SetAsync(OutboxKey, PendingOutbox);
                }
            }
        }

        // 3. Подтягиваем карточки, прогресс и предложения группы
        if (Group is not null)
        {
            var cardsRes = await _supabase.GetAllCardsAsync(CloudConfig, Session.AccessToken);
            if (cardsRes.Success && cardsRes.Data is not null)
            {
                AllCards = cardsRes.Data;
                await SaveCachedCardsAsync();
            }

            var progRes = await _supabase.GetUserProgressAsync(CloudConfig, Session.AccessToken, Session.UserId);
            if (progRes.Success && progRes.Data is not null)
            {
                await LoadProgressForActiveUserAsync();
                ProgressByCardId = SyncReconciler.MergeProgress(ProgressByCardId, progRes.Data);
                await SaveProgressForActiveUserAsync();
            }

            var sugRes = await _supabase.GetSuggestionsAsync(CloudConfig, Session.AccessToken);
            if (sugRes.Success && sugRes.Data is not null)
            {
                Suggestions = sugRes.Data;
            }
        }

        LastStatusMessage = "Синхронизация с облаком выполнена!";
        NotifyStateChanged();
        return (true, LastStatusMessage);
    }

    public async Task<ApiResult<AiExtractResponse>> ExtractWithGeminiAsync(
        string mode, string? imageBase64, string? mimeType, string? text, string? categoryHint)
    {
        if (!IsCloudMode || Session is null || !Session.IsAuthenticated)
        {
            return ApiResult<AiExtractResponse>.Fail(
                "Для безопасного распознавания фото через Gemini API нужно подключить бесплатный Supabase (см. «Инструкция 1-2-3»). Для текста можно воспользоваться мгновенным локальным разбором!");
        }

        if (!await EnsureFreshTokenAsync())
        {
            return ApiResult<AiExtractResponse>.Fail("Сессия истекла — войди снова.");
        }

        return await _supabase.ExtractCardsWithGeminiAsync(
            CloudConfig, Session.AccessToken, mode, imageBase64, mimeType, text, categoryHint);
    }

    // ------------------------------------------------------------------------
    // ЭКСПОРТ РЕЗЕРВНОЙ КОПИИ (JSON / CSV)
    // ------------------------------------------------------------------------

    public async Task ExportVisibleCardsAsJsonAsync()
    {
        var json = JsonSerializer.Serialize(VisibleCards, new JsonSerializerOptions { WriteIndented = true });
        await _store.DownloadFileAsync("deutschcards-backup.json", json, "application/json;charset=utf-8");
    }

    public async Task ExportVisibleCardsAsCsvAsync()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Артикль;Слово;Мн.число / Формы;Перевод;Пример (DE);Пример (RU);Уровень;Тема");
        foreach (var c in VisibleCards)
        {
            var forms = string.IsNullOrWhiteSpace(c.PluralForm) ? c.VerbForms : c.PluralForm;
            sb.AppendLine($"{Esc(c.DisplayArticlePrefix)};{Esc(c.Word)};{Esc(forms)};{Esc(c.TranslationRu)};{Esc(c.ExampleDe)};{Esc(c.ExampleRu)};{Esc(c.CefrLevel)};{Esc(c.Category)}");
        }
        await _store.DownloadFileAsync("deutschcards-words.csv", sb.ToString(), "text/csv;charset=utf-8");

        static string Esc(string v) => $"\"{(v ?? string.Empty).Replace("\"", "\"\"")}\"";
    }

    // ------------------------------------------------------------------------
    // Внутренние хелперы загрузки/сохранения
    // ------------------------------------------------------------------------

    private async Task LoadDemoDataAsync()
    {
        var saved = await _store.GetAsync<List<VocabCard>>(DemoCardsKey);
        var seed = await FetchSeedCardsAsync();

        if (saved is not null && saved.Count > 0)
        {
            // Если пользователь открывал старую версию до добавления 5 языков —
            // бережно подливаем переводы (uk/tr/ar/en) из свежего seed-words.json без потери прогресса!
            var seedByKey = seed.ToDictionary(c => c.DuplicateKey, StringComparer.OrdinalIgnoreCase);
            bool enriched = false;
            foreach (var card in saved)
            {
                if (card.Translations.Count <= 1 && seedByKey.TryGetValue(card.DuplicateKey, out var fresh) && fresh.Translations.Count > 0)
                {
                    card.Translations = new Dictionary<string, string>(fresh.Translations, StringComparer.OrdinalIgnoreCase);
                    enriched = true;
                }
            }

            AllCards = saved;
            if (enriched)
            {
                await _store.SetAsync(DemoCardsKey, AllCards);
            }
        }
        else
        {
            AllCards = seed;
            await _store.SetAsync(DemoCardsKey, AllCards);
        }

        Suggestions = await _store.GetAsync<List<WordSuggestion>>(DemoSuggestionsKey) ?? new();
        await LoadProgressForActiveUserAsync();
    }

    private async Task<List<VocabCard>> FetchSeedCardsAsync()
    {
        try
        {
            var seed = await _localAssetsHttp.GetFromJsonAsync<List<VocabCard>>("data/seed-words.json");
            return seed ?? new List<VocabCard>();
        }
        catch
        {
            return new List<VocabCard>();
        }
    }

    private string ProgressStorageKey => $"deutschcards:progress:{ActiveUserId}";
    private string CloudCardsCacheKey => $"deutschcards:cloud_cards:{Group?.Id ?? "default"}";

    private async Task LoadProgressForActiveUserAsync()
    {
        var saved = await _store.GetAsync<Dictionary<string, UserCardProgress>>(ProgressStorageKey);
        ProgressByCardId = saved is not null
            ? new Dictionary<string, UserCardProgress>(saved, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, UserCardProgress>(StringComparer.OrdinalIgnoreCase);
    }

    private async Task SaveProgressForActiveUserAsync()
    {
        await _store.SetAsync(ProgressStorageKey, ProgressByCardId);
    }

    private async Task LoadCachedCardsAndProgressAsync()
    {
        AllCards = await _store.GetAsync<List<VocabCard>>(CloudCardsCacheKey) ?? new List<VocabCard>();
        await LoadProgressForActiveUserAsync();
    }

    private async Task SaveCachedCardsAsync()
    {
        await _store.SetAsync(CloudCardsCacheKey, AllCards);
    }

    private async Task<bool> EnsureFreshTokenAsync()
    {
        if (Session is null || !Session.IsAuthenticated) return false;
        if (!Session.NeedsRefresh(DateTimeOffset.UtcNow)) return true;

        var refreshed = await _supabase.RefreshSessionAsync(CloudConfig, Session);
        if (!refreshed.Success || refreshed.Data is null) return false;

        Session = refreshed.Data;
        await _store.SetAsync(SessionKey, Session);
        return true;
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();
}
