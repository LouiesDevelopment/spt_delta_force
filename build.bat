@echo off
setlocal
cd /d "%~dp0"
set "SPT=%~1"
if "%SPT%"=="" set /p "SPT=SPT folder (the one with EscapeFromTarkov.exe): "
set "SPT=%SPT:"=%"
set "PRE="
set "SRV="
for /r "%SPT%\BepInEx\patchers" %%f in (MoreBotsPrepatch*.dll) do set "PRE=%%f"
for /r "%SPT%\SPT_Runtime\user\mods" %%f in (MoreBotsServer*.dll) do set "SRV=%%f"
if not defined PRE echo MoreBotsPrepatch.dll not found. Is MoreBotsAPI installed? & goto fail
if not defined SRV echo MoreBotsServer.dll not found. Is MoreBotsAPI installed? & goto fail

dotnet build Prepatch -c Release -o bin\pre -p:SPTPath="%SPT%" -p:PrepatchDll="%PRE%" || goto fail
dotnet build Server -c Release -o bin\srv -p:ServerDll="%SRV%" || goto fail

set "M=out\SPT_Runtime\user\mods\DeltaForce"
set "P=out\BepInEx\patchers\DeltaForce"
if exist out rmdir /s /q out
mkdir "%M%" "%P%"
copy bin\srv\DeltaForce.Server.dll "%M%\" >nul
xcopy Server\db "%M%\db\" /e /i /q >nul
copy bin\pre\DeltaForce.Prepatch.dll "%P%\" >nul
echo.
echo Done. Copy the contents of the "out" folder into your SPT folder.
pause
exit /b 0
:fail
echo BUILD FAILED - copy the text above.
pause
exit /b 1
