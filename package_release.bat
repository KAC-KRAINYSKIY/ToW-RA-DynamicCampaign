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
set "PKG_STAGE=%REL_ROOT%\PackageStage"
set "STAGE=%PKG_STAGE%\ToW_DynamicCampaign"
set "ASSETS_STAGE=%PKG_STAGE%\ModelAssets"
set "ZIP=%REL_ROOT%\ToW_DynamicCampaign_Portable.zip"

echo === Preparing two-folder portable release staging directory ===
if exist "%PKG_STAGE%" rmdir /s /q "%PKG_STAGE%"
if exist "%ZIP%" del /f /q "%ZIP%"
mkdir "%STAGE%"
mkdir "%STAGE%\Data\Factions"
mkdir "%STAGE%\Data\Theaters"
mkdir "%STAGE%\Data\Locale"
mkdir "%ASSETS_STAGE%"

copy /y "%ROOT%ToW_DynamicCampaign.exe" "%STAGE%\ToW_DynamicCampaign.exe" >nul
copy /y "%ROOT%Data\Factions\*.json" "%STAGE%\Data\Factions\" >nul
copy /y "%ROOT%Data\Theaters\*.json" "%STAGE%\Data\Theaters\" >nul
copy /y "%ROOT%Data\Locale\*.json" "%STAGE%\Data\Locale\" >nul
if exist "%ROOT%Data\ModAssets" (
  mkdir "%STAGE%\Data\ModAssets"
  xcopy /e /i /y /q "%ROOT%Data\ModAssets\*" "%STAGE%\Data\ModAssets\" >nul
  if exist "%STAGE%\Data\ModAssets\3dobj" rmdir /s /q "%STAGE%\Data\ModAssets\3dobj"
)
if exist "%ROOT%Data\ModAssets\3dobj" (
  mkdir "%ASSETS_STAGE%\3dobj"
  xcopy /e /i /y /q "%ROOT%Data\ModAssets\3dobj\*" "%ASSETS_STAGE%\3dobj\" >nul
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
  echo   1. Extract the entire archive to any writable folder ^(e.g. D:\Games\ToW_DynamicCampaign^).
  echo      It contains two folders:
  echo        - ToW_DynamicCampaign\ : Main application and campaign data/configs
  echo        - ModelAssets\         : Additional 3D models and textures
  echo   2. Copy ModelAssets\3dobj into ToW_DynamicCampaign\Data\ModAssets\ to enable
  echo      the additional heavy weapon and vehicle models/textures.
  echo   3. Run ToW_DynamicCampaign\ToW_DynamicCampaign.exe.
  echo      - Automatically detects OS language ^(English / Simplified Chinese^),
  echo        your game folder, and installed Steam Workshop mods.
  echo      - If placed in a read-only folder ^(e.g. Program Files^), saves/config
  echo        fall back cleanly to %%LocalAppData%%\ToW_DynamicCampaign.
  echo   4. Optional: Run Launch_TechTree_Editor.bat to edit faction tech trees.
  echo.
)

echo === Creating and verifying portable archive ===
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$pkgStage = '%PKG_STAGE%'; $stage = '%STAGE%'; $zip = '%ZIP%'; " ^
  "$zh = [regex]::Unescape('\r\n[ZH] \u5feb\u901f\u5f00\u59cb\r\n  1. \u5c06\u538b\u7f29\u5305\u5b8c\u6574\u89e3\u538b\u81f3\u4efb\u610f\u53ef\u5199\u76ee\u5f55\uff08\u5982 D:\\Games\\ToW_DynamicCampaign\uff09\uff0c\u5185\u542b\u4e24\u4e2a\u6587\u4ef6\u5939\uff1a\r\n       - ToW_DynamicCampaign\\ : \u4e3b\u7a0b\u5e8f\u4e0e\u6218\u5f79\u914d\u7f6e\u4e3b\u4f53\r\n       - ModelAssets\\         : \u9644\u52a0\u6a21\u578b\u4e0e\u8d34\u56fe\u8d44\u6e90\r\n  2. \u5c06 ModelAssets\\3dobj \u590d\u5236\u5230 ToW_DynamicCampaign\\Data\\ModAssets\\ \u5373\u53ef\u542f\u7528\u9644\u52a0\u6a21\u578b\u4e0e\u8d34\u56fe\u3002\r\n  3. \u53cc\u51fb\u8fd0\u884c ToW_DynamicCampaign\\ToW_DynamicCampaign.exe\uff08\u81ea\u52a8\u63a2\u6d4b\u7cfb\u7edf\u8bed\u8a00\u3001\u6e38\u620f\u76ee\u5f55\u4e0e\u521b\u610f\u5de5\u574a Mod\uff1b\u53ea\u8bfb\u76ee\u5f55\u81ea\u52a8\u56de\u9000\u81f3 %%LocalAppData%%\\ToW_DynamicCampaign\uff09\u3002\r\n  4. \u53ef\u9009\uff1a\u8fd0\u884c Launch_TechTree_Editor.bat \u6253\u5f00\u79d1\u6280\u6811\u7f16\u8f91\u5668\u3002\r\n'); " ^
  "[System.IO.File]::AppendAllText((Join-Path $stage 'README.txt'), $zh, (New-Object System.Text.UTF8Encoding($false))); " ^
  "Compress-Archive -Path (Join-Path $pkgStage '*') -DestinationPath $zip -Force; " ^
  "Add-Type -AssemblyName System.IO.Compression.FileSystem; " ^
  "$z = [System.IO.Compression.ZipFile]::OpenRead($zip); " ^
  "$entries = @($z.Entries | ForEach-Object { $_.FullName -replace '\\', '/' }); " ^
  "$bad = @($entries | Where-Object { $_ -match '(^|/)(saves|backups|Core|UI|tests|docs)(/|$)|(^|/)ToW_DynamicCampaign\.ini$' }); " ^
  "$dup3d = @($entries | Where-Object { $_ -like 'ToW_DynamicCampaign/Data/ModAssets/3dobj/*' }); " ^
  "$hasExe = $entries -contains 'ToW_DynamicCampaign/ToW_DynamicCampaign.exe'; " ^
  "$mainCount = @($entries | Where-Object { $_ -like 'ToW_DynamicCampaign/*' -and -not $_.EndsWith('/') }).Count; " ^
  "$assetCount = @($entries | Where-Object { $_ -like 'ModelAssets/3dobj/*' -and -not $_.EndsWith('/') }).Count; " ^
  "$z.Dispose(); " ^
  "if ($entries.Count -eq 0) { Write-Error 'Archive is empty!'; exit 2 }; " ^
  "if ($bad.Count -gt 0) { Write-Error ('Forbidden dev/private files in zip: ' + ($bad -join ', ')); exit 2 }; " ^
  "if ($dup3d.Count -gt 0) { Write-Error '3dobj must not be duplicated inside ToW_DynamicCampaign/'; exit 2 }; " ^
  "if (-not $hasExe) { Write-Error 'Missing ToW_DynamicCampaign/ToW_DynamicCampaign.exe in archive!'; exit 2 }; " ^
  "if ($assetCount -eq 0) { Write-Error 'Missing ModelAssets/3dobj/ files in archive!'; exit 2 }; " ^
  "$sz = [math]::Round((Get-Item $zip).Length / 1MB, 2); " ^
  "Write-Output ('Archive verified clean: ToW_DynamicCampaign/ (' + $mainCount + ' files), ModelAssets/3dobj/ (' + $assetCount + ' files)'); " ^
  "Write-Output ('Output: ' + $zip + ' (' + $sz + ' MB)')"
if errorlevel 1 (
  echo [ERROR] Release archive verification failed.
  exit /b 1
)

echo === Release package complete ===
