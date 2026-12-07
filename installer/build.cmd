@echo off
rem Builds dist\DcsFront-Setup.exe: app without a .NET prerequisite (self-contained) + Inno Setup. Installs nothing.
cd /d "%~dp0.."
if exist tmp\sc rmdir /s /q tmp\sc
dotnet publish src\DcsFront -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o tmp\sc || exit /b 1
rem Splash Damage (third-party script, unlicensed, not in the repo): local builds only; "build.cmd public" (release) leaves it out
if /i not "%~1"=="public" if exist "%LOCALAPPDATA%\DcsFront\scripts\Splash_Damage*.lua" (mkdir tmp\sc\scripts & copy /y "%LOCALAPPDATA%\DcsFront\scripts\Splash_Damage*.lua" tmp\sc\scripts\ >nul)
tmp\sc\DcsFront.exe --test || (echo Self-test failed & exit /b 1)
"%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" /Q installer\DcsFront.iss || exit /b 1
echo Done: dist\DcsFront-Setup.exe
