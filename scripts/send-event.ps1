# Simulates an external source (sensor gateway) reporting an event to the Agent.
param([string]$ExternalId = "WL-$(Get-Random)")
$body = @{
  externalId = $ExternalId; title = "נזילת מים ברחוב יפו 23"; description = "חיישן לחץ זיהה ירידה חדה"
  latitude = 31.7834; longitude = 35.2166; priority = "Critical"
} | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "https://localhost:7200/sources/sensor-gateway/events" `
  -Headers @{ "X-Source-Key" = "dev-source-key-sensor" } -ContentType "application/json; charset=utf-8" -Body $body
