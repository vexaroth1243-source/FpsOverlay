@echo off
chcp 65001 >nul
cd /d "%~dp0"
title FPS Overlay kurulumu

if not exist "%~dp0FpsOverlay.exe" (
  echo HATA: FpsOverlay.exe bu klasorde yok.
  echo Zip dosyasini TAMAMEN ayiklayip Kur.bat'i oradan calistir.
  pause
  exit /b 1
)

set "INST=%LocalAppData%\FpsOverlay"
set "INSTEXE=%INST%\FpsOverlay.exe"

rem Calisan kopya exe'yi kilitler; once kapat
taskkill /f /im FpsOverlay.exe >nul 2>&1
timeout /t 1 /nobreak >nul

if not exist "%INST%" mkdir "%INST%"
copy /y "%~dp0FpsOverlay.exe" "%INSTEXE%" >nul
if errorlevel 1 (
  echo HATA: Dosya kopyalanamadi. Uygulama acik olabilir; tepsi simgesinden Cikis yapip tekrar dene.
  pause
  exit /b 1
)
if exist "%~dp0Kaldir.bat" copy /y "%~dp0Kaldir.bat" "%INST%\Kaldir.bat" >nul

rem Internetten indirilen dosyadaki "engelli" isaretini kaldir
powershell -NoProfile -ExecutionPolicy Bypass -Command "Unblock-File -LiteralPath $env:INSTEXE" >nul 2>&1

rem Eski surumlerin masaustune biraktigi exe varsa kaldir
for /f "delims=" %%D in ('powershell -NoProfile -Command "[Environment]::GetFolderPath('Desktop')"') do set "DESK=%%D"
if exist "%DESK%\FpsOverlay.exe" del /f /q "%DESK%\FpsOverlay.exe" >nul 2>&1

rem Masaustu ve Baslat menusu kisayollari
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($dir in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {" ^
  "  $s = $w.CreateShortcut((Join-Path $dir 'FPS Overlay.lnk'));" ^
  "  $s.TargetPath = $env:INSTEXE; $s.WorkingDirectory = $env:INST;" ^
  "  $s.IconLocation = $env:INSTEXE + ',0'; $s.Description = 'FPS Overlay';" ^
  "  $s.Save() };" ^
  "$k = $w.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'FPS Overlay kaldir.lnk'));" ^
  "$k.TargetPath = Join-Path $env:INST 'Kaldir.bat'; $k.WorkingDirectory = $env:INST;" ^
  "$k.IconLocation = $env:INSTEXE + ',0'; $k.Description = 'FPS Overlay uygulamasini kaldir';" ^
  "$k.Save()"

rem "Uygulamalar" listesine ekle (Ayarlar > Uygulamalar'dan da kaldirilabilsin)
for /f "delims=" %%V in ('powershell -NoProfile -Command "(Get-Item $env:INSTEXE).VersionInfo.ProductVersion"') do set "VER=%%V"
set "UKEY=HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FpsOverlay"
reg add "%UKEY%" /v DisplayName /t REG_SZ /d "FPS Overlay" /f >nul
reg add "%UKEY%" /v DisplayVersion /t REG_SZ /d "%VER%" /f >nul
reg add "%UKEY%" /v Publisher /t REG_SZ /d "FpsOverlay" /f >nul
reg add "%UKEY%" /v DisplayIcon /t REG_SZ /d "%INSTEXE%" /f >nul
reg add "%UKEY%" /v InstallLocation /t REG_SZ /d "%INST%" /f >nul
reg add "%UKEY%" /v UninstallString /t REG_SZ /d "\"%INST%\Kaldir.bat\"" /f >nul
reg add "%UKEY%" /v NoModify /t REG_DWORD /d 1 /f >nul
reg add "%UKEY%" /v NoRepair /t REG_DWORD /d 1 /f >nul

ie4uinit.exe -show >nul 2>&1

echo.
echo Hazir! Masaustunde "FPS Overlay" simgesi olustu (Baslat menusunde de var).
echo Uygulama yonetici izni ister; simgeye cift tiklaman yeterli.
echo Kaldirmak icin: Baslat menusu ^> "FPS Overlay kaldir" ya da Ayarlar ^> Uygulamalar.
echo.
choice /c EH /n /m "Simdi acilsin mi? (E/H) "
if not errorlevel 2 start "" "%INSTEXE%"
exit /b 0
