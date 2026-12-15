// ============================================================================
// ФАЙЛ: wwwroot/js/ttsInterop.js
// ЗАЧЕМ НУЖЕН: Голосовая озвучка через встроенный движок Android/iPhone/браузера.
// Основной режим — немецкий (de-DE), но также умеет озвучивать переводы
// на родном языке ученика (ru-RU, uk-UA, tr-TR, ar-SA, en-US)!
// ============================================================================

window.deutschTts = (() => {
  let activeUtterance = null;

  function pickVoice(targetLang) {
    if (!("speechSynthesis" in window)) return null;
    const voices = window.speechSynthesis.getVoices() || [];
    if (voices.length === 0) return null;

    const normTarget = (targetLang || "de-DE").toLowerCase().replace("_", "-");
    const prefix = normTarget.split("-")[0];

    const matching = voices.filter(
      (v) => v.lang && v.lang.toLowerCase().replace("_", "-").startsWith(prefix)
    );
    if (matching.length === 0) return null;

    const ranked = matching.sort((a, b) => {
      const aExact = a.lang.toLowerCase().replace("_", "-") === normTarget ? 2 : 0;
      const bExact = b.lang.toLowerCase().replace("_", "-") === normTarget ? 2 : 0;
      const aLocal = a.localService ? 1 : 0;
      const bLocal = b.localService ? 1 : 0;
      return bExact + bLocal - (aExact + aLocal);
    });

    return ranked[0];
  }

  function isSupported() {
    return typeof window !== "undefined" && "speechSynthesis" in window && "SpeechSynthesisUtterance" in window;
  }

  function stop() {
    if (isSupported()) {
      try { window.speechSynthesis.cancel(); } catch (_) {}
    }
    activeUtterance = null;
  }

  function speak(text, rate = 0.95, lang = "de-DE") {
    if (!isSupported() || !text || !text.trim()) {
      return { ok: false, reason: "unsupported", voiceName: "" };
    }

    stop();

    try {
      const targetLang = lang || "de-DE";
      const utterance = new SpeechSynthesisUtterance(text.trim());
      utterance.lang = targetLang;
      utterance.rate = Math.max(0.5, Math.min(1.5, Number(rate) || 0.95));
      utterance.pitch = 1.0;

      const voice = pickVoice(targetLang);
      if (voice) {
        utterance.voice = voice;
      }

      utterance.onend = () => { if (activeUtterance === utterance) activeUtterance = null; };
      utterance.onerror = () => { if (activeUtterance === utterance) activeUtterance = null; };

      activeUtterance = utterance;
      window.speechSynthesis.speak(utterance);
      return {
        ok: true,
        reason: "",
        voiceName: voice ? `${voice.name} (${voice.lang})` : `${targetLang} (системный)`
      };
    } catch (err) {
      return { ok: false, reason: String(err), voiceName: "" };
    }
  }

  function getStatus() {
    if (!isSupported()) {
      return { supported: false, hasGermanVoice: false, voiceName: "" };
    }
    const voice = pickVoice("de-DE");
    return {
      supported: true,
      hasGermanVoice: !!voice,
      voiceName: voice ? `${voice.name} (${voice.lang})` : "Системный голос de-DE"
    };
  }

  return { isSupported, speak, stop, getStatus };
})();
