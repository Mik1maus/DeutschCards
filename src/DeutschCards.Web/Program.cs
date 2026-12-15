// ============================================================================
// ФАЙЛ: Program.cs
// ЗАЧЕМ НУЖЕН: Точка входа в Blazor WebAssembly приложение.
// Здесь мы регистрируем все наши C#-сервисы в контейнере зависимостей (DI),
// чтобы любая страница могла просто написать `@inject HybridDeckAndProgressService AppState`.
// ============================================================================

using DeutschCards.Core.Services;
using DeutschCards.Web;
using DeutschCards.Web.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// HttpClient для загрузки статических файлов приложения (например, data/seed-words.json)
builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

// Чистая доменная логика из DeutschCards.Core
builder.Services.AddSingleton<ISrsEngine, SrsEngine>();
builder.Services.AddSingleton<IBulkVocabularyParser, BulkVocabularyParser>();
builder.Services.AddSingleton<ShareTargetPayloadParser>();

// Браузерные и облачные сервисы
builder.Services.AddScoped<WebSpeechTtsService>();
builder.Services.AddScoped<LocalStoreService>();
builder.Services.AddScoped<UiLocalizationService>();
builder.Services.AddScoped<ImageResizeInteropService>();
builder.Services.AddScoped<SupabaseApiClient>();
builder.Services.AddScoped<HybridDeckAndProgressService>();

await builder.Build().RunAsync();
