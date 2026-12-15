// ============================================================================
// ФАЙЛ: wwwroot/js/storageInterop.js
// ЗАЧЕМ НУЖЕН: Надёжное офлайн-хранилище в браузере (IndexedDB с автоматическим
// запасным вариантом в localStorage), плюс быстрый доступ к буферу обмена,
// скачиванию резервной копии и отслеживанию «онлайн / в автобусе без сети».
// ============================================================================

window.deutschStorage = (() => {
  const DB_NAME = "DeutschCardsDb";
  const STORE_NAME = "kv";
  let dbPromise = null;

  function openDb() {
    if (dbPromise) return dbPromise;
    dbPromise = new Promise((resolve) => {
      if (!("indexedDB" in window)) {
        resolve(null);
        return;
      }
      try {
        const req = window.indexedDB.open(DB_NAME, 1);
        req.onupgradeneeded = () => {
          const db = req.result;
          if (!db.objectStoreNames.contains(STORE_NAME)) {
            db.createObjectStore(STORE_NAME);
          }
        };
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => resolve(null);
      } catch (_) {
        resolve(null);
      }
    });
    return dbPromise;
  }

  async function getItem(key) {
    const db = await openDb();
    if (db) {
      try {
        const val = await new Promise((resolve, reject) => {
          const tx = db.transaction(STORE_NAME, "readonly");
          const req = tx.objectStore(STORE_NAME).get(key);
          req.onsuccess = () => resolve(req.result ?? null);
          req.onerror = () => reject(req.error);
        });
        if (val !== null && val !== undefined) return val;
      } catch (_) {}
    }
    try {
      return window.localStorage.getItem(key);
    } catch (_) {
      return null;
    }
  }

  async function setItem(key, value) {
    const db = await openDb();
    if (db) {
      try {
        await new Promise((resolve, reject) => {
          const tx = db.transaction(STORE_NAME, "readwrite");
          tx.objectStore(STORE_NAME).put(value, key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => reject(tx.error);
        });
      } catch (_) {}
    }
    try {
      window.localStorage.setItem(key, value);
    } catch (_) {}
  }

  async function removeItem(key) {
    const db = await openDb();
    if (db) {
      try {
        await new Promise((resolve, reject) => {
          const tx = db.transaction(STORE_NAME, "readwrite");
          tx.objectStore(STORE_NAME).delete(key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => reject(tx.error);
        });
      } catch (_) {}
    }
    try {
      window.localStorage.removeItem(key);
    } catch (_) {}
  }

  function isOnline() {
    return typeof navigator !== "undefined" ? navigator.onLine : true;
  }

  async function readClipboardText() {
    if (navigator.clipboard && navigator.clipboard.readText) {
      try {
        return await navigator.clipboard.readText();
      } catch (_) {
        return "";
      }
    }
    return "";
  }

  async function copyText(text) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      try {
        await navigator.clipboard.writeText(text);
        return true;
      } catch (_) {}
    }
    return false;
  }

  function downloadTextFile(filename, content, mimeType = "application/json;charset=utf-8") {
    const blob = new Blob([content], { type: mimeType });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 2000);
  }

  return { getItem, setItem, removeItem, isOnline, readClipboardText, copyText, downloadTextFile };
})();
