#!/usr/bin/env bash
# Simulates an external source (sensor gateway) reporting an event to the Agent.
EXT_ID=${1:-"WL-$RANDOM"}
curl -sk -X POST https://localhost:7200/sources/sensor-gateway/events \
  -H "Content-Type: application/json" \
  -H "X-Source-Key: dev-source-key-sensor" \
  -d "{\"externalId\":\"$EXT_ID\",\"title\":\"נזילת מים ברחוב יפו 23\",\"description\":\"חיישן לחץ זיהה ירידה חדה\",\"latitude\":31.7834,\"longitude\":35.2166,\"priority\":\"Critical\"}"
echo
