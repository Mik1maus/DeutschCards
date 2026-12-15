// ============================================================================
// ФАЙЛ: SupabaseApiClient.cs
// ЗАЧЕМ НУЖЕН: Чистый C# HTTP-клиент для бесплатного облака Supabase.
// Без тяжёлых сторонних библиотек — работает напрямую через стандартный HttpClient!
//
// Что умеет:
//   - Регистрация, вход, автообновление токена (потокобезопасно через SemaphoreSlim);
//   - Поддержка обоих видов публичных ключей Supabase (новый sb_publishable_... и старый eyJ...);
//   - Загрузка словаря с пагинацией по 1000 строк (чтобы влезли хоть 5000 слов);
//   - Создание группы, вход по коду DE-XXXX-XXXX, одобрение предложенных слов;
//   - Вызов защищённой серверной функции /functions/v1/gemini-extract (ключ Gemini скрыт на сервере!).
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeutschCards.Core.Models;

namespace DeutschCards.Web.Services;

public sealed class ApiResult<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public bool EmailConfirmationRequired { get; init; }

    public static ApiResult<T> Ok(T data) => new() { Success = true, Data = data };
    public static ApiResult<T> Fail(string error, bool emailConfirm = false) => new()
    {
        Success = false,
        ErrorMessage = error,
        EmailConfirmationRequired = emailConfirm
    };
}

public sealed class SupabaseApiClient
{
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public SupabaseApiClient(HttpClient http)
    {
        _http = http;
    }

    // ------------------------------------------------------------------------
    // 1. АВТОРИЗАЦИЯ (Регистрация / Вход / Обновление токена / Выход)
    // ------------------------------------------------------------------------

    public async Task<ApiResult<AuthSession>> SignUpAsync(CloudConfig config, string email, string password, string displayName)
    {
        var body = new
        {
            email = email.Trim(),
            password,
            data = new { display_name = string.IsNullOrWhiteSpace(displayName) ? email.Split('@')[0] : displayName.Trim() }
        };

        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/auth/v1/signup", config, accessToken: null, body);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();

        if (!res.IsSuccessStatusCode)
        {
            return ApiResult<AuthSession>.Fail(ExtractError(text, res.StatusCode));
        }

        var session = ParseAuthSession(text, displayName);
        if (session is null || !session.IsAuthenticated)
        {
            // В Supabase по умолчанию может быть включено подтверждение почты
            return ApiResult<AuthSession>.Fail(
                "Аккаунт создан! Проверь почту для подтверждения (или отключи «Confirm email» в Supabase -> Authentication -> Providers -> Email).",
                emailConfirm: true);
        }

        return ApiResult<AuthSession>.Ok(session);
    }

    public async Task<ApiResult<AuthSession>> SignInAsync(CloudConfig config, string email, string password)
    {
        var body = new { email = email.Trim(), password };
        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/auth/v1/token?grant_type=password", config, accessToken: null, body);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();

        if (!res.IsSuccessStatusCode)
        {
            return ApiResult<AuthSession>.Fail(ExtractError(text, res.StatusCode));
        }

        var session = ParseAuthSession(text, fallbackName: null);
        return session is not null && session.IsAuthenticated
            ? ApiResult<AuthSession>.Ok(session)
            : ApiResult<AuthSession>.Fail("Не удалось прочитать сессию входа.");
    }

    public async Task<ApiResult<AuthSession>> RefreshSessionAsync(CloudConfig config, AuthSession current)
    {
        await _refreshLock.WaitAsync();
        try
        {
            if (!current.NeedsRefresh(DateTimeOffset.UtcNow))
            {
                return ApiResult<AuthSession>.Ok(current);
            }

            var body = new { refresh_token = current.RefreshToken };
            using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/auth/v1/token?grant_type=refresh_token", config, accessToken: null, body);
            using var res = await _http.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();

            if (!res.IsSuccessStatusCode)
            {
                return ApiResult<AuthSession>.Fail(ExtractError(text, res.StatusCode));
            }

            var updated = ParseAuthSession(text, current.DisplayName);
            return updated is not null
                ? ApiResult<AuthSession>.Ok(updated)
                : ApiResult<AuthSession>.Fail("Сессия устарела — войди снова.");
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task SignOutAsync(CloudConfig config, string accessToken)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/auth/v1/logout?scope=local", config, accessToken);
            await _http.SendAsync(req);
        }
        catch
        {
            // Локальный выход сработает даже без сети
        }
    }

    // ------------------------------------------------------------------------
    // 2. ПРОФИЛЬ И ГРУППА (RPC-функции из supabase/schema.sql)
    // ------------------------------------------------------------------------

    public async Task<ApiResult<UserProfile?>> GetProfileAsync(CloudConfig config, string accessToken, string userId)
    {
        var url = $"{config.NormalizedUrl}/rest/v1/profiles?id=eq.{Uri.EscapeDataString(userId)}&select=*";
        using var req = CreateRequest(HttpMethod.Get, url, config, accessToken);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<UserProfile?>.Fail(ExtractError(text, res.StatusCode));

        var list = JsonSerializer.Deserialize<List<UserProfile>>(text, JsonOptions);
        return ApiResult<UserProfile?>.Ok(list?.FirstOrDefault());
    }

    public async Task<ApiResult<CourseGroup?>> GetGroupAsync(CloudConfig config, string accessToken, string groupId)
    {
        var url = $"{config.NormalizedUrl}/rest/v1/groups?id=eq.{Uri.EscapeDataString(groupId)}&select=*";
        using var req = CreateRequest(HttpMethod.Get, url, config, accessToken);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<CourseGroup?>.Fail(ExtractError(text, res.StatusCode));

        var list = JsonSerializer.Deserialize<List<CourseGroup>>(text, JsonOptions);
        return ApiResult<CourseGroup?>.Ok(list?.FirstOrDefault());
    }

    public async Task<ApiResult<CourseGroup>> CreateGroupAsync(CloudConfig config, string accessToken, string groupName, string displayName)
    {
        var body = new { p_group_name = groupName.Trim(), p_display_name = displayName.Trim() };
        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/rest/v1/rpc/create_course_group", config, accessToken, body);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<CourseGroup>.Fail(ExtractError(text, res.StatusCode));

        var node = JsonNode.Parse(text);
        return ApiResult<CourseGroup>.Ok(new CourseGroup
        {
            Id = node?["group_id"]?.GetValue<string>() ?? string.Empty,
            Name = node?["group_name"]?.GetValue<string>() ?? groupName,
            InviteCode = node?["invite_code"]?.GetValue<string>() ?? string.Empty
        });
    }

    public async Task<ApiResult<(string GroupId, string GroupName, UserRole Role)>> JoinGroupByInviteAsync(
        CloudConfig config, string accessToken, string inviteCode, string displayName)
    {
        var body = new { p_invite_code = inviteCode.Trim().ToUpperInvariant(), p_display_name = displayName.Trim() };
        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/rest/v1/rpc/join_group_by_invite", config, accessToken, body);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<(string, string, UserRole)>.Fail(ExtractError(text, res.StatusCode));

        var node = JsonNode.Parse(text);
        var gid = node?["group_id"]?.GetValue<string>() ?? string.Empty;
        var gname = node?["group_name"]?.GetValue<string>() ?? "Группа";
        var roleStr = node?["role"]?.GetValue<string>() ?? "student";
        var role = string.Equals(roleStr, "admin", StringComparison.OrdinalIgnoreCase) ? UserRole.Admin : UserRole.Student;
        return ApiResult<(string, string, UserRole)>.Ok((gid, gname, role));
    }

    public async Task<ApiResult<string>> RegenerateInviteCodeAsync(CloudConfig config, string accessToken)
    {
        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/rest/v1/rpc/regenerate_group_invite_code", config, accessToken, new { });
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<string>.Fail(ExtractError(text, res.StatusCode));

        var node = JsonNode.Parse(text);
        return ApiResult<string>.Ok(node?["invite_code"]?.GetValue<string>() ?? string.Empty);
    }

    // ------------------------------------------------------------------------
    // 3. КАРТОЧКИ, ПРОГРЕСС И ПРЕДЛОЖЕНИЯ СЛОВ
    // ------------------------------------------------------------------------

    /// <summary>Загружает ВСЕ карточки группы и личные карточки ученика с пагинацией по 1000 строк.</summary>
    public async Task<ApiResult<List<VocabCard>>> GetAllCardsAsync(CloudConfig config, string accessToken)
    {
        var all = new List<VocabCard>();
        const int pageSize = 1000;
        int offset = 0;

        while (true)
        {
            var url = $"{config.NormalizedUrl}/rest/v1/cards?select=*&order=created_at.asc&limit={pageSize}&offset={offset}";
            using var req = CreateRequest(HttpMethod.Get, url, config, accessToken);
            using var res = await _http.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) return ApiResult<List<VocabCard>>.Fail(ExtractError(text, res.StatusCode));

            var chunk = JsonSerializer.Deserialize<List<VocabCard>>(text, JsonOptions) ?? new List<VocabCard>();
            all.AddRange(chunk);
            if (chunk.Count < pageSize) break;
            offset += pageSize;
        }

        return ApiResult<List<VocabCard>>.Ok(all);
    }

    public async Task<ApiResult<List<VocabCard>>> InsertCardsAsync(CloudConfig config, string accessToken, IReadOnlyList<VocabCard> cards)
    {
        if (cards.Count == 0) return ApiResult<List<VocabCard>>.Ok(new List<VocabCard>());

        // Отправляем батчами по 100 штук, чтобы уверенно импортировать 300+ слов за секунду
        var created = new List<VocabCard>();
        foreach (var batch in cards.Chunk(100))
        {
            using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/rest/v1/cards", config, accessToken, batch);
            req.Headers.Add("Prefer", "return=representation");
            using var res = await _http.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) return ApiResult<List<VocabCard>>.Fail(ExtractError(text, res.StatusCode));

            var inserted = JsonSerializer.Deserialize<List<VocabCard>>(text, JsonOptions);
            if (inserted is not null) created.AddRange(inserted);
        }

        return ApiResult<List<VocabCard>>.Ok(created);
    }

    public async Task<ApiResult<bool>> DeleteCardAsync(CloudConfig config, string accessToken, string cardId)
    {
        var url = $"{config.NormalizedUrl}/rest/v1/cards?id=eq.{Uri.EscapeDataString(cardId)}";
        using var req = CreateRequest(HttpMethod.Delete, url, config, accessToken);
        req.Headers.Add("Prefer", "return=representation");
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<bool>.Fail(ExtractError(text, res.StatusCode));

        var deleted = JsonSerializer.Deserialize<List<VocabCard>>(text, JsonOptions);
        if (deleted is null || deleted.Count == 0)
        {
            return ApiResult<bool>.Fail("Недостаточно прав для удаления этой карточки.");
        }

        return ApiResult<bool>.Ok(true);
    }

    public async Task<ApiResult<List<UserCardProgress>>> GetUserProgressAsync(CloudConfig config, string accessToken, string userId)
    {
        var url = $"{config.NormalizedUrl}/rest/v1/study_progress?user_id=eq.{Uri.EscapeDataString(userId)}&select=*";
        using var req = CreateRequest(HttpMethod.Get, url, config, accessToken);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<List<UserCardProgress>>.Fail(ExtractError(text, res.StatusCode));

        var items = JsonSerializer.Deserialize<List<UserCardProgress>>(text, JsonOptions) ?? new List<UserCardProgress>();
        return ApiResult<List<UserCardProgress>>.Ok(items);
    }

    public async Task<ApiResult<bool>> UpsertProgressAsync(CloudConfig config, string accessToken, IReadOnlyList<UserCardProgress> items)
    {
        if (items.Count == 0) return ApiResult<bool>.Ok(true);

        var url = $"{config.NormalizedUrl}/rest/v1/study_progress?on_conflict=user_id,card_id";
        using var req = CreateRequest(HttpMethod.Post, url, config, accessToken, items);
        req.Headers.Add("Prefer", "return=representation,resolution=merge-duplicates");
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return res.IsSuccessStatusCode
            ? ApiResult<bool>.Ok(true)
            : ApiResult<bool>.Fail(ExtractError(text, res.StatusCode));
    }

    public async Task<ApiResult<List<WordSuggestion>>> GetSuggestionsAsync(CloudConfig config, string accessToken)
    {
        var url = $"{config.NormalizedUrl}/rest/v1/word_suggestions?select=*&order=created_at.desc";
        using var req = CreateRequest(HttpMethod.Get, url, config, accessToken);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<List<WordSuggestion>>.Fail(ExtractError(text, res.StatusCode));

        var list = JsonSerializer.Deserialize<List<WordSuggestion>>(text, JsonOptions) ?? new List<WordSuggestion>();
        return ApiResult<List<WordSuggestion>>.Ok(list);
    }

    public async Task<ApiResult<WordSuggestion>> CreateSuggestionAsync(CloudConfig config, string accessToken, WordSuggestion suggestion)
    {
        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/rest/v1/word_suggestions", config, accessToken, suggestion);
        req.Headers.Add("Prefer", "return=representation");
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<WordSuggestion>.Fail(ExtractError(text, res.StatusCode));

        var created = JsonSerializer.Deserialize<List<WordSuggestion>>(text, JsonOptions)?.FirstOrDefault();
        return created is not null
            ? ApiResult<WordSuggestion>.Ok(created)
            : ApiResult<WordSuggestion>.Fail("Не удалось создать предложение.");
    }

    public async Task<ApiResult<VocabCard>> ApproveSuggestionAsync(CloudConfig config, string accessToken, WordSuggestion suggestion)
    {
        var body = new
        {
            p_suggestion_id = suggestion.Id,
            p_part_of_speech = suggestion.PartOfSpeech.ToWireValue(),
            p_article = suggestion.Article.ToWireValue(),
            p_word = suggestion.Word,
            p_plural_form = suggestion.PluralForm,
            p_verb_forms = suggestion.VerbForms,
            p_translation_ru = suggestion.TranslationRu,
            p_example_de = suggestion.ExampleDe,
            p_example_ru = suggestion.ExampleRu,
            p_cefr_level = suggestion.CefrLevel,
            p_category = suggestion.Category
        };

        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/rest/v1/rpc/approve_word_suggestion", config, accessToken, body);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<VocabCard>.Fail(ExtractError(text, res.StatusCode));

        var card = JsonSerializer.Deserialize<VocabCard>(text, JsonOptions);
        return card is not null
            ? ApiResult<VocabCard>.Ok(card)
            : ApiResult<VocabCard>.Fail("Ошибка одобрения слова.");
    }

    public async Task<ApiResult<bool>> RejectSuggestionAsync(CloudConfig config, string accessToken, string suggestionId, string comment)
    {
        var url = $"{config.NormalizedUrl}/rest/v1/word_suggestions?id=eq.{Uri.EscapeDataString(suggestionId)}";
        var body = new { status = "rejected", admin_comment = comment, reviewed_at = DateTimeOffset.UtcNow };
        using var req = CreateRequest(HttpMethod.Patch, url, config, accessToken, body);
        req.Headers.Add("Prefer", "return=representation");
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return res.IsSuccessStatusCode
            ? ApiResult<bool>.Ok(true)
            : ApiResult<bool>.Fail(ExtractError(text, res.StatusCode));
    }

    // ------------------------------------------------------------------------
    // 4. ЗАЩИЩЁННОЕ ИИ-РАСПОЗНАВАНИЕ (Supabase Edge Function -> Gemini API)
    // ------------------------------------------------------------------------

    public async Task<ApiResult<AiExtractResponse>> ExtractCardsWithGeminiAsync(
        CloudConfig config,
        string accessToken,
        string mode,
        string? imageBase64,
        string? mimeType,
        string? textInput,
        string? categoryHint)
    {
        var body = new
        {
            mode,
            imageBase64,
            mimeType,
            text = textInput,
            categoryHint
        };

        using var req = CreateRequest(HttpMethod.Post, $"{config.NormalizedUrl}/functions/v1/gemini-extract", config, accessToken, body);
        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return ApiResult<AiExtractResponse>.Fail(ExtractError(text, res.StatusCode));

        var parsed = JsonSerializer.Deserialize<AiExtractResponse>(text, JsonOptions);
        return parsed is not null
            ? ApiResult<AiExtractResponse>.Ok(parsed)
            : ApiResult<AiExtractResponse>.Fail("Не удалось разобрать ответ от Gemini.");
    }

    // ------------------------------------------------------------------------
    // Вспомогательные методы
    // ------------------------------------------------------------------------

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string url,
        CloudConfig config,
        string? accessToken,
        object? jsonBody = null)
    {
        var req = new HttpRequestMessage(method, url);
        // Всегда отправляем публичный ключ в заголовке apikey (работает и для sb_publishable_..., и для eyJ...)
        req.Headers.Add("apikey", config.PublishableKey.Trim());

        // Заголовок Authorization: Bearer отправляем ТОЛЬКО с реальным JWT вошедшего пользователя!
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());
        }

        if (jsonBody is not null)
        {
            var json = JsonSerializer.Serialize(jsonBody, JsonOptions);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return req;
    }

    private static AuthSession? ParseAuthSession(string json, string? fallbackName)
    {
        var node = JsonNode.Parse(json);
        var accessToken = node?["access_token"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(accessToken)) return null;

        var expiresIn = node?["expires_in"]?.GetValue<int>() ?? 3600;
        var user = node?["user"];
        var email = user?["email"]?.GetValue<string>() ?? string.Empty;
        var name = user?["user_metadata"]?["display_name"]?.GetValue<string>()
                   ?? fallbackName
                   ?? email.Split('@')[0];

        return new AuthSession
        {
            AccessToken = accessToken,
            RefreshToken = node?["refresh_token"]?.GetValue<string>() ?? string.Empty,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            UserId = user?["id"]?.GetValue<string>() ?? string.Empty,
            Email = email,
            DisplayName = name
        };
    }

    private static string ExtractError(string responseText, HttpStatusCode status)
    {
        try
        {
            var node = JsonNode.Parse(responseText);
            var msg = node?["error"]?.GetValue<string>()
                      ?? node?["msg"]?.GetValue<string>()
                      ?? node?["message"]?.GetValue<string>()
                      ?? node?["error_description"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(msg))
            {
                return msg;
            }
        }
        catch
        {
        }

        return $"Ошибка сервера ({(int)status}): {responseText[..Math.Min(responseText.Length, 180)]}";
    }
}
