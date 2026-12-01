@echo off
setlocal
cd /d "%~dp0"

set CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [ERROR] Could not find .NET Framework 4 csc.exe at %CSC%
    exit /b 1
)

echo Building GeminiVoiceType.exe...
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 /utf8output ^
    /out:GeminiVoiceType.exe ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Windows.Forms.dll ^
    /r:System.Net.Http.dll ^
    /r:System.Web.Extensions.dll ^
    Program.cs AppLogger.cs Config.cs AudioRecorder.cs GeminiClient.cs TextInjector.cs HotkeyManager.cs SoundFeedback.cs RecordingOverlayForm.cs SettingsForm.cs TrayAppContext.cs

if errorlevel 1 (
    echo [ERROR] Build failed.
    exit /b 1
)

echo [OK] Build succeeded: %~dp0GeminiVoiceType.exe
endlocal
