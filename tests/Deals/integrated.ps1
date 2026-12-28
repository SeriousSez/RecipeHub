# Requires the disposable local grocery host with DEALS_LOCAL_CATALOG=1.
# This is a live read, using the configured development quota.
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$dir = New-Item -ItemType Directory -Force "$root/artifacts/DEALS1/qualification"
$body = @{
    latitude = 55.396
    longitude = 10.389
    radiusKm = 10
    ingredientNames = @(
        'Chicken breast', 'Lean minced beef', 'Eggs', 'Potatoes', 'Cottage cheese', 'Skyr',
        'Milk', 'Oats', 'Rye bread', 'Bananas', 'Apples', 'Frozen mixed vegetables',
        'Canned chickpeas', 'Kidney beans', 'Rice', 'Pasta'
    )
} | ConvertTo-Json
$watch = [Diagnostics.Stopwatch]::StartNew()
$result = Invoke-RestMethod 'http://localhost:55843/grocery/nearbyoffers' -Method Post `
    -ContentType 'application/json' -Body $body -TimeoutSec 60
$watch.Stop()
$watch.ElapsedMilliseconds | Tee-Object "$dir/ms.txt"
$result.providers | Format-Table
$result | ConvertTo-Json -Depth 10 | Set-Content "$dir/integrated.json" -Encoding utf8NoBOM
