@echo off
setlocal

set "TOOLS_DIR=%~dp0Tools"
if not exist "%TOOLS_DIR%" mkdir "%TOOLS_DIR%"

:: Optional proxy setting: remove "rem " on the next line and set your port if needed
rem set "PROXY_ARG=-x socks5h://127.0.0.1:7890"

echo ========================================================
echo   Downloading Geo Browser Core Tools (x64)
echo   Target: %TOOLS_DIR%
echo ========================================================
echo.

echo [1/4] Downloading yt-dlp.exe ...
curl -L %PROXY_ARG% --progress-bar -o "%TOOLS_DIR%\yt-dlp.exe" "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe"
echo.

echo [2/4] Downloading gallery-dl.exe ...
curl -L %PROXY_ARG% --progress-bar -o "%TOOLS_DIR%\gallery-dl.exe" "https://github.com/mikf/gallery-dl/releases/latest/download/gallery-dl.exe"
echo.

echo [3/4] Downloading ffmpeg.exe and ffprobe.exe ...
set "FF_ZIP=%TEMP%\ffmpeg_essentials.zip"
set "FF_TMP=%TEMP%\ffmpeg_extract"
curl -L %PROXY_ARG% --progress-bar -o "%FF_ZIP%" "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip"
if exist "%FF_TMP%" rmdir /s /q "%FF_TMP%"
powershell -NoProfile -Command "Expand-Archive -LiteralPath '%FF_ZIP%' -DestinationPath '%FF_TMP%' -Force"
for /r "%FF_TMP%" %%F in (ffmpeg.exe ffprobe.exe) do (
    if exist "%%F" copy /y "%%F" "%TOOLS_DIR%\" >nul
)
if exist "%FF_ZIP%" del /f /q "%FF_ZIP%"
if exist "%FF_TMP%" rmdir /s /q "%FF_TMP%"
echo.

echo [4/4] Downloading deno.exe ...
set "DENO_ZIP=%TEMP%\deno_win64.zip"
curl -L %PROXY_ARG% --progress-bar -o "%DENO_ZIP%" "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip"
powershell -NoProfile -Command "Expand-Archive -LiteralPath '%DENO_ZIP%' -DestinationPath '%TOOLS_DIR%' -Force"
if exist "%DENO_ZIP%" del /f /q "%DENO_ZIP%"
echo.

echo ========================================================
echo   Verification Result:
echo ========================================================
for %%I in (yt-dlp.exe gallery-dl.exe ffmpeg.exe ffprobe.exe deno.exe) do (
    if exist "%TOOLS_DIR%\%%I" (
        echo   [OK] %%I
    ) else (
        echo   [MISSING] %%I
    )
)
echo.
pause