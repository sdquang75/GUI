@echo off
cd /d "%~dp0"
echo Stopping existing GUI process if running...
taskkill /F /IM GUI.exe >nul 2>&1

echo Building single-file GUI.exe...
rem ReadyToRun: precompiled code, so startup (autostart) and the first CS2 flash packet do not wait for the JIT
dotnet publish GUI_CSharp/GUI.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -o publish_out

rem Not "if errorlevel 1": without a .NET SDK the exit code is negative
if %ERRORLEVEL% neq 0 (
    echo.
    echo [ERROR] Build failed! Check errors above.
    exit /b 1
)
move /Y publish_out\GUI.exe GUI.exe >nul
if errorlevel 1 (
    echo.
    echo [ERROR] GUI.exe is still in use. Close the app and build again.
    exit /b 1
)
if exist "C:\GUI.exe" copy /Y GUI.exe C:\GUI.exe >nul 2>&1 || echo [WARNING] C:\GUI.exe is in use or protected and was not updated.
rmdir /S /Q publish_out >nul 2>&1
echo.
echo ========================================
echo  Build SUCCESS! Output: GUI.exe
echo ========================================
exit /b 0
