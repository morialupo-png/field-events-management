#!/usr/bin/env bash
# One-command demo (Codespaces / any Linux or macOS machine with .NET 10 + Node 22).
# Starts the server API, the Agent and the Angular UI. Uses SQLite, so no SQL Server is needed.
# HTTP is used on localhost only; in Codespaces, GitHub serves the forwarded port over HTTPS.
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT=$(pwd)
mkdir -p .demo

export ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development

pids=()
cleanup() { echo; echo "Stopping..."; kill "${pids[@]}" 2>/dev/null || true; }
trap cleanup EXIT INT TERM

[ -d web/node_modules ] || (cd web && npm ci --no-audit --no-fund)

# Build once: two parallel `dotnet run` builds of the shared projects can collide.
echo "Building..."
dotnet build src/FieldEvents.Api > .demo/build.log 2>&1 && dotnet build src/FieldEvents.Agent >> .demo/build.log 2>&1 || { cat .demo/build.log; exit 1; }

echo "Starting server API on :5100 (log: .demo/api.log)"
Database__Provider=Sqlite \
ConnectionStrings__FieldEvents="Data Source=$ROOT/.demo/fieldevents.db" \
ASPNETCORE_URLS=http://0.0.0.0:5100 \
  dotnet run --project src/FieldEvents.Api --no-build --no-launch-profile > .demo/api.log 2>&1 &
pids+=($!)

echo "Starting Agent on :5200 (log: .demo/agent.log)"
Agent__ServerBaseUrl=http://localhost:5100 \
Agent__OutboxPath="$ROOT/.demo/agent-outbox.db" \
ASPNETCORE_URLS=http://0.0.0.0:5200 \
  dotnet run --project src/FieldEvents.Agent --no-build --no-launch-profile > .demo/agent.log 2>&1 &
pids+=($!)

wait_for() {
  for _ in $(seq 1 120); do curl -sf "$1" > /dev/null && return 0; sleep 1; done
  echo "Timed out waiting for $1. See .demo/*.log"; exit 1
}
wait_for http://localhost:5100/health
wait_for http://localhost:5200/health
echo "API and Agent are up. Starting the web UI on :4200 ..."
echo "Login: dispatcher / Demo123!   Send an event (new terminal): bash scripts/send-event.sh"
echo "Press Ctrl+C to stop everything."

cd web
npx ng serve --configuration codespaces
