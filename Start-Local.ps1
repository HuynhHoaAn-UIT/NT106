param([switch]$SaveSettings, [ValidateRange(1,2)][int]$Clients = 1)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$file = Join-Path $PSScriptRoot 'appsettings.Local.json'
$keys = 'ConnectionStrings:DefaultConnection','JwtSettings:SecretKey','AzureEmail:ConnectionString','AzureEmail:SenderAddress'
if ($SaveSettings -or !(Test-Path -LiteralPath $file)) {
    $lines = dotnet user-secrets list --project GlobalSuccess.Api
    if ($LASTEXITCODE) { throw 'Cannot read User Secrets.' }
    $settings = @{}
    foreach ($name in $keys) {
        $prefix = "$name = "
        foreach ($line in $lines) {
            if ($line.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) {
                $settings[$name] = $line.Substring($prefix.Length)
            }
        }
    }
} else {
    try { $settings = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { throw 'Invalid appsettings.Local.json' }
}
foreach ($name in $keys) {
    if ([string]::IsNullOrWhiteSpace($settings.$name)) {
        throw "Missing $name. Configure User Secrets or put appsettings.Local.json beside Start.cmd."
    }
}
if ([Text.Encoding]::UTF8.GetByteCount($settings.'JwtSettings:SecretKey') -lt 32) { throw 'JWT key too short.' }
if ($SaveSettings) {
    if (Test-Path -LiteralPath $file) { throw 'appsettings.Local.json already exists. Run Start.cmd without -SaveSettings.' }
    $settings | ConvertTo-Json | Out-File -LiteralPath $file -Encoding utf8 -NoClobber
    Write-Host 'Saved appsettings.Local.json on this PC only. Keep this file private.'
}

foreach ($port in 5116,8085) {
    if (Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue) {
        throw "Port $port in use. Close the previous servers first."
    }
}
dotnet build GlobalSuccess.slnx --nologo
if ($LASTEXITCODE) { throw 'Build failed.' }

function Start-LocalServer([string]$project,[int]$port,[string[]]$names) {
    $dir = Join-Path $PSScriptRoot $project
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = Join-Path $dir "bin\Debug\net10.0\$project.exe"
    $info.WorkingDirectory = $dir
    $info.UseShellExecute = $false
    $info.EnvironmentVariables['ASPNETCORE_ENVIRONMENT'] = 'Production'
    foreach ($name in $names) {
        $info.EnvironmentVariables[$name.Replace(':','__')] = $settings.$name
    }
    $proc = [System.Diagnostics.Process]::Start($info)
    for ($i=0; $i -lt 45; $i++) {
        if ($proc.HasExited) { throw "$project stopped." }
        if (Get-NetTCPConnection -State Listen -LocalPort $port -OwningProcess $proc.Id -ErrorAction SilentlyContinue) { return $proc }
        Start-Sleep -Milliseconds 500
    }
    if (!$proc.HasExited) { $proc.Kill() }
    throw "$project did not start."
}
$api = $chat = $null
try {
    $api = Start-LocalServer 'GlobalSuccess.Api' 5116 $keys
    $chat = Start-LocalServer 'GlobalSuccess.SocketServer' 8085 @('JwtSettings:SecretKey')
    for ($i=0; $i -lt $Clients; $i++) {
        Start-Process '.\GlobalSuccess.Desktop\bin\Debug\net10.0-windows\GlobalSuccess.Desktop.exe'
    }
    Write-Host 'Local servers started. Keep this window open.'
    Read-Host 'Press Enter to stop both servers' | Out-Null
} finally {
    foreach ($proc in $chat,$api) {
        if ($proc -and !$proc.HasExited) { $proc.Kill() }
    }
}
