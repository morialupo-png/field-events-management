#!/usr/bin/env bash
# Simulates an external source (sensor gateway) reporting an event to the Agent.
# Uses the HTTPS port by default; when the demo was started with scripts/run-demo.sh (Codespaces), the HTTP one.
EXT_ID=${1:-"WL-$RANDOM"}
if [ -z "${AGENT_URL:-}" ]; then
  if curl -sf http://localhost:5200/health > /dev/null 2>&1; then AGENT_URL=http://localhost:5200; else AGENT_URL=https://localhost:7200; fi
fi
curl -sk -X POST "$AGENT_URL/sources/sensor-gateway/events" \
  -H "Content-Type: application/json" \
  -H "X-Source-Key: dev-source-key-sensor" \
  -d "{\"externalId\":\"$EXT_ID\",\"title\":\"נזילת מים ברחוב יפו 23\",\"description\":\"חיישן לחץ זיהה ירידה חדה\",\"latitude\":31.7834,\"longitude\":35.2166,\"priority\":\"Critical\"}"
echo
