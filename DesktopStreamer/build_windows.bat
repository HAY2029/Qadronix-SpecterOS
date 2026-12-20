@echo off
setlocal
cd /d "%~dp0"

where py >nul 2>nul
if errorlevel 1 (
    echo Python launcher "py" was not found.
    echo Install Python 3 for Windows and add "py" to PATH.
    pause
    exit /b 1
)

py -m pip install --upgrade -r requirements.txt pyinstaller
if errorlevel 1 (
    echo Failed to install build dependencies.
    pause
    exit /b 1
)

if exist build rmdir /s /q build
if exist dist rmdir /s /q dist
if exist CardboardXR-Desktop-Streamer.spec del CardboardXR-Desktop-Streamer.spec

py -m PyInstaller --noconsole --onefile --name CardboardXR-Desktop-Streamer app.py
if errorlevel 1 (
    echo Failed to build the desktop streamer.
    pause
    exit /b 1
)

echo.
echo Built: %~dp0dist\CardboardXR-Desktop-Streamer.exe
pause
endlocal
