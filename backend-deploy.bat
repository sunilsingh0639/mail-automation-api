@echo off
setlocal
cd /d "%~dp0"
set "SERVER=root@200.234.45.234"
set "BASE=/var/www/careermailer"
set "ID="
for /f %%i in ('powershell -NoProfile -Command "[guid]::NewGuid().ToString('N')"') do set "ID=%%i"
if not defined ID goto failed
set "OUT=%TEMP%\careermailer-backend-%ID%"
echo Building backend...
dotnet publish mail-automation.csproj -c Release -r linux-x64 --self-contained false -o "%OUT%"
if errorlevel 1 goto failed
if not exist "%OUT%\mail-automation.dll" goto failed
if exist "%OUT%\appsettings.Development.json" del "%OUT%\appsettings.Development.json"
echo Uploading staging release...
ssh %SERVER% "mkdir %BASE%/backend-stage-%ID%"
if errorlevel 1 goto failed
scp -r "%OUT%\*" %SERVER%:%BASE%/backend-stage-%ID%/
if errorlevel 1 goto failed
echo Activating release...
ssh %SERVER% "flock -n %BASE%/.backend-deploy.lock bash -c 'set -eu; base=/var/www/careermailer; stage=$base/backend-stage-%ID%; live=$base/backend; backup=$base/backups/backend-%ID%; test -s $stage/mail-automation.dll; test -d $live; test ! -e $backup; test ! -e $stage/App_Data; ln -s $base/uploads $stage/App_Data; sudo -u careermailer test -w $stage/App_Data;  systemctl stop careermailer-api;  if ! mv $live $backup; then systemctl start careermailer-api; exit 1; fi; if ! mv $stage $live; then mv $backup $live; systemctl start careermailer-api; exit 1; fi; ok=0; if systemctl start careermailer-api && true; then for i in $(seq 1 20); do if curl -fsS --resolve tatatech.tech:443:127.0.0.1 https://tatatech.tech/api/auth/session | grep -q authenticated; then ok=1; break; fi; sleep 2; done; fi; if [ $ok = 0 ]; then systemctl stop careermailer-api || true; mv $live $stage; mv $backup $live; systemctl start careermailer-api; exit 1; fi; echo Deployment-successful'"
if errorlevel 1 goto failed
echo Deployment successful: https://tatatech.tech
pause
exit /b 0
:failed
echo Deployment failed. Check logs and staging release before retrying.
pause
exit /b 1
