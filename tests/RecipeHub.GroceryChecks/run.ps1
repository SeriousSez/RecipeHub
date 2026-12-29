param([switch]$Serve, [switch]$Collections, [switch]$Studio, [switch]$Automation, [switch]$Preferences, [switch]$Net10)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Automation -or $Preferences) {
    $frontend = (Resolve-Path "$PSScriptRoot/../../RecipeHub").Path
    npm --prefix $frontend run build-assistant
    if ($LASTEXITCODE) { throw 'Worker build failed' }
    if ($Preferences) {
        npm --prefix $frontend run build-prod
        if ($LASTEXITCODE) { throw 'Frontend build failed' }
    }
    $env:FIXTURE_NODE = (Get-Command node).Source
    $env:FIXTURE_WORKER = (Resolve-Path "$PSScriptRoot/../../.build/assistant/assistant/worker.js").Path
}
$target = if ($Net10) { 'net10.0' } else { 'net8.0' }
dotnet build $PSScriptRoot -c Release "-p:PilotNet10=$($Net10.IsPresent)" -p:NuGetAudit=false -v:q
if ($LASTEXITCODE) { throw 'Fixture build failed' }
$env:SHOP_SQL = Join-Path (New-Item -ItemType Directory -Force "$PSScriptRoot/../../artifacts") "upgrade.sql"
$env:MYSQL_PASSWORD = [guid]::NewGuid().ToString('N')
$env:MYSQL_ROOT_PASSWORD = [guid]::NewGuid().ToString('N')
$id = docker run --pull=never --rm -d --tmpfs /var/lib/mysql -e MYSQL_ROOT_PASSWORD -e MYSQL_DATABASE=shopping_fixture -e MYSQL_USER=fixture -e MYSQL_PASSWORD -p 127.0.0.1::3306 mysql:8.4
if ($LASTEXITCODE -or $id -notmatch '^[a-f0-9]{64}$') { throw 'Expected an isolated MySQL 8.4 container' }
try {
    $env:SHOP_PORT = (docker port $id 3306/tcp).Split(':')[-1]
    for ($i = 0; $i -lt 60; $i++) {
        docker exec $id mysqladmin ping --host=127.0.0.1 --silent 2>$null | Out-Null
        if (!$LASTEXITCODE) { break }
        Start-Sleep 1
    }
    if ($LASTEXITCODE) { throw 'The disposable MySQL instance did not become ready' }
    if ($Preferences) {
        $env:FIXTURE_SIGNER = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
        Copy-Item "$PSScriptRoot/../../.build/assistant/planner.js" "$PSScriptRoot/bin/Release/$target/planner.js" -Force
        foreach ($stage in 'setup','nav','restart','noemail','sunday','flex','desktop','summer') {
            # Fresh worker process for every stage, same private MySQL instance and signing key.
            dotnet "$PSScriptRoot/bin/Release/$target/RecipeHub.GroceryChecks.dll" --preferences-fixture $stage
            if ($LASTEXITCODE) { throw "Assistant fixture failed in $stage" }
        }
        return
    }
    $options = @()
    if ($Serve) { $options += '--serve' }
    if ($Collections -or $Studio) { $options += '--collections' }
    if ($Studio) { $options += '--studio' }
    $stop = Join-Path $PSScriptRoot "bin/Release/$target/stop.fixture"
    if (Test-Path -LiteralPath $stop) { Remove-Item -LiteralPath $stop }
    if ($Automation) { $options = @('--automation') + @($options | Where-Object { $_ }) }
    dotnet "$PSScriptRoot/bin/Release/$target/RecipeHub.GroceryChecks.dll" @options
    if ($LASTEXITCODE) { throw 'MySQL/API checks failed' }
    if (!$Serve) {
        $rehearsal = @'
set -eu
export MYSQL_PWD="$MYSQL_ROOT_PASSWORD"
mysql -uroot -e 'CREATE DATABASE rehearsal'
mysqldump -uroot --no-tablespaces --single-transaction --set-gtid-purged=OFF shopping_fixture > /tmp/fixture.sql
mysql -uroot rehearsal < /tmp/fixture.sql
for db in shopping_fixture rehearsal; do
    mysqldump -uroot --no-tablespaces --no-create-info --skip-comments --order-by-primary --set-gtid-purged=OFF "$db" > "/tmp/$db.data"
done
test "$(sha256sum < /tmp/shopping_fixture.data)" = "$(sha256sum < /tmp/rehearsal.data)"
'@
        docker exec $id sh -c ($rehearsal.Replace("`r",""))
        if ($LASTEXITCODE) {throw 'Restore comparison failed'}
        Write-Output 'PASS logical backup, restore and ordered data equality in second database'
    }
} finally {
    docker stop $id | Out-Null
    if ($Preferences) { $env:FIXTURE_SIGNER = $null }
    $env:MYSQL_PASSWORD = $null
    $env:MYSQL_ROOT_PASSWORD = $null
}
