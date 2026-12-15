// ============================================================================
// ФАЙЛ: wwwroot/js/imageInterop.js
// ЗАЧЕМ НУЖЕН: Сжимает фото страницы учебника прямо на телефоне (< 1600px, JPEG 0.82)
// перед отправкой в защищённую функцию Gemini, чтобы распознавание срабатывало
// за 2 секунды даже на мобильном интернете и экономило трафик!
// ============================================================================

window.deutschImage = (() => {
  async function resizeDataUrl(dataUrl, maxDim = 1600, quality = 0.82) {
    return new Promise((resolve, reject) => {
      const img = new Image();
      img.onload = () => {
        try {
          let w = img.naturalWidth || img.width;
          let h = img.naturalHeight || img.height;
          if (w > maxDim || h > maxDim) {
            if (w >= h) {
              h = Math.round((h * maxDim) / w);
              w = maxDim;
            } else {
              w = Math.round((w * maxDim) / h);
              h = maxDim;
            }
          }
          const canvas = document.createElement("canvas");
          canvas.width = w;
          canvas.height = h;
          const ctx = canvas.getContext("2d");
          ctx.drawImage(img, 0, 0, w, h);
          const jpegDataUrl = canvas.toDataURL("image/jpeg", quality);
          const commaIdx = jpegDataUrl.indexOf(",");
          resolve({
            base64: commaIdx >= 0 ? jpegDataUrl.slice(commaIdx + 1) : jpegDataUrl,
            mimeType: "image/jpeg",
            previewUrl: jpegDataUrl,
            width: w,
            height: h
          });
        } catch (err) {
          reject(err);
        }
      };
      img.onerror = () => reject(new Error("Не удалось прочитать изображение"));
      img.src = dataUrl;
    });
  }

  return { resizeDataUrl };
})();
