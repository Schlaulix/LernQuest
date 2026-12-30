@echo off
rem Beendet ein laufendes LernQuest, baut die neueste Version und startet sie.
cd /d "%~dp0"
echo LernQuest wird gestartet, einen Moment ...
taskkill /f /im LernQuest.App.exe >nul 2>&1
timeout /t 1 /nobreak >nul 2>&1
dotnet build LernQuest.App -v q -nologo
if errorlevel 1 (
  echo.
  echo Das hat nicht geklappt. Der Grund steht oben.
  pause
  exit /b 1
)
start "" "LernQuest.App\bin\Debug\net9.0-windows\LernQuest.App.exe"
