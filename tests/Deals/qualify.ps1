# Explicit live, read-only qualification. Use only development credentials, never print keys or headers.
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$dir = New-Item -ItemType Directory -Force "$root/artifacts/DEALS1/qualification"
$config = Get-Content -Raw "$root/RecipeHub.Api/appsettings.Development.local.json" | ConvertFrom-Json
$run = [datetime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
function Measure-ProviderRead($name,$url,$provider='',$body='') {
    $headers = @{}
    if ($provider) {
        $key = $config.$provider.ApiKey
        if (!$key) { return }
        $headers.Authorization = "Bearer $key"
    }
    $options = @{}
    if ($body) { $options = @{Method='Post';Body=$body;ContentType='application/json'} }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $code = 0
    try {
        $r = Invoke-WebRequest -Uri $url @options -Headers $headers -TimeoutSec 15 -MaximumRedirection 0 -SkipHttpErrorCheck -UserAgent 'RecipeHub/1.0 (qualification)'
        $watch.Stop()
        $code = [int]$r.StatusCode
        if ($code -eq 200 -and $r.Headers.'Content-Type' -match 'json') {
            [IO.File]::WriteAllText("$dir/$name.json",[string]$r.Content)
        }
    } catch { $watch.Stop() }
    [pscustomobject]@{sample=$name;status=$code;ms=$watch.ElapsedMilliseconds;utc=[datetime]::UtcNow.ToString('o')} |
        Export-Csv "$dir/readings-$run.csv" -Append
    "$name $code $($watch.ElapsedMilliseconds) ms"
}
$catalog='https://api.shelfatlas.com/api/v1/public/catalog'
$geo='lat=55.396&lng=10.389&radius_km=10'
Measure-ProviderRead stores "$catalog/stores?$geo&limit=500" ShelfAtlas
Measure-ProviderRead filters 'https://madpris.gratis.dk/api/filters'
$terms='kyllingebryst','hakket oksekød','æg','kartofler','hytteost','skyr','mælk','havregryn','rugbrød','bananer','æbler','grøntsagsblanding','kikærter','kidneybønner','ris','pasta'
foreach ($term in $terms) {
    $q=[uri]::EscapeDataString($term)
    Measure-ProviderRead "atlas-$term" "$catalog/offers/search?q=$q&order=relevance&$geo" ShelfAtlas
    Measure-ProviderRead "mad-$term" "https://madpris.gratis.dk/api/merged-products?q=$q&page=1"
    Start-Sleep -Milliseconds 500
}
Measure-ProviderRead primat 'https://primat.nu/api/v3/stores/resolve?lat=59.33&lon=18.07' Primat
Measure-ProviderRead primatMilk 'https://primat.nu/api/v3/products?q=mj%C3%B6lk&limit=3' Primat
Measure-ProviderRead kassal 'https://kassal.app/api/v1/physical-stores?lat=59.91&lng=10.75&km=10&size=100' Kassalapp
Measure-ProviderRead kassalMilk 'https://kassal.app/api/v1/products?search=melk&size=10&unique=1' Kassalapp
Measure-ProviderRead openprices "https://prices.openfoodfacts.org/api/v1/prices?lat=59.44&lon=24.75&radius_km=10&product_name=piim&date__gte=$([datetime]::UtcNow.AddYears(-1).ToString('yyyy-MM-dd'))&order_by=-date&size=100"
Measure-ProviderRead market 'https://api.marketfiyati.org.tr/api/v2/search' '' '{"keywords":"süt","pages":0,"size":24,"latitude":41.01,"longitude":28.98,"distance":10}'
Measure-ProviderRead 'mad-frilandsæg' 'https://madpris.gratis.dk/api/merged-products?q=frilands%C3%A6g&page=1'
Measure-ProviderRead postcode 'https://photon.komoot.io/api/?q=5000&countrycode=dk&limit=5'
Measure-ProviderRead city 'https://photon.komoot.io/api/?q=Odense&countrycode=dk&limit=5'
Measure-ProviderRead address 'https://photon.komoot.io/api/?q=Flakhaven%202%205000&countrycode=dk&limit=5'
