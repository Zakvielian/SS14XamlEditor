#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

echo "============================================================"
echo "  SS14 XAML Editor - Launcher"
echo "============================================================"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "[ERROR] .NET SDK not found in PATH."
  echo "Install .NET SDK: https://dotnet.microsoft.com/download"
  exit 1
fi

if ! command -v npm >/dev/null 2>&1; then
  echo "[ERROR] Node.js / npm not found in PATH."
  echo "Install Node.js LTS: https://nodejs.org/"
  exit 1
fi

if [ ! -d "$SCRIPT_DIR/backend" ]; then
  echo "[ERROR] Folder 'backend' not found next to start.sh."
  exit 1
fi

if [ ! -d "$SCRIPT_DIR/frontend" ]; then
  echo "[ERROR] Folder 'frontend' not found next to start.sh."
  exit 1
fi

if [ ! -d "$SCRIPT_DIR/frontend/node_modules" ]; then
  echo "[1/3] Installing frontend dependencies (first run)..."
  (cd "$SCRIPT_DIR/frontend" && npm install)
else
  echo "[1/3] Frontend dependencies already installed."
fi

BACKEND_PID=""
FRONTEND_PID=""

cleanup() {
  echo ""
  echo "Stopping servers..."
  if [ -n "$FRONTEND_PID" ]; then
    kill "$FRONTEND_PID" 2>/dev/null || true
  fi
  if [ -n "$BACKEND_PID" ]; then
    kill "$BACKEND_PID" 2>/dev/null || true
  fi
}

trap cleanup EXIT INT TERM

echo "[2/3] Starting ASP.NET Core backend..."
(cd "$SCRIPT_DIR/backend" && dotnet run --no-launch-profile) &
BACKEND_PID=$!

echo "[3/3] Starting Vite frontend..."
(cd "$SCRIPT_DIR/frontend" && npm run dev) &
FRONTEND_PID=$!

echo "Waiting for backend (http://localhost:5050) and web UI (http://localhost:5173)..."
for _ in $(seq 1 90); do
  if command -v curl >/dev/null 2>&1 \
    && curl -sf -o /dev/null http://localhost:5050/api/health \
    && curl -sf -o /dev/null http://localhost:5173; then
    break
  fi
  sleep 1
done

if command -v xdg-open >/dev/null 2>&1; then
  xdg-open "http://localhost:5173" >/dev/null 2>&1 || true
elif command -v open >/dev/null 2>&1; then
  open "http://localhost:5173" >/dev/null 2>&1 || true
fi

echo "============================================================"
echo "  SS14 XAML Editor is running at: http://localhost:5173"
echo "  Press Ctrl+C to stop both servers."
echo "============================================================"

wait
