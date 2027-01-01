@echo off
chcp 65001 >nul
cd /d "%~dp0"
title FpsOverlay paketi hazirlaniyor

rem ---- .NET SDK (8 veya uzeri) var mi? Sadece "runtime" yetmez, derlemek icin SDK sart ----
call :checksdk
if not defined HAVESDK (
  echo .NET SDK bulunamadi, winget ile kuruluyor...
  winget install --id Microsoft.DotNet.SDK.8 -e --accept-source-agreements --accept-package-agreements
  set "PATH=%PATH%;%ProgramFiles%\dotnet"
  call :checksdk
)
if not defined HAVESDK (
  echo.
  echo .NET SDK kurulamadi ya da bu pencere yeni kurulumu henuz gormuyor.
  echo 1^) Bu pencereyi kapatip release.bat'i TEKRAR calistir, olmazsa
  echo 2^) Su adresten ".NET 8 SDK" indirip kur, sonra release.bat'i calistir:
  echo    https://dotnet.microsoft.com/download/dotnet/8.0
  echo.
  pause
  exit /b 1
)

echo FpsOverlay derleniyor, ilk seferde birkac dakika surebilir...
if exist "%~dp0publish\FpsOverlay.exe" del /f /q "%~dp0publish\FpsOverlay.exe" >nul 2>&1
dotnet publish -c Release -o "%~dp0publish"
if errorlevel 1 goto :builderror
if not exist "%~dp0publish\FpsOverlay.exe" goto :builderror

rem ---- Paket: dist\FpsOverlay_vSURUM.zip (exe + Kur.bat + Kaldir.bat + OKUBENI.txt) ----
for /f "delims=" %%V in ('powershell -NoProfile -Command "(Select-Xml -Path 'FpsOverlay.csproj' -XPath '//Version').Node.InnerText"') do set "VER=%%V"
if not defined VER set "VER=1.0.0"
set "PKG=%~dp0dist\FpsOverlay_v%VER%"

if exist "%~dp0dist" rd /s /q "%~dp0dist"
mkdir "%PKG%"
copy /y "%~dp0publish\FpsOverlay.exe" "%PKG%\" >nul
copy /y "%~dp0paket\Kur.bat" "%PKG%\" >nul
copy /y "%~dp0paket\Kaldir.bat" "%PKG%\" >nul
copy /y "%~dp0paket\OKUBENI.txt" "%PKG%\" >nul

powershell -NoProfile -ExecutionPolicy Bypass -Command "Compress-Archive -Path '%PKG%\*' -DestinationPath '%~dp0dist\FpsOverlay_v%VER%.zip' -Force"
if errorlevel 1 (
  echo HATA: Zip olusturulamadi.
  pause
  exit /b 1
)

echo.
echo Hazir! Dagitilacak dosya:
echo   %~dp0dist\FpsOverlay_v%VER%.zip
echo Insanlar zip'i ayiklayip Kur.bat'a cift tiklayacak; .NET veya SDK gerekmez.
explorer.exe "%~dp0dist"
pause
exit /b 0

:builderror
echo.
echo HATA: Derleme basarisiz. Yukaridaki mesaji Claude'a yapistir.
pause
exit /b 1

:checksdk
set "HAVESDK="
where dotnet >nul 2>&1
if errorlevel 1 exit /b 0
dotnet --list-sdks 2>nul | findstr /r /b "[89]\. [1-9][0-9]\." >nul
if not errorlevel 1 set "HAVESDK=1"
exit /b 0
