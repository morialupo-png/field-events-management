#!/usr/bin/env bash
# Loads the demo events through the Agent (see seed-demo.mjs). Run while the system is up,
# e.g. after `bash scripts/run-demo.sh` in another terminal.
# With the HTTPS profiles (dotnet run, ports 7100/7200), pass:
#   API_URL=https://localhost:7100 AGENT_URL=https://localhost:7200 NODE_TLS_REJECT_UNAUTHORIZED=0 bash scripts/seed-demo.sh
set -euo pipefail
cd "$(dirname "$0")"
node seed-demo.mjs
