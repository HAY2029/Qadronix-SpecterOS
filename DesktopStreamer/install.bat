@echo off
setlocal
cd /d "%~dp0"

where py >nul 2>nul
if errorlevel 1 (
    echo Python 3 launcher "py" was not found.
    echo Install Python 3 for Windows from https://www.python.org/downloads/ and enable the Python Launcher.
    pause
    exit /b 1
)

if not exist ".venv\Scripts\python.exe" (
    echo Creating the DesktopStreamer virtual environment...
    py -3 -m venv .venv
    if errorlevel 1 (
        echo Could not create the virtual environment. Check that Python 3 is installed correctly.
        pause
        exit /b 1
    )
)

echo Installing DesktopStreamer requirements...
".venv\Scripts\python.exe" -m pip install --upgrade pip
if errorlevel 1 (
    echo pip could not be upgraded. Check your internet connection and try again.
    pause
    exit /b 1
)
".venv\Scripts\python.exe" -m pip install -r requirements.txt
if errorlevel 1 (
    echo Requirements installation failed. Check your internet connection and Python version.
    pause
    exit /b 1
)

echo Starting DesktopStreamer...
".venv\Scripts\python.exe" app.py
if errorlevel 1 (
    echo DesktopStreamer exited with an error.
    echo If a port is already in use, close the other app or choose different ports in DesktopStreamer.
    pause
)
endlocal
