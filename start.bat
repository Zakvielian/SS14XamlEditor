@echo off
setlocal EnableExtensions
chcp 65001 >nul
cd /d "%~dp0"

echo ============================================================
echo   SS14 XAML Editor - Launcher
echo ============================================================
echo.

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] .NET SDK was not found in PATH.
    echo Please install .NET 9/10 SDK: https://dotnet.microsoft.com/download
    pause
    exit /b 1
)

where npm >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Node.js / npm was not found in PATH.
    echo Please install Node.js LTS: https://nodejs.org/
    pause
    exit /b 1
)

if not exist "%~dp0backend" (
    echo [ERROR] Folder "backend" not found next to start.bat.
    pause
    exit /b 1
)

if not exist "%~dp0frontend" (
    echo [ERROR] Folder "frontend" not found next to start.bat.
    pause
    exit /b 1
)

if not exist "%~dp0frontend\node_modules" (
    echo [1/3] Installing frontend dependencies ^(first run^)...
    pushd "%~dp0frontend"
    call npm install
    if errorlevel 1 (
        popd
        echo [ERROR] npm install failed.
        pause
        exit /b 1
    )
    popd
) else (
    echo [1/3] Frontend dependencies already installed.
)

echo [2/3] Starting ASP.NET Core backend...
start "SS14 XAML Editor - Backend" /D "%~dp0backend" cmd /k "dotnet run --no-launch-profile"

echo [3/3] Starting Vite frontend...
start "SS14 XAML Editor - Frontend" /D "%~dp0frontend" cmd /k "npm run dev"

echo Waiting for web UI at http://localhost:5173 ...
set /a ATTEMPTS=0
:wait_loop
set /a ATTEMPTS+=1
curl -s -o nul http://localhost:5173 >nul 2>&1
if %errorlevel%==0 goto open_browser
if %ATTEMPTS% GEQ 30 goto open_browser
timeout /t 1 /nobreak >nul
goto wait_loop

:open_browser
start "" "http://localhost:5173"

echo.
echo ============================================================
echo   SS14 XAML Editor is running!
echo   Web UI: http://localhost:5173
echo.
echo   Press any key in this window to stop both servers...
echo ============================================================
pause >nul

echo Stopping servers...
taskkill /FI "WINDOWTITLE eq SS14 XAML Editor - Backend*" /T /F >nul 2>&1
taskkill /FI "WINDOWTITLE eq SS14 XAML Editor - Frontend*" /T /F >nul 2>&1
endlocal