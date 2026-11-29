param(
    [Parameter(Mandatory)][ValidateSet('bazaar', 'myket')][string]$Store,
    [Parameter(Mandatory)][ValidateSet('bazaar', 'myket', 'none')][string]$Billing,
    [Parameter(Mandatory)][string]$Artifact,
    [Parameter(Mandatory)][string]$AndroidTools
)

$ErrorActionPreference = 'Stop'
$artifactPath = (Resolve-Path -LiteralPath $Artifact).Path
$tools = Get-ChildItem -Directory -LiteralPath (Join-Path $AndroidTools 'SDK/build-tools') |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'dexdump.exe') } |
    Sort-Object Name -Descending | Select-Object -First 1
if (!$tools) { throw 'Unity Android Build Support does not contain dexdump.exe.' }

$archive = [IO.Compression.ZipFile]::OpenRead($artifactPath)
$tempDex = [IO.Path]::GetTempFileName()
$hasBazaarBridge = $false
$hasPoolakey = $false
$hasMyketBridge = $false
$hasMyketSdk = $false
try {
    $entries = @($archive.Entries | Where-Object FullName -Match '^(?:[^/]+/dex/)?classes\d*\.dex$')
    if ($entries.Count -eq 0) { throw "No Android DEX code found in $artifactPath." }
    foreach ($entry in $entries) {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $tempDex, $true)
        $classes = & (Join-Path $tools.FullName 'dexdump.exe') $tempDex | Select-String 'Class descriptor'
        if ($LASTEXITCODE -ne 0) { throw "Could not inspect $($entry.FullName)." }
        $hasBazaarBridge = $hasBazaarBridge -or [bool]($classes -cmatch 'Lcom/farsitel/bazaar/PoolakeyBridge;')
        $hasPoolakey = $hasPoolakey -or [bool]($classes -cmatch 'Lir/cafebazaar/poolakey/')
        $hasMyketBridge = $hasMyketBridge -or [bool]($classes -cmatch 'Lir/myket/billingclient/MyketIABPlugin;')
        $hasMyketSdk = $hasMyketSdk -or [bool]($classes -cmatch 'Lir/myket/billingclient/')
    }
} finally {
    $archive.Dispose()
    Remove-Item -LiteralPath $tempDex -Force
}

$bazaar = $Billing -eq 'bazaar'
$myket = $Billing -eq 'myket'
if (($Billing -ne 'none' -and $Billing -ne $Store) -or
    ($hasBazaarBridge -ne $bazaar) -or ($hasPoolakey -ne $bazaar) -or
    ($hasMyketBridge -ne $myket) -or ($hasMyketSdk -ne $myket)) {
    throw "$Store artifact contains unexpected billing SDK classes."
}

if ([IO.Path]::GetExtension($artifactPath) -eq '.apk') {
    & (Join-Path $tools.FullName 'apksigner.bat') verify $artifactPath
    if ($LASTEXITCODE -ne 0) { throw 'The APK signature failed verification.' }
    $manifest = & (Join-Path $tools.FullName 'aapt.exe') dump xmltree $artifactPath AndroidManifest.xml
} else {
    $signature = & (Join-Path $AndroidTools 'OpenJDK/bin/jarsigner.exe') '-J-Duser.language=en' -verify $artifactPath
    if ($LASTEXITCODE -ne 0 -or !($signature -match '^jar verified\.$')) {
        throw 'The AAB signature failed verification.'
    }
    $bundletool = Get-ChildItem -LiteralPath (Join-Path $AndroidTools 'Tools') -Filter 'bundletool-all-*.jar' |
        Select-Object -First 1
    if (!$bundletool) { throw 'Unity Android Build Support must include bundletool.' }
    $manifest = & (Join-Path $AndroidTools 'OpenJDK/bin/java.exe') -jar $bundletool.FullName dump manifest "--bundle=$artifactPath" --module=base
}
if ($LASTEXITCODE -ne 0) { throw 'Could not read the packaged Android manifest.' }

$bazaarPermission = [bool]($manifest -cmatch 'com\.farsitel\.bazaar\.permission\.PAY_THROUGH_BAZAAR')
$myketPermission = [bool]($manifest -cmatch 'ir\.mservices\.market\.BILLING')
if ($bazaarPermission -ne $bazaar -or $myketPermission -ne $myket) {
    throw "$Store artifact contains unexpected billing permissions."
}

Write-Output "$Store artifact billing SDK and permissions verified."
