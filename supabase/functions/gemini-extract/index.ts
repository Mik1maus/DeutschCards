// ============================================================================
// ФАЙЛ: supabase/functions/gemini-extract/index.ts
// ЗАЧЕМ НУЖЕН: Защищённая серверная функция (Supabase Edge Function, 0$).
//
// ПОЧЕМУ ЭТО ВАЖНО ДЛЯ БЕЗОПАСНОСТИ:
// Твой секретный GEMINI_API_KEY хранится ТОЛЬКО здесь на сервере (в Supabase Secrets),
// а НЕ в браузере у одногруппников!
// Функция:
//   1. Проверяет, что запрос пришёл от авторизованного пользователя Supabase;
//   2. Проверяет в таблице profiles, что у пользователя роль "admin" (только ты);
//   3. Принимает фото страницы учебника (base64 JPEG) или текст ответа из Gemini;
//   4. Вызывает бесплатный Gemini API и возвращает готовые JSON-карточки с артиклями!
// ============================================================================

import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

const CORS_HEADERS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, x-client-info, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const MODEL_CHAIN = [
  "gemini-2.5-flash",
  "gemini-2.5-flash-lite",
  "gemini-2.0-flash",
];

const SYSTEM_PROMPT = `Ты — опытный преподаватель немецкого языка (A1–B2).
Извлеки из переданного фото страницы учебника или текста все полезные немецкие слова и выражения для изучения.
Верни СТРОГО валидный JSON-объект вида:
{
  "cards": [
    {
      "part_of_speech": "noun" | "verb" | "adjective" | "phrase" | "other",
      "article": "der" | "die" | "das" | "die_pl" | "",
      "word": "слово БЕЗ артикля (существительные с Заглавной буквы)",
      "plural_form": "форма множественного числа (например 'die Tische') или пусто",
      "verb_forms": "3 формы глагола (например 'gehen — ging — ist gegangen') или пусто",
      "translation_ru": "точный и понятный перевод на русский",
      "translations": {
        "ru": "перевод на русский",
        "uk": "переклад українською",
        "tr": "Türkçe çeviri",
        "ar": "الترجمة العربية",
        "en": "English translation"
      },
      "example_de": "короткое естественное предложение на немецком с этим словом",
      "example_ru": "перевод примера на русский",
      "cefr_level": "A1" | "A2" | "B1" | "B2",
      "category": "короткая тема на русском"
    }
  ]
}
Правила:
- Для существительных ОБЯЗАТЕЛЬНО определи правильный артикль (der, die, das, или die_pl для слов только во множественном числе).
- Поле "word" НЕ должно начинаться с артикля.
- Для глаголов укажи 3 формы с правильным вспомогательным глаголом (hat / ist).
- Не добавляй никакого текста вне JSON.`;

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...CORS_HEADERS, "Content-Type": "application/json; charset=utf-8" },
  });
}

Deno.serve(async (req: Request) => {
  if (req.method === "OPTIONS") {
    return new Response("ok", { headers: CORS_HEADERS });
  }

  if (req.method !== "POST") {
    return jsonResponse({ error: "Разрешён только POST-запрос" }, 405);
  }

  try {
    // 1. Проверяем секреты сервера
    const geminiApiKey = Deno.env.get("GEMINI_API_KEY");
    const supabaseUrl = Deno.env.get("SUPABASE_URL");
    const supabaseAnonKey = Deno.env.get("SUPABASE_ANON_KEY");

    if (!geminiApiKey) {
      return jsonResponse({ error: "На сервере не задан секрет GEMINI_API_KEY (см. GUIDE_RU.md)" }, 500);
    }

    if (!supabaseUrl || !supabaseAnonKey) {
      return jsonResponse({ error: "Не настроено окружение Supabase" }, 500);
    }

    // 2. Проверяем JWT-токен вызывающего пользователя
    const authHeader = req.headers.get("Authorization") ?? "";
    if (!authHeader.startsWith("Bearer ")) {
      return jsonResponse({ error: "Требуется вход в аккаунт (отсутствует токен)" }, 401);
    }

    const supabase = createClient(supabaseUrl, supabaseAnonKey, {
      global: { headers: { Authorization: authHeader } },
    });

    const { data: userData, error: userErr } = await supabase.auth.getUser();
    if (userErr || !userData?.user) {
      return jsonResponse({ error: "Недействительная или устаревшая сессия" }, 401);
    }

    // 3. Проверяем роль пользователя (по умолчанию ИИ-импорт доступен только админу группы)
    const allowStudents = Deno.env.get("ALLOW_STUDENT_AI_EXTRACT") === "true";
    const { data: profile, error: profErr } = await supabase
      .from("profiles")
      .select("role, group_id")
      .eq("id", userData.user.id)
      .single();

    if (profErr || !profile) {
      return jsonResponse({ error: "Профиль пользователя не найден" }, 403);
    }

    if (!allowStudents && profile.role !== "admin") {
      return jsonResponse(
        { error: "Распознавание через ИИ доступно только админу группы (ученики могут использовать «Предложить слово»)" },
        403
      );
    }

    // 4. Читаем тело запроса (защита от гигантских файлов > 6 МБ)
    const rawBody = await req.text();
    if (rawBody.length > 6 * 1024 * 1024) {
      return jsonResponse({ error: "Слишком большой файл. Попробуйте уменьшить фото." }, 413);
    }

    const payload = JSON.parse(rawBody);
    const mode = payload.mode === "image" ? "image" : "text";
    const categoryHint = typeof payload.categoryHint === "string" ? payload.categoryHint.trim() : "";

    const parts: Array<Record<string, unknown>> = [];
    const hintInstruction = categoryHint
      ? `Используй категорию "${categoryHint}", если она подходит.`
      : "Подбери короткую подходящую тему на русском.";

    if (mode === "image") {
      if (typeof payload.imageBase64 !== "string" || payload.imageBase64.length < 20) {
        return jsonResponse({ error: "Не передано изображение страницы" }, 400);
      }
      const mimeType = typeof payload.mimeType === "string" ? payload.mimeType : "image/jpeg";
      parts.push({
        text: `Прочитай немецкие слова с этого фото страницы учебника/тетради и оформи их в карточки. ${hintInstruction}`,
      });
      parts.push({
        inline_data: {
          mime_type: mimeType,
          data: payload.imageBase64,
        },
      });
    } else {
      if (typeof payload.text !== "string" || payload.text.trim().length < 2) {
        return jsonResponse({ error: "Не передан текст со словами" }, 400);
      }
      parts.push({
        text: `Извлеки немецкие слова из этого текста/ответа Gemini и оформи в карточки. ${hintInstruction}\n\nТЕКСТ:\n${payload.text}`,
      });
    }

    // 5. Вызываем Gemini API с автоматическим резервом моделей
    let lastError = "Неизвестная ошибка Gemini API";

    for (const model of MODEL_CHAIN) {
      const endpoint = `https://generativelanguage.googleapis.com/v1beta/models/${model}:generateContent?key=${encodeURIComponent(geminiApiKey)}`;
      const geminiRes = await fetch(endpoint, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          systemInstruction: { parts: [{ text: SYSTEM_PROMPT }] },
          contents: [{ role: "user", parts }],
          generationConfig: {
            temperature: 0.2,
            responseMimeType: "application/json",
          },
        }),
      });

      if (!geminiRes.ok) {
        lastError = `Model ${model}: HTTP ${geminiRes.status}`;
        continue;
      }

      const geminiJson = await geminiRes.json();
      const candidateParts = geminiJson?.candidates?.[0]?.content?.parts ?? [];
      // Фильтруем служебные части размышлений (!p.thought), берём только финальный JSON-текст
      const textPart = candidateParts
        .filter((p: Record<string, unknown>) => !p.thought && typeof p.text === "string")
        .map((p: Record<string, unknown>) => p.text as string)
        .join("\n")
        .trim();

      if (!textPart) {
        lastError = `Model ${model}: пустой ответ`;
        continue;
      }

      const parsed = JSON.parse(textPart);
      const cards = Array.isArray(parsed?.cards) ? parsed.cards : [];
      return jsonResponse({ modelUsed: model, cards }, 200);
    }

    return jsonResponse({ error: `Не удалось получить ответ от Gemini API (${lastError})` }, 502);
  } catch (err) {
    const message = err instanceof Error ? err.message : String(err);
    return jsonResponse({ error: `Ошибка обработки запроса: ${message}` }, 400);
  }
});
