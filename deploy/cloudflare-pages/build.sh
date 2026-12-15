#!/usr/bin/env bash
# Бесплатная сборка DeutschCards для Cloudflare Pages (0$)
# В настройках Cloudflare Pages укажи:
#   Build command:          bash deploy/cloudflare-pages/build.sh
#   Build output directory: publish/wwwroot
set -euo pipefail

curl -sSL https://dot.net/v1/dotnet-install.sh -o dotnet-install.sh
chmod +x dotnet-install.sh
./dotnet-install.sh --channel 8.0 --install-dir "$HOME/.dotnet"
export PATH="$HOME/.dotnet:$PATH"

dotnet publish src/DeutschCards.Web/DeutschCards.Web.csproj -c Release -o publish
# Важно: для Cloudflare Pages НЕ кладём 404.html — тогда Cloudflare автоматически
# отдаёт index.html со статусом HTTP 200 для всех SPA-маршрутов (/deck, /share-target и т.д.).
echo "Cloudflare Pages build complete -> publish/wwwroot"
