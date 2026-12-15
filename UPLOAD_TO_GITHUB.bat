@echo off
cd /d "%~dp0"
echo ============================================================
echo   DeutschCards - Upload to GitHub (Mik1maus/DeutschCards)
echo ============================================================
echo.
where git >nul 2>nul
if errorlevel 1 (
    echo [ERROR] Git not found. Install Git from https://git-scm.com/download/win
    pause
    exit /b 1
)
if not exist ".git" git init -b main
git add .
git commit -m "Update DeutschCards: 5 languages (RU, UK, TR, AR, EN) + 571 words"
git branch -M main
git remote remove origin >nul 2>nul
git remote add origin https://github.com/Mik1maus/DeutschCards.git
echo Pushing files to GitHub...
git push -u origin main --force
if errorlevel 1 (
    echo.
    echo [ERROR] Push failed. Please sign in to GitHub and try again.
) else (
    echo.
    echo [DONE!] All files uploaded to https://github.com/Mik1maus/DeutschCards
    echo Your site will update in ~2 minutes:
    echo   https://mik1maus.github.io/DeutschCards/
)
echo.
pause
