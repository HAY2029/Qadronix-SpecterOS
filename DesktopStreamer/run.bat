@echo off
setlocal
cd /d "%~dp0"

where py >nul 2>nul
if errorlevel 1 (
    echo Python launcher "py" was not found.
    echo Install Python 3 from https://www.python.org/downloads/ and try again.
    pause
    exit /b 1
)

py -c "import mss, PIL" >nul 2>nul
if errorlevel 1 (
    echo Installing required packages...
    py -m pip install -r requirements.txt
    if errorlevel 1 (
        echo Failed to install requirements.
        pause
        exit /b 1
    )
)

py app.py
if errorlevel 1 (
    echo The app exited with an error.
    pause
)
endlocal
