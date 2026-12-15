#!/usr/bin/env bash
set -euo pipefail

echo "============================================================"
echo "  DeutschCards — Автоматическая отправка кода на GitHub"
echo "  Репозиторий: https://github.com/Mik1maus/DeutschCards"
echo "============================================================"

if [ ! -d ".git" ]; then
  git init -b main
fi

git add .
git commit -m "DeutschCards C# Blazor PWA with 571 Lektion 0-7 German words" || true
git branch -M main
git remote remove origin 2>/dev/null || true
git remote add origin https://github.com/Mik1maus/DeutschCards.git
git push -u origin main --force

echo ""
echo "[ГОТОВО!] Открой https://github.com/Mik1maus/DeutschCards/settings/pages"
echo "В пункте Source выбери: GitHub Actions."
echo "Через 2 минуты твой сайт будет доступен на: https://mik1maus.github.io/DeutschCards/"
