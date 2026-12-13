$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
foreach ($command in 'dotnet','docker') {
    if (-not (Get-Command $command -ErrorAction SilentlyContinue)) {
        throw 'Install .NET 10 SDK and Docker Desktop, then start Docker Desktop.'
    }
}
foreach ($port in 5116,8085) {
    if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
        throw "Port $port is already in use. Close the previous server before starting."
    }
}
dotnet build GlobalSuccess.slnx
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
docker compose up -d --wait
if ($LASTEXITCODE -ne 0) { throw 'Could not start MariaDB or Mailpit.' }

$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$env:JwtSettings__SecretKey = [Convert]::ToBase64String($bytes)
$env:ConnectionStrings__DefaultConnection = 'Server=127.0.0.1;Port=3307;Database=nt106;User ID=demo;Password=localdemo;SslMode=None'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:LocalMailpit = 'true'
$servers = @()
try {
    foreach ($project in 'GlobalSuccess.Api','GlobalSuccess.SocketServer') {
        $servers += Start-Process dotnet -WorkingDirectory (Join-Path $PSScriptRoot $project) -ArgumentList "bin/Debug/net10.0/$project.dll" -PassThru
    }
    Remove-Item Env:JwtSettings__SecretKey, Env:ConnectionStrings__DefaultConnection
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        if ($servers[0].HasExited -or $servers[1].HasExited) { throw 'A server exited unexpectedly.' }
        try {
            $null = Invoke-RestMethod -Uri 'http://127.0.0.1:5116/' -TimeoutSec 2
            if (Get-NetTCPConnection -LocalPort 8085 -State Listen -ErrorAction SilentlyContinue) {
                $ready = $true
                break
            }
        } catch { }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'API or Socket Server failed to start.' }
    Write-Host 'Local OTP inbox: http://127.0.0.1:8025'
    Write-Host 'Close the desktop app to stop both servers.'
    Start-Process '.\GlobalSuccess.Desktop\bin\Debug\net10.0-windows\GlobalSuccess.Desktop.exe' -Wait
} finally {
    foreach ($server in $servers) {
        if (-not $server.HasExited) { $server.Kill() }
    }
    docker compose stop
}
