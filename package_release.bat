@echo off
setlocal EnableExtensions
set "ROOT=%~dp0"
set "SHARED=%ROOT%Core\Shared"

echo === Verifying shared core dependencies ===
for %%F in (TextFile.cs IniDocument.cs BackupManager.cs ModWorkspace.cs SupportPresetCatalog.cs) do (
  if not exist "%SHARED%\%%F" (
    echo [ERROR] Missing shared dependency: %SHARED%\%%F
    exit /b 1
  )
)

echo === Building ToW_DynamicCampaign.exe ===
pushd "%ROOT%"
call build.bat
if errorlevel 1 (
  popd
  echo [ERROR] Build failed.
  exit /b 1
)
popd

set "REL_ROOT=%ROOT%release"
set "STAGE=%REL_ROOT%\ToW_DynamicCampaign"
set "ZIP=%REL_ROOT%\ToW_DynamicCampaign_Portable.zip"

echo === Preparing clean portable release staging folder ===
if exist "%STAGE%" rmdir /s /q "%STAGE%"
if exist "%ZIP%" del /f /q "%ZIP%"
mkdir "%STAGE%"
mkdir "%STAGE%\Data\Factions"
mkdir "%STAGE%\Data\Theaters"
mkdir "%STAGE%\Data\Locale"

copy /y "%ROOT%ToW_DynamicCampaign.exe" "%STAGE%\ToW_DynamicCampaign.exe" >nul
copy /y "%ROOT%Data\Factions\*.json" "%STAGE%\Data\Factions\" >nul
copy /y "%ROOT%Data\Theaters\*.json" "%STAGE%\Data\Theaters\" >nul
copy /y "%ROOT%Data\Locale\*.json" "%STAGE%\Data\Locale\" >nul
if exist "%ROOT%Data\ModAssets" (
  mkdir "%STAGE%\Data\ModAssets"
  xcopy /e /i /y /q "%ROOT%Data\ModAssets\*" "%STAGE%\Data\ModAssets\" >nul
)

> "%STAGE%\Launch_TechTree_Editor.bat" (
  echo @echo off
  echo start "" "%%~dp0ToW_DynamicCampaign.exe" --tech-editor
)

> "%STAGE%\README.txt" (
  echo ============================================================================
  echo  Theatre of War: Rearmed - Dynamic Conquest ^(ToW_DynamicCampaign^)
  echo ============================================================================
  echo.
  echo [EN] QUICK START
  echo   1. Extract this folder anywhere writable ^(e.g. D:\Games\ToW_DynamicCampaign^).
  echo      Do NOT upload this tool directly to Steam Workshop: WorkshopUploaderUI
  echo      forbids .exe/.bat files and Workshop mods are static read-only folders.
  echo   2. Run ToW_DynamicCampaign.exe.
  echo      - Automatically detects your OS language ^(Chinese / English^).
  echo      - Automatically scans Steam Registry and libraryfolders.vdf to locate
  echo        Theatre of War: Rearmed ^(AppID 2097940^).
  echo      - Automatically reads installed Steam Workshop mods as overlays.
  echo      - If placed in a read-only folder ^(e.g. Program Files^), saves/config
  echo        fall back cleanly to %%LocalAppData%%\ToW_DynamicCampaign.
  echo   3. Optional: Run Launch_TechTree_Editor.bat to edit faction tech trees.
  echo   4. To disable/uninstall the generated campaign mod, open the built-in
  echo      Mod Manager inside the app and uncheck ToW_DynamicConquest.
  echo.
)

echo === Creating and verifying portable archive ===
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$stage = '%STAGE%'; $zip = '%ZIP%'; " ^
  "$zh = [regex]::Unescape('\r\n[ZH] \u5feb\u901f\u5f00\u59cb\r\n  1. \u5c06\u672c\u6587\u4ef6\u5939\u89e3\u538b\u81f3\u4efb\u610f\u53ef\u5199\u76ee\u5f55\uff08\u5982 D:\\Games\\ToW_DynamicCampaign\uff09\u3002\r\n     \u5207\u52ff\u5c06\u5305\u542b .exe/.bat \u7684\u5de5\u5177\u5305\u76f4\u63a5\u4e0a\u4f20 Steam \u521b\u610f\u5de5\u574a\u3002\r\n  2. \u53cc\u51fb\u8fd0\u884c ToW_DynamicCampaign.exe\uff08\u81ea\u52a8\u63a2\u6d4b\u7cfb\u7edf\u8bed\u8a00\u3001Steam \u5168\u5e93\u4e0e\u521b\u610f\u5de5\u574a Mod\uff1b\u53ea\u8bfb\u76ee\u5f55\u81ea\u52a8\u56de\u9000\u81f3 %%LocalAppData%%\\ToW_DynamicCampaign\uff09\u3002\r\n  3. \u53ef\u9009\uff1a\u8fd0\u884c Launch_TechTree_Editor.bat \u6253\u5f00\u79d1\u6280\u6811\u7f16\u8f91\u5668\u3002\r\n  4. \u505c\u7528/\u5378\u8f7d\uff1a\u5728\u4e3b\u754c\u9762\u201c\u6a21\u7ec4\u7ba1\u7406\u201d\u4e2d\u53d6\u6d88\u52fe\u9009 ToW_DynamicConquest \u5e76\u5e94\u7528\u3002\r\n'); " ^
  "[System.IO.File]::AppendAllText((Join-Path $stage 'README.txt'), $zh, (New-Object System.Text.UTF8Encoding($false))); " ^
  "Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force; " ^
  "Add-Type -AssemblyName System.IO.Compression.FileSystem; " ^
  "$z = [System.IO.Compression.ZipFile]::OpenRead($zip); " ^
  "$entries = @($z.Entries | ForEach-Object { $_.FullName }); " ^
  "$bad = @($entries | Where-Object { $_ -match '(^|[\\/])(saves|backups|Core|UI|tests|docs)([\\/]|$)|^ToW_DynamicCampaign\.ini$' }); " ^
  "$z.Dispose(); " ^
  "if ($entries.Count -eq 0) { Write-Error 'Archive is empty!'; exit 2 }; " ^
  "if ($bad.Count -gt 0) { Write-Error ('Forbidden dev/private files in zip: ' + ($bad -join ', ')); exit 2 }; " ^
  "Write-Output ('Archive verified clean (' + $entries.Count + ' files):'); " ^
  "$entries | Sort-Object | ForEach-Object { Write-Output ('  ' + $_) }; " ^
  "$sz = [math]::Round((Get-Item $zip).Length / 1KB, 1); " ^
  "Write-Output ('Output: ' + $zip + ' (' + $sz + ' KB)')"
if errorlevel 1 (
  echo [ERROR] Release archive verification failed.
  exit /b 1
)

echo === Release package complete ===
