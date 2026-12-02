#!/usr/bin/env bash
# Runs once when the Codespace is created: restores .NET packages and npm dependencies,
# so that `scripts/run-demo.sh` starts fast.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet restore FieldEvents.sln
dotnet build FieldEvents.sln -c Debug --no-restore -v q
(cd web && npm ci --no-audit --no-fund)
echo "Setup done. Run: bash scripts/run-demo.sh"
