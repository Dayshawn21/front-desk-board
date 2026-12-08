# Deploys the API to Azure App Service on the Free (F1) tier: one Linux web
# app running .NET 10, with SQLite as its database. No database server, load
# balancer or public IP to pay for, so it costs nothing.
#
#   cd backend
#   ./deploy/azure/deploy.ps1
#
# Needs the Azure CLI signed in (`az login`) and the .NET 10 SDK. Safe to run
# again: it keeps what exists and ships a freshly built API.
# Remove it all with ./deploy/azure/teardown.ps1.
#
# What the Free tier means for the demo:
# - The app sleeps after about 20 idle minutes; the next request wakes it
#   (several seconds). The board shows "Waking up the server…" meanwhile.
# - 60 CPU minutes a day: plenty for demos, not for load.
# - The database is a SQLite file on the app's local disk (/tmp). A restart
#   or redeploy starts it again from the seed, like Reset demo data.
#   (/home survives restarts but is a network share, where SQLite's file
#   locking isn't reliable.)

param(
    # New free subscriptions can have a Free (F1) quota of 0 in some regions
    # ("Operation cannot be completed without additional quota"). In Dec 2026
    # eastus, eastus2, westus2 and centralus were 0 for this account;
    # westus3 worked. Pass another -Location if yours differs.
    [string]$Location = 'westus3',
    # The sites that may call the API from a browser (CORS): the C# demo on
    # Vercel (the main demo uses the in-browser mock). Local dev is added below.
    [string[]]$SiteOrigins = @('https://front-desk-board-csharp.vercel.app')
)

. "$PSScriptRoot/common.ps1"

$app = Get-AppName
Write-Step "Subscription $(Az account show --query name --output tsv), app $app, $Location"

# A new subscription has to turn on App Service before it can create one.
if ((Az provider show --namespace Microsoft.Web --query registrationState --output tsv) -ne 'Registered') {
    Write-Step 'Registering App Service (Microsoft.Web) on this subscription (a minute or two)'
    Az provider register --namespace Microsoft.Web --wait --output none
}

# ── Resource group and the free plan ──
if ((Az group exists --name $ResourceGroup) -ne 'true') {
    Write-Step "Creating resource group $ResourceGroup"
    Az group create --name $ResourceGroup --location $Location --tags $TagValue --output none
}
$plan = Az appservice plan list --resource-group $ResourceGroup --query "[?name=='$PlanName'].name | [0]" --output tsv
if (-not $plan) {
    Write-Step "Creating the Free (F1) Linux plan $PlanName"
    Az appservice plan create --name $PlanName --resource-group $ResourceGroup --location $Location `
        --sku F1 --is-linux --tags $TagValue --output none
}

# ── The web app ──
$existing = Az webapp list --resource-group $ResourceGroup --query "[?name=='$app'].name | [0]" --output tsv
if (-not $existing) {
    Write-Step "Creating web app $app (.NET 10)"
    Az webapp create --name $app --resource-group $ResourceGroup --plan $PlanName `
        --runtime 'DOTNETCORE:10.0' --tags $TagValue --output none
}
Az webapp update --name $app --resource-group $ResourceGroup --https-only true --output none
Az webapp config set --name $app --resource-group $ResourceGroup `
    --startup-file 'dotnet FrontDesk.Api.dll' --ftps-state Disabled --output none

Write-Step 'Setting the API configuration'
$origins = @($SiteOrigins) + 'http://localhost:5173'
$corsSettings = for ($i = 0; $i -lt $origins.Count; $i++) { "Cors__Origins__$i=$($origins[$i])" }
Az webapp config appsettings set --name $app --resource-group $ResourceGroup --output none --settings `
    'Database__Provider=Sqlite' `
    'ConnectionStrings__FrontDesk=Data Source=/tmp/frontdesk.db' `
    'Auth__Mode=Demo' `
    'Demo__AllowSignIn=true' `
    'Demo__AllowReset=true' `
    'ASPNETCORE_FORWARDEDHEADERS_ENABLED=true' `
    'SCM_DO_BUILD_DURING_DEPLOYMENT=false' `
    @corsSettings
# Drop origins left over from an earlier run with more of them.
$stale = @(Az webapp config appsettings list --name $app --resource-group $ResourceGroup --query "[?starts_with(name, 'Cors__Origins__')].name" --output tsv) |
    Where-Object { $_ -and [int]($_ -replace 'Cors__Origins__', '') -ge $origins.Count }
if ($stale) { Az webapp config appsettings delete --name $app --resource-group $ResourceGroup --setting-names @stale --output none }

# ── Build and ship ──
$commit = (git rev-parse --short HEAD).Trim()
Write-Step "Building the API ($commit)"
$out = Join-Path ([IO.Path]::GetTempPath()) "front-desk-api-$commit"
$zip = "$out.zip"
Remove-Item $out, $zip -Recurse -Force -ErrorAction SilentlyContinue
# linux-x64 only: App Service's Linux workers, and it leaves out SQLite's
# native builds for every other platform.
dotnet publish "$PSScriptRoot/../../src/FrontDesk.Api" --configuration Release --runtime linux-x64 `
    --self-contained false --output $out --nologo -v quiet
if ($LASTEXITCODE) { throw 'dotnet publish failed' }

# Zip it with forward slashes. Windows PowerShell's Compress-Archive and
# ZipFile.CreateFromDirectory both write backslashes, which Linux reads as
# part of a file name, not as folders, so the deploy fails.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    $root = (Resolve-Path $out).Path.TrimEnd('\') + '\'
    foreach ($file in Get-ChildItem $out -Recurse -File) {
        $entry = $file.FullName.Substring($root.Length).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry)
    }
} finally { $archive.Dispose() }

Write-Step 'Deploying (a minute or two)'
Az webapp deploy --name $app --resource-group $ResourceGroup --src-path $zip --type zip --output none
Remove-Item $out, $zip -Recurse -Force

# ── Wait for it to answer ──
$url = "https://$(Az webapp show --name $app --resource-group $ResourceGroup --query defaultHostName --output tsv)"
Write-Step 'Waiting for /health'
$healthy = $false
foreach ($try in 1..30) {
    try {
        if ((Invoke-WebRequest "$url/health" -UseBasicParsing -TimeoutSec 30).StatusCode -eq 200) { $healthy = $true; break }
    } catch { Start-Sleep -Seconds 10 }
}
if (-not $healthy) { throw "$url/health didn't answer. Logs: az webapp log tail --name $app --resource-group $ResourceGroup" }

Write-Step "Done: $url"
Write-Host "Point the board at it with VITE_API_URL=$url"
