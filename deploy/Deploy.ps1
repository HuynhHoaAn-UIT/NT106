param(
    [string]$KeyFile = 'D:\db.pem',
    [string]$Admin = 'azureuser',
    [switch]$AgreeLetsEncryptTos
)
$ErrorActionPreference = 'Stop'
if (!$AgreeLetsEncryptTos) { throw 'Read https://letsencrypt.org/repository/ and use -AgreeLetsEncryptTos only if you accept.' }
Set-Location (Split-Path $PSScriptRoot)
$ip = (Get-Content deploy/server-ip.txt -Raw).Trim()
if ($ip -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $Admin -notmatch '^[a-z_][a-z0-9_-]*$') { throw 'Invalid target' }
$target = "$Admin@$ip"
$key = (Resolve-Path -LiteralPath $KeyFile).Path
$sshArgs = @('-i',$key,'-o','IdentitiesOnly=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=15')
& ssh @sshArgs $target 'sudo -n true && test "$(uname -m)" = x86_64'
if ($LASTEXITCODE) { throw 'Check SSH host key, sudo and x86_64 Ubuntu VM.' }

$lines = dotnet user-secrets list --project GlobalSuccess.Api
if ($LASTEXITCODE) { throw 'Cannot read local User Secrets' }
function Read-Setting([string]$name) {
    $prefix = "$name = "
    foreach ($line in $lines) {
        if ($line.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -and $line.Length -gt $prefix.Length) {
            return $line.Substring($prefix.Length)
        }
    }
    throw "Missing User Secrets: $name"
}
$db = New-Object System.Data.Common.DbConnectionStringBuilder
try { $db.set_ConnectionString((Read-Setting 'ConnectionStrings:DefaultConnection')) }
catch { throw 'Check ConnectionStrings:DefaultConnection' }
$servers = @(@('server','host','data source','address','addr','network address') | Where-Object { $db.ContainsKey($_) })
if ($servers.Count -ne 1 -or $db[$servers[0]] -ne $ip -or
    ($db['database'] -ne 'globalsuccess_db' -and $db['initial catalog'] -ne 'globalsuccess_db')) {
    throw 'Verify server-ip.txt and database before transferring credentials.'
}
$db[$servers[0]] = '127.0.0.1'
$db['port'] = '3306'
$settings = @{
    ConnectionStrings = @{DefaultConnection = $db.get_ConnectionString()}
    AzureEmail = @{ConnectionString = (Read-Setting 'AzureEmail:ConnectionString'); SenderAddress = (Read-Setting 'AzureEmail:SenderAddress')}
} | ConvertTo-Json -Compress
$id = [Guid]::NewGuid().ToString('N')
$tmp = Join-Path ([IO.Path]::GetTempPath()) "nt106-$id"
$remote = "/tmp/nt106-$id"
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    foreach ($app in 'Api','SocketServer') {
        dotnet publish "GlobalSuccess.$app" -c Release -r linux-x64 --self-contained true -o "$tmp\$app"
        if ($LASTEXITCODE) { throw "Publish failed: $app" }
    }
    # Do not package developer uploads or machine-specific overrides.
    foreach ($item in 'Api\wwwroot\uploads','Api\appsettings.Development.json','Api\appsettings.Production.json','Api\appsettings.Local.json') {
        $path = Join-Path $tmp $item
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
    Copy-Item deploy/install.sh,GlobalSuccess.Api/Database/CommunityPosts.sql -Destination $tmp
    tar.exe -C $tmp -czf "$tmp\release.tar.gz" Api SocketServer install.sh CommunityPosts.sql
    if ($LASTEXITCODE) { throw 'Could not package binaries' }
    & ssh @sshArgs $target "mkdir -m 700 $remote"
    if ($LASTEXITCODE) { throw 'Could not create deployment directory' }
    & scp @sshArgs "$tmp\release.tar.gz" "${target}:$remote/"
    if ($LASTEXITCODE) { throw 'Upload failed' }
    # Pass configuration via SSH stdin only, never in command arguments or the release archive.
    [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($settings)) |
        & ssh @sshArgs $target "set -e; cd $remote; umask 077; tr -d '\r\n' | base64 -d > settings.json; tar xzf release.tar.gz; sed -i 's/\r$//' install.sh; sudo -n bash install.sh $ip"
    if ($LASTEXITCODE) { throw 'VM setup failed. Check the error above.' }
    Invoke-RestMethod "https://$ip/health/ready" -TimeoutSec 15 | Out-Null
    if (!(Test-NetConnection $ip -Port 8443 -InformationLevel Quiet)) { throw 'Check NSG TCP 8443' }
    Write-Host 'API ready and TCP 8443 reachable. Run Start.cmd on Windows.' -ForegroundColor Green
} finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force
    & ssh @sshArgs $target "rm -rf -- $remote"
}
