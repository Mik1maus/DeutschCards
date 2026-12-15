// ============================================================================
// ФАЙЛ: UiLocalizationService.cs
// ЗАЧЕМ НУЖЕН: Полная локализация интерфейса для многонациональной группы курсов!
// Поддерживает 5 языков:
//   - ru (Русский)
//   - uk (Українська)
//   - tr (Türkçe)
//   - ar (العربية — с автоматическим направлением текста справа налево RTL!)
//   - en (English)
// Покрывает все экраны, которые видят одногруппники: обучение, словарь,
// предложение/добавление слов, регистрацию, вход и вступление в группу по коду.
// ============================================================================

namespace DeutschCards.Web.Services;

public sealed record SupportedLanguage(string Code, string FlagAndName, string TtsLocale, bool IsRtl);

public sealed class UiLocalizationService
{
    private const string LangStorageKey = "deutschcards:ui_lang";
    private readonly LocalStoreService _store;
    private bool _initialized;

    public static readonly IReadOnlyList<SupportedLanguage> Languages = new[]
    {
        new SupportedLanguage("ru", "🇷🇺 Русский", "ru-RU", false),
        new SupportedLanguage("uk", "🇺🇦 Українська", "uk-UA", false),
        new SupportedLanguage("tr", "🇹🇷 Türkçe", "tr-TR", false),
        new SupportedLanguage("ar", "🇸🇦 العربية", "ar-SA", true),
        new SupportedLanguage("en", "🇬🇧 English", "en-US", false)
    };

    public event Action? LanguageChanged;

    public string CurrentLang { get; private set; } = "ru";

    public SupportedLanguage CurrentLanguageInfo =>
        Languages.FirstOrDefault(l => l.Code == CurrentLang) ?? Languages[0];

    public bool IsRtl => CurrentLanguageInfo.IsRtl;
    public string NativeTtsLocale => CurrentLanguageInfo.TtsLocale;

    public UiLocalizationService(LocalStoreService store)
    {
        _store = store;
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        var saved = await _store.GetAsync<string>(LangStorageKey);
        if (!string.IsNullOrWhiteSpace(saved) && Languages.Any(l => l.Code == saved))
        {
            CurrentLang = saved;
        }
        _initialized = true;
    }

    public async Task SetLanguageAsync(string langCode)
    {
        if (string.IsNullOrWhiteSpace(langCode) || !Languages.Any(l => l.Code == langCode))
        {
            return;
        }

        CurrentLang = langCode;
        await _store.SetAsync(LangStorageKey, langCode);
        LanguageChanged?.Invoke();
    }

    /// <summary>Возвращает перевод интерфейса по ключу на текущем выбранном языке.</summary>
    public string T(string key)
    {
        if (Strings.TryGetValue(key, out var map))
        {
            if (map.TryGetValue(CurrentLang, out var val)) return val;
            if (map.TryGetValue("en", out var en)) return en;
            if (map.TryGetValue("ru", out var ru)) return ru;
        }

        return key;
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Strings = new()
    {
        // Навигация и шапка
        ["nav_study"] = new() { ["ru"] = "Учить карточки", ["uk"] = "Вчити картки", ["tr"] = "Kartları Çalış", ["ar"] = "تعلّم البطاقات", ["en"] = "Study Cards" },
        ["nav_study_short"] = new() { ["ru"] = "Учить", ["uk"] = "Вчити", ["tr"] = "Çalış", ["ar"] = "تعلّم", ["en"] = "Study" },
        ["nav_deck"] = new() { ["ru"] = "Словарь", ["uk"] = "Словарь/Словник".Split('/')[1], ["tr"] = "Sözlük", ["ar"] = "القاموس", ["en"] = "Dictionary" },
        ["nav_import"] = new() { ["ru"] = "Импорт (NotebookLM)", ["uk"] = "Імпорт (NotebookLM)", ["tr"] = "İçe Aktar", ["ar"] = "استيراد", ["en"] = "Import" },
        ["nav_import_short"] = new() { ["ru"] = "Импорт", ["uk"] = "Імпорт", ["tr"] = "İçe Aktar", ["ar"] = "استيراد", ["en"] = "Import" },
        ["nav_ai"] = new() { ["ru"] = "Фото / ИИ Gemini", ["uk"] = "Фото / ШІ Gemini", ["tr"] = "Foto / Gemini AI", ["ar"] = "صورة / ذكاء", ["en"] = "Photo / Gemini AI" },
        ["nav_ai_short"] = new() { ["ru"] = "Фото/ИИ", ["uk"] = "Фото/ШІ", ["tr"] = "Foto/AI", ["ar"] = "صورة", ["en"] = "Photo/AI" },
        ["nav_group"] = new() { ["ru"] = "Группа и вход", ["uk"] = "Група і вхід", ["tr"] = "Grup ve Giriş", ["ar"] = "المجموعة والدخول", ["en"] = "Group & Login" },
        ["nav_group_short"] = new() { ["ru"] = "Группа", ["uk"] = "Група", ["tr"] = "Grup", ["ar"] = "المجموعة", ["en"] = "Group" },
        ["nav_guide"] = new() { ["ru"] = "Инструкция 1-2-3", ["uk"] = "Інструкція 1-2-3", ["tr"] = "Kurulum Rehberi", ["ar"] = "دليل الإعداد", ["en"] = "Setup Guide" },
        ["nav_guide_short"] = new() { ["ru"] = "Гайд", ["uk"] = "Гайд", ["tr"] = "Rehber", ["ar"] = "الدليل", ["en"] = "Guide" },

        ["role_admin"] = new() { ["ru"] = "👑 Админ", ["uk"] = "👑 Адмін", ["tr"] = "👑 Yönetici", ["ar"] = "👑 المشرف", ["en"] = "👑 Admin" },
        ["role_student"] = new() { ["ru"] = "🎓 Ученик", ["uk"] = "🎓 Учень", ["tr"] = "🎓 Öğrenci", ["ar"] = "🎓 طالب", ["en"] = "🎓 Student" },
        ["switch_to_student"] = new() { ["ru"] = "⇄ Вид Ученика", ["uk"] = "⇄ Вигляд Учня", ["tr"] = "⇄ Öğrenci Görünümü", ["ar"] = "⇄ وضع الطالب", ["en"] = "⇄ Student View" },
        ["switch_to_admin"] = new() { ["ru"] = "⇄ Вернуть Админа", ["uk"] = "⇄ Повернути Адміна", ["tr"] = "⇄ Yöneticiye Dön", ["ar"] = "⇄ وضع المشرف", ["en"] = "⇄ Admin View" },
        ["account_label"] = new() { ["ru"] = "Аккаунт", ["uk"] = "Акаунт", ["tr"] = "Hesap", ["ar"] = "الحساب", ["en"] = "Account" },
        ["role_label"] = new() { ["ru"] = "Роль", ["uk"] = "Роль", ["tr"] = "Rol", ["ar"] = "الدور", ["en"] = "Role" },

        // Экран обучения (StudyPage)
        ["stat_due"] = new() { ["ru"] = "В тренировке сейчас", ["uk"] = "У тренуванні зараз", ["tr"] = "Şu an sırada", ["ar"] = "في التدريب الآن", ["en"] = "In queue now" },
        ["stat_total"] = new() { ["ru"] = "Всего слов", ["uk"] = "Усього слів", ["tr"] = "Toplam kelime", ["ar"] = "إجمالي الكلمات", ["en"] = "Total words" },
        ["stat_mastered"] = new() { ["ru"] = "Выучено", ["uk"] = "Вивчено", ["tr"] = "Öğrenildi", ["ar"] = "تم إتقانها", ["en"] = "Mastered" },
        ["stat_today"] = new() { ["ru"] = "Повторено сегодня", ["uk"] = "Повторено сьогодні", ["tr"] = "Bugün tekrar", ["ar"] = "مراجعة اليوم", ["en"] = "Reviewed today" },

        ["all_topics"] = new() { ["ru"] = "Все уроки / темы", ["uk"] = "Усі уроки / теми", ["tr"] = "Tüm dersler", ["ar"] = "كل الدروس", ["en"] = "All lessons" },
        ["level"] = new() { ["ru"] = "Уровень", ["uk"] = "Рівень", ["tr"] = "Seviye", ["ar"] = "المستوى", ["en"] = "Level" },
        ["hide_art_on"] = new() { ["ru"] = "🙈 Артикль скрыт", ["uk"] = "🙈 Артикль приховано", ["tr"] = "🙈 Artikel gizli", ["ar"] = "🙈 الأداة مخفية", ["en"] = "🙈 Article hidden" },
        ["hide_art_off"] = new() { ["ru"] = "👁 Показывать артикль", ["uk"] = "👁 Показувати артикль", ["tr"] = "👁 Artikeli göster", ["ar"] = "👁 إظهار الأداة", ["en"] = "👁 Show article" },
        ["guess_art"] = new() { ["ru"] = "??? (угадай артикль)", ["uk"] = "??? (вгадай артикль)", ["tr"] = "??? (artikeli tahmin et)", ["ar"] = "??? (خمّن الأداة)", ["en"] = "??? (guess article)" },
        ["speed_slow"] = new() { ["ru"] = "🐢 0.70x (медленно)", ["uk"] = "🐢 0.70x (повільно)", ["tr"] = "🐢 0.70x (yavaş)", ["ar"] = "🐢 0.70x (بطيء)", ["en"] = "🐢 0.70x (slow)" },
        ["speed_norm"] = new() { ["ru"] = "🐢 0.95x (обычно)", ["uk"] = "🐢 0.95x (звичайно)", ["tr"] = "🐢 0.95x (normal)", ["ar"] = "🐢 0.95x (عادي)", ["en"] = "🐢 0.95x (normal)" },

        ["speak_word"] = new() { ["ru"] = "🔊 Озвучить (DE)", ["uk"] = "🔊 Озвучити (DE)", ["tr"] = "🔊 Dinle (DE)", ["ar"] = "🔊 نطق (ألماني)", ["en"] = "🔊 Speak (DE)" },
        ["speak_example"] = new() { ["ru"] = "🔊 Пример (DE)", ["uk"] = "🔊 Приклад (DE)", ["tr"] = "🔊 Örnek (DE)", ["ar"] = "🔊 مثال (ألماني)", ["en"] = "🔊 Example (DE)" },
        ["speak_translation"] = new() { ["ru"] = "🔊 Перевод", ["uk"] = "🔊 Переклад", ["tr"] = "🔊 Çeviri", ["ar"] = "🔊 الترجمة", ["en"] = "🔊 Translation" },

        ["btn_flip"] = new() { ["ru"] = "👀 Показать ответ (Пробел)", ["uk"] = "👀 Показати відповідь (Пробіл)", ["tr"] = "👀 Cevabı Göster (Space)", ["ar"] = "👀 إظهار الإجابة", ["en"] = "👀 Show Answer (Space)" },
        ["btn_repeat"] = new() { ["ru"] = "🔁 Повторить (1)", ["uk"] = "🔁 Повторити (1)", ["tr"] = "🔁 Tekrar Et (1)", ["ar"] = "🔁 إعادة (1)", ["en"] = "🔁 Repeat (1)" },
        ["btn_know"] = new() { ["ru"] = "✅ Знаю (2)", ["uk"] = "✅ Знаю (2)", ["tr"] = "✅ Biliyorum (2)", ["ar"] = "✅ أعرفها (2)", ["en"] = "✅ I Know (2)" },
        ["btn_cram"] = new() { ["ru"] = "🔥 Учить ещё (свободная тренировка)", ["uk"] = "🔥 Вчити ще (вільне тренування)", ["tr"] = "🔥 Daha Fazla Çalış", ["ar"] = "🔥 تدريب إضافي", ["en"] = "🔥 Practice More" },
        ["done_title"] = new() { ["ru"] = "Отличная работа! На сегодня очередь пуста", ["uk"] = "Чудова робота! На сьогодні черга порожня", ["tr"] = "Harika! Bugünkü tekrarlar bitti", ["ar"] = "عمل رائع! انتهت بطاقات اليوم", ["en"] = "Great job! You're done for now" },
        ["recall_hint"] = new() { ["ru"] = "Вспомни немецкое слово и артикль...", ["uk"] = "Згадай німецьке слово та артикль...", ["tr"] = "Almanca kelimeyi ve artikelini hatırla...", ["ar"] = "تذكّر الكلمة الألمانية والأداة...", ["en"] = "Recall the German word and article..." },

        // Словарь и модальное окно слова (DeckPage)
        ["search_placeholder"] = new() { ["ru"] = "Поиск (Tisch, стол, masa, table...)", ["uk"] = "Пошук (Tisch, стіл, masa, table...)", ["tr"] = "Kelime ara (Tisch, masa, table...)", ["ar"] = "ابحث عن كلمة (Tisch, طاولة...)", ["en"] = "Search word (Tisch, table, masa...)" },
        ["filter_all_articles"] = new() { ["ru"] = "Все артикли", ["uk"] = "Усі артиклі", ["tr"] = "Tüm artikeller", ["ar"] = "كل الأدوات", ["en"] = "All articles" },
        ["filter_no_article"] = new() { ["ru"] = "Без артикля (глаголы / фразы)", ["uk"] = "Без артикля (дієслова / фрази)", ["tr"] = "Artikelsiz (fiil / ifade)", ["ar"] = "بدون أداة (أفعال / عبارات)", ["en"] = "No article (verbs / phrases)" },
        ["scope_all"] = new() { ["ru"] = "Все карточки", ["uk"] = "Усі картки", ["tr"] = "Tüm kartlar", ["ar"] = "كل البطاقات", ["en"] = "All cards" },
        ["scope_shared"] = new() { ["ru"] = "Общие группы", ["uk"] = "Спільні групи", ["tr"] = "Grup kartları", ["ar"] = "بطاقات المجموعة", ["en"] = "Group cards" },
        ["scope_personal"] = new() { ["ru"] = "Мои личные", ["uk"] = "Мої особисті", ["tr"] = "Kişisel kartlarım", ["ar"] = "بطاقاتي الشخصية", ["en"] = "My personal" },
        ["show_more"] = new() { ["ru"] = "Показать ещё", ["uk"] = "Показати ще", ["tr"] = "Daha fazla göster", ["ar"] = "عرض المزيد", ["en"] = "Show more" },

        ["btn_suggest"] = new() { ["ru"] = "💡 Предложить слово", ["uk"] = "💡 Запропонувати слово", ["tr"] = "💡 Kelime Öner", ["ar"] = "💡 اقتراح كلمة", ["en"] = "💡 Suggest Word" },
        ["btn_personal"] = new() { ["ru"] = "🔒 + Личное слово", ["uk"] = "🔒 + Особисте слово", ["tr"] = "🔒 + Kişisel Kelime", ["ar"] = "🔒 + كلمة شخصية", ["en"] = "🔒 + Personal Word" },
        ["btn_shared"] = new() { ["ru"] = "+ Общее слово", ["uk"] = "+ Спільне слово", ["tr"] = "+ Grup Kelimesi", ["ar"] = "+ كلمة للمجموعة", ["en"] = "+ Group Word" },

        ["modal_title_shared"] = new() { ["ru"] = "Добавить слово в общую колоду", ["uk"] = "Додати слово у спільну колоду", ["tr"] = "Gruba kelime ekle", ["ar"] = "إضافة كلمة للمجموعة", ["en"] = "Add word to group deck" },
        ["modal_title_personal"] = new() { ["ru"] = "Добавить личное слово", ["uk"] = "Додати особисте слово", ["tr"] = "Kişisel kelime ekle", ["ar"] = "إضافة كلمة شخصية", ["en"] = "Add personal word" },
        ["modal_title_suggest"] = new() { ["ru"] = "Предложить слово с урока", ["uk"] = "Запропонувати слово з уроку", ["tr"] = "Dersten kelime öner", ["ar"] = "اقتراح كلمة من الدرس", ["en"] = "Suggest word from class" },
        ["modal_sub_suggest"] = new() { ["ru"] = "Админ проверит артикль и добавит слово всей группе!", ["uk"] = "Адмін перевірить артикль і додасть слово всій групі!", ["tr"] = "Yönetici artikeli kontrol edip tüm gruba ekleyecek!", ["ar"] = "سيتحقق المشرف من الأداة ويضيف الكلمة للمجموعة!", ["en"] = "Admin will verify the article and add it for the whole group!" },
        ["modal_sub_personal"] = new() { ["ru"] = "Видно только тебе и не влияет на общую колоду.", ["uk"] = "Видно лише тобі й не впливає на спільну колоду.", ["tr"] = "Sadece sana görünür, grup listesini etkilemez.", ["ar"] = "مرئية لك فقط ولا تؤثر على بطاقات المجموعة.", ["en"] = "Visible only to you." },

        ["lbl_pos"] = new() { ["ru"] = "Часть речи", ["uk"] = "Частина мови", ["tr"] = "Sözcük türü", ["ar"] = "نوع الكلمة", ["en"] = "Part of speech" },
        ["pos_noun"] = new() { ["ru"] = "Существительное", ["uk"] = "Іменник", ["tr"] = "İsim", ["ar"] = "اسم", ["en"] = "Noun" },
        ["pos_verb"] = new() { ["ru"] = "Глагол", ["uk"] = "Дієслово", ["tr"] = "Fiil", ["ar"] = "فعل", ["en"] = "Verb" },
        ["pos_adj"] = new() { ["ru"] = "Прилагательное", ["uk"] = "Прикметник", ["tr"] = "Sıfat", ["ar"] = "صفة", ["en"] = "Adjective" },
        ["pos_phrase"] = new() { ["ru"] = "Фраза", ["uk"] = "Фраза", ["tr"] = "İfade", ["ar"] = "عبارة", ["en"] = "Phrase" },
        ["lbl_article"] = new() { ["ru"] = "Артикль", ["uk"] = "Артикль", ["tr"] = "Artikel", ["ar"] = "الأداة", ["en"] = "Article" },
        ["lbl_no_article"] = new() { ["ru"] = "Нет артикля", ["uk"] = "Без артикля", ["tr"] = "Artikel yok", ["ar"] = "بدون أداة", ["en"] = "No article" },
        ["lbl_de_word"] = new() { ["ru"] = "Немецкое слово (без артикля) *", ["uk"] = "Німецьке слово (без артикля) *", ["tr"] = "Almanca kelime (artikelsiz) *", ["ar"] = "الكلمة الألمانية (بدون أداة) *", ["en"] = "German word (no article) *" },
        ["lbl_translation"] = new() { ["ru"] = "Перевод *", ["uk"] = "Переклад *", ["tr"] = "Çeviri *", ["ar"] = "الترجمة *", ["en"] = "Translation *" },
        ["lbl_plural"] = new() { ["ru"] = "Мн. число (Pl.)", ["uk"] = "Множина (Pl.)", ["tr"] = "Çoğul (Pl.)", ["ar"] = "الجمع (Pl.)", ["en"] = "Plural form" },
        ["lbl_verb_forms"] = new() { ["ru"] = "3 формы глагола", ["uk"] = "3 форми дієслова", ["tr"] = "Fiil çekimleri", ["ar"] = "تصريف الفعل", ["en"] = "Verb forms" },
        ["lbl_example_de"] = new() { ["ru"] = "Пример на немецком", ["uk"] = "Приклад німецькою", ["tr"] = "Almanca örnek cümle", ["ar"] = "مثال بالألمانية", ["en"] = "German example sentence" },
        ["lbl_topic"] = new() { ["ru"] = "Урок / Тема", ["uk"] = "Урок / Тема", ["tr"] = "Ders / Konu", ["ar"] = "الدرس / الموضوع", ["en"] = "Lesson / Topic" },
        ["btn_cancel"] = new() { ["ru"] = "Отмена", ["uk"] = "Скасувати", ["tr"] = "İptal", ["ar"] = "إلغاء", ["en"] = "Cancel" },
        ["btn_save"] = new() { ["ru"] = "Сохранить", ["uk"] = "Зберегти", ["tr"] = "Kaydet", ["ar"] = "حفظ", ["en"] = "Save" },
        ["btn_send_suggest"] = new() { ["ru"] = "Отправить Админу", ["uk"] = "Надіслати Адміну", ["tr"] = "Yöneticiye Gönder", ["ar"] = "إرسال للمشرف", ["en"] = "Send to Admin" },
        ["err_fill_word"] = new() { ["ru"] = "Заполни немецкое слово и перевод.", ["uk"] = "Заповни німецьке слово та переклад.", ["tr"] = "Lütfen Almanca kelimeyi ve çeviriyi girin.", ["ar"] = "يرجى إدخال الكلمة الألمانية والترجمة.", ["en"] = "Please enter the German word and translation." },

        // Страница «Группа и вход» (GroupPage) — полностью понятна всем иностранным одногруппникам!
        ["grp_auth_title"] = new() { ["ru"] = "🔑 Вход или регистрация", ["uk"] = "🔑 Вхід або реєстрація", ["tr"] = "🔑 Giriş Yap veya Kayıt Ol", ["ar"] = "🔑 تسجيل الدخول أو إنشاء حساب", ["en"] = "🔑 Sign In or Sign Up" },
        ["grp_your_name"] = new() { ["ru"] = "Твоё имя", ["uk"] = "Твоє ім'я", ["tr"] = "Adınız", ["ar"] = "اسمك", ["en"] = "Your name" },
        ["grp_password"] = new() { ["ru"] = "Пароль (мин. 6 символов)", ["uk"] = "Пароль (мін. 6 символів)", ["tr"] = "Şifre (en az 6 karakter)", ["ar"] = "كلمة المرور (6 أحرف على الأقل)", ["en"] = "Password (min 6 chars)" },
        ["grp_btn_signin"] = new() { ["ru"] = "Войти", ["uk"] = "Увійти", ["tr"] = "Giriş Yap", ["ar"] = "تسجيل الدخول", ["en"] = "Sign In" },
        ["grp_btn_signup"] = new() { ["ru"] = "Зарегистрироваться", ["uk"] = "Зареєструватися", ["tr"] = "Kayıt Ol", ["ar"] = "إنشاء حساب", ["en"] = "Sign Up" },
        ["grp_btn_signout"] = new() { ["ru"] = "Выйти", ["uk"] = "Вийти", ["tr"] = "Çıkış", ["ar"] = "خروج", ["en"] = "Sign Out" },
        ["grp_btn_sync"] = new() { ["ru"] = "🔄 Синхронизировать", ["uk"] = "🔄 Синхронізувати", ["tr"] = "🔄 Senkronize Et", ["ar"] = "🔄 مزامنة", ["en"] = "🔄 Sync" },

        ["grp_join_title"] = new() { ["ru"] = "🎓 Вступить в группу курса по коду", ["uk"] = "🎓 Вступити до групи курсу за кодом", ["tr"] = "🎓 Davet Kodu ile Kursa Katıl", ["ar"] = "🎓 الانضمام إلى مجموعة الدورة بالرمز", ["en"] = "🎓 Join Course Group with Invite Code" },
        ["grp_join_btn"] = new() { ["ru"] = "Вступить в группу", ["uk"] = "Вступити до групи", ["tr"] = "Gruba Katıl", ["ar"] = "انضمام للمجموعة", ["en"] = "Join Group" },
        ["grp_create_title"] = new() { ["ru"] = "👑 Создать свою группу (ты станешь Админом)", ["uk"] = "👑 Створити свою групу (ти станеш Адміном)", ["tr"] = "👑 Yeni Grup Oluştur (Yönetici)", ["ar"] = "👑 إنشاء مجموعة جديدة (مشرف)", ["en"] = "👑 Create New Group (Admin)" },
        ["grp_create_btn"] = new() { ["ru"] = "Создать группу и получить код", ["uk"] = "Створити групу та отримати код", ["tr"] = "Grup Oluştur", ["ar"] = "إنشاء مجموعة", ["en"] = "Create Group" },
        ["grp_invite_hint"] = new() { ["ru"] = "Код приглашения вашей группы:", ["uk"] = "Код запрошення вашої групи:", ["tr"] = "Grubunuzun davet kodu:", ["ar"] = "رمز الدعوة لمجموعتك:", ["en"] = "Your group invite code:" },
        ["grp_copy_code"] = new() { ["ru"] = "📋 Скопировать код", ["uk"] = "📋 Скопіювати код", ["tr"] = "📋 Kodu Kopyala", ["ar"] = "📋 نسخ الرمز", ["en"] = "📋 Copy Code" },

        ["grp_suggestions_title"] = new() { ["ru"] = "📬 Предложенные слова с урока", ["uk"] = "📬 Запропоновані слова з уроку", ["tr"] = "📬 Önerilen Ders Kelimeleri", ["ar"] = "📬 الكلمات المقترحة من الدرس", ["en"] = "📬 Suggested Class Words" },
        ["grp_no_suggestions"] = new() { ["ru"] = "Пока предложенных слов нет.", ["uk"] = "Поки запропонованих слів немає.", ["tr"] = "Henüz önerilen kelime yok.", ["ar"] = "لا توجد كلمات مقترحة بعد.", ["en"] = "No suggested words yet." },
        ["grp_status_pending"] = new() { ["ru"] = "⏳ Ждёт проверки", ["uk"] = "⏳ Чекає перевірки", ["tr"] = "⏳ Onay bekliyor", ["ar"] = "⏳ قيد المراجعة", ["en"] = "⏳ Pending" },
        ["grp_status_approved"] = new() { ["ru"] = "✅ Одобрено", ["uk"] = "✅ Схвалено", ["tr"] = "✅ Onaylandı", ["ar"] = "✅ تمت الموافقة", ["en"] = "✅ Approved" },
        ["grp_status_rejected"] = new() { ["ru"] = "✖ Отклонено", ["uk"] = "✖ Відхилено", ["tr"] = "✖ Reddedildi", ["ar"] = "✖ مرفوض", ["en"] = "✖ Rejected" },
        ["grp_btn_approve"] = new() { ["ru"] = "✅ Одобрить в общую колоду", ["uk"] = "✅ Схвалити у спільну колоду", ["tr"] = "✅ Gruba Onayla", ["ar"] = "✅ موافقة وإضافة", ["en"] = "✅ Approve to Group" },
        ["grp_btn_reject"] = new() { ["ru"] = "✖ Отклонить", ["uk"] = "✖ Відхилити", ["tr"] = "✖ Reddet", ["ar"] = "✖ رفض", ["en"] = "✖ Reject" },
        ["grp_cloud_settings_toggle"] = new() { ["ru"] = "⚙️ Настройки подключения облака Supabase (для Админа)", ["uk"] = "⚙️ Налаштування хмари Supabase (для Адміна)", ["tr"] = "⚙️ Bulut Bağlantı Ayarları (Yönetici)", ["ar"] = "⚙️ إعدادات السحابة (للمشرف)", ["en"] = "⚙️ Cloud Connection Settings (Admin)" }
    };
}
