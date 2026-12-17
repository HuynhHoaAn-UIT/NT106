@echo off
setlocal
cd /d "%~dp0"
set "NT106_SERVER="
set /p NT106_SERVER=<deploy\server-ip.txt
if not defined NT106_SERVER goto fail
where dotnet >nul 2>&1 || goto fail
dotnet build GlobalSuccess.Desktop\GlobalSuccess.Desktop.csproj -c Release --nologo || goto fail
curl.exe --noproxy "*" --fail --silent --show-error --max-time 12 "https://%NT106_SERVER%/health/ready" >nul || goto offline
start "" "GlobalSuccess.Desktop\bin\Release\net10.0-windows\GlobalSuccess.Desktop.exe"
exit /b 0
:offline
echo Khong ket noi duoc may chu NT106. Kiem tra mang hoac lien he quan tri vien.
pause
exit /b 1
:fail
echo Kiem tra .NET 10 SDK va thu muc du an.
pause
exit /b 1
