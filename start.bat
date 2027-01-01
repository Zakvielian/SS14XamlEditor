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
    echo Please install .NET 9/10/11 SDK: https://dotnet.microsoft.com/download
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

set "SS14_EDITOR_ROOT=%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "& { $ErrorActionPreference = 'Stop'; $root = $env:SS14_EDITOR_ROOT.TrimEnd([char]92); $backendDir = Join-Path $root 'backend'; $frontendDir = Join-Path $root 'frontend'; $backend = $null; $frontend = $null; function Test-Url($url) { try { $req = [System.Net.WebRequest]::Create($url); $req.Timeout = 1000; $resp = $req.GetResponse(); $ok = ([int]$resp.StatusCode -ge 200 -and [int]$resp.StatusCode -lt 400); $resp.Close(); return $ok } catch { return $false } }; function Stop-Tree($proc) { if ($null -ne $proc -and -not $proc.HasExited) { try { & { $ErrorActionPreference = 'SilentlyContinue'; taskkill.exe /PID $proc.Id /T /F 2>$null | Out-Null } } catch {} } }; try { Write-Host '[2/3] Starting ASP.NET Core backend...'; $backend = Start-Process -FilePath 'dotnet' -ArgumentList 'run','--no-launch-profile' -WorkingDirectory $backendDir -NoNewWindow -PassThru; Write-Host '[3/3] Starting Vite frontend...'; $frontend = Start-Process -FilePath 'cmd.exe' -ArgumentList '/c','npm','run','dev' -WorkingDirectory $frontendDir -NoNewWindow -PassThru; Write-Host 'Waiting for backend (http://localhost:5050) and web UI (http://localhost:5173)...'; $deadline = (Get-Date).AddSeconds(90); $ready = $false; while ((Get-Date) -lt $deadline) { if ($backend.HasExited) { Write-Host '[ERROR] Backend exited prematurely.'; exit 1 }; if ($frontend.HasExited) { Write-Host '[ERROR] Frontend exited prematurely.'; exit 1 }; if ((Test-Url 'http://localhost:5050/api/health') -and (Test-Url 'http://localhost:5173')) { $ready = $true; break }; Start-Sleep -Milliseconds 500 }; if ($ready) { Write-Host 'Both servers are ready! Opening browser...'; Start-Process 'http://localhost:5173' | Out-Null } else { Write-Host '[WARN] Timed out waiting for servers. Check output above.' }; Write-Host ''; Write-Host '============================================================'; Write-Host '  SS14 XAML Editor is running!'; Write-Host '  Web UI:  http://localhost:5173'; Write-Host '  Backend: http://localhost:5050'; Write-Host ''; Write-Host '  Press any key (or Ctrl+C) in this window to stop both servers...'; Write-Host '============================================================'; $canReadKeys = $false; try { $canReadKeys = -not [Console]::IsInputRedirected } catch {}; if ($canReadKeys) { while ([Console]::KeyAvailable) { [void][Console]::ReadKey($true) }; while (-not $backend.HasExited -and -not $frontend.HasExited) { if ([Console]::KeyAvailable) { [void][Console]::ReadKey($true); break }; Start-Sleep -Milliseconds 250 } } else { while (-not $backend.HasExited -and -not $frontend.HasExited) { Start-Sleep -Milliseconds 500 } } } finally { Write-Host ''; Write-Host 'Stopping servers...'; Stop-Tree $frontend; Stop-Tree $backend } }"
set "EXIT_CODE=%errorlevel%"
if "%EXIT_CODE%"=="1" pause
endlocal & exit /b %EXIT_CODE%
