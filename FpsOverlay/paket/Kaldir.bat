@echo off
chcp 65001 >nul
title FPS Overlay kaldiriliyor

rem Zamanlanmis gorevi (Windows ile baslat) silmek icin yonetici izni gerekir
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)

set "INST=%LocalAppData%\FpsOverlay"
echo FPS Overlay kaldirilacak.
choice /c EH /n /m "Devam edilsin mi? (E/H) "
if errorlevel 2 exit /b 0

taskkill /f /im FpsOverlay.exe >nul 2>&1
timeout /t 1 /nobreak >nul

rem Windows ile baslat gorevi
schtasks /Delete /TN FpsOverlay /F >nul 2>&1

rem Kisayollar
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "foreach ($d in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {" ^
  "  foreach ($n in @('FPS Overlay.lnk','FPS Overlay kaldir.lnk')) { Remove-Item -LiteralPath (Join-Path $d $n) -Force -ErrorAction SilentlyContinue } }"

rem Uygulamalar listesi kaydi
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FpsOverlay" /f >nul 2>&1

echo.
choice /c EH /n /m "Ayarlar ve hata gunlugu de silinsin mi? (E/H) "
if not errorlevel 2 rd /s /q "%AppData%\FpsOverlay" >nul 2>&1

echo.
echo Hazir! FPS Overlay kaldirildi.
echo (Olculen oyun kayitlari Belgeler\FpsOverlay klasorunde birakildi; istersen elle silebilirsin.)

rem Bu betik kurulum klasorunden calisiyorsa klasoru kendini kapattiktan sonra sil
start "" /min cmd /c "timeout /t 4 /nobreak >nul & rd /s /q "%INST%""
timeout /t 3 >nul
exit /b 0
