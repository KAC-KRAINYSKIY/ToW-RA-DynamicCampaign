@echo off
setlocal
set CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set SHARED=Core\Shared
"%CSC%" /nologo /target:winexe /out:ToW_DynamicCampaign.exe ^
  /win32manifest:app.manifest ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  Program.cs Core\*.cs UI\*.cs UI\Shared\*.cs UI\Controls\*.cs UI\Tabs\*.cs UI\Dialogs\*.cs ^
  "%SHARED%\TextFile.cs" "%SHARED%\IniDocument.cs" "%SHARED%\BackupManager.cs" "%SHARED%\ModWorkspace.cs" "%SHARED%\SupportPresetCatalog.cs"
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)
echo Built ToW_DynamicCampaign.exe
