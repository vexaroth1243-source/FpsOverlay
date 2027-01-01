@echo off
chcp 65001 >nul
cd /d "%~dp0"
title FpsOverlay derleniyor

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
  echo 1^) Bu pencereyi kapatip build.bat'i TEKRAR calistir, olmazsa
  echo 2^) Su adresten ".NET 8 SDK" indirip kur, sonra build.bat'i calistir:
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

rem ---- Kurulum: exe kalici klasore, masaustune ve Baslat menusune simgeli kisayol ----
set "INST=%LocalAppData%\FpsOverlay"
set "INSTEXE=%INST%\FpsOverlay.exe"

rem Calisan kopya (tepside) exe'yi kilitler; once kapat
taskkill /f /im FpsOverlay.exe >nul 2>&1
timeout /t 1 /nobreak >nul

if not exist "%INST%" mkdir "%INST%"
copy /y "%~dp0publish\FpsOverlay.exe" "%INSTEXE%" >nul
if errorlevel 1 (
  echo.
  echo HATA: FpsOverlay.exe kurulamadi. Uygulama acik olabilir.
  echo Uygulamayi tepsi simgesinden Cikis ile kapatip build.bat'i tekrar calistir.
  pause
  exit /b 1
)

rem Eski surumlerin masaustune biraktigi exe varsa kaldir (yerine kisayol gelecek)
for /f "delims=" %%D in ('powershell -NoProfile -Command "[Environment]::GetFolderPath('Desktop')"') do set "DESK=%%D"
if exist "%DESK%\FpsOverlay.exe" del /f /q "%DESK%\FpsOverlay.exe" >nul 2>&1

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($dir in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {" ^
  "  $s = $w.CreateShortcut((Join-Path $dir 'FPS Overlay.lnk'));" ^
  "  $s.TargetPath = $env:INSTEXE; $s.WorkingDirectory = $env:INST;" ^
  "  $s.IconLocation = $env:INSTEXE + ',0'; $s.Description = 'FPS Overlay';" ^
  "  $s.Save() }"
if errorlevel 1 (
  echo.
  echo UYARI: Kisayol olusturulamadi. Uygulama su klasorde: %INST%
  pause
  exit /b 1
)

rem Simge onbellegi eski simgeyi gosteriyorsa yenile
ie4uinit.exe -show >nul 2>&1

echo.
echo Hazir! Masaustunde "FPS Overlay" simgesi olustu (Baslat menusunde de var).
echo Uygulama yonetici izni ister; simgeye cift tiklaman yeterli.
choice /c EH /n /m "Simdi acilsin mi? (E/H) "
if not errorlevel 2 start "" "%INSTEXE%"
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
