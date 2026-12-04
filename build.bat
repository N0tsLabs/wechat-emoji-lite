@echo off
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.x compiler not found.
  pause
  exit /b 1
)

"%CSC%" /nologo /target:winexe /optimize+ /out:"%~dp0WeChatEmojiLite.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0src\WeChatEmojiLite.cs"
if errorlevel 1 (
  echo [ERROR] Build failed.
  pause
  exit /b 1
)

echo [OK] WeChatEmojiLite.exe built.
for %%A in ("%~dp0WeChatEmojiLite.exe") do echo      Size: %%~zA bytes
pause
