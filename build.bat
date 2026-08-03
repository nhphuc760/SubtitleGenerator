setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul
cd /d "%~dp0"
echo ========================================
echo BUILD SUBTITLE GENERATOR (Release)
echo ========================================
echo.
dotnet clean
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false
if %ERRORLEVEL% NEQ 0 (
    echo.
    echo ========================================
    echo [LỖI] BUILD THẤT BẠI! Xem log phía trên.
    echo ========================================
    pause
    exit /b %ERRORLEVEL%
)
echo.
echo ========================================
echo BUILD THÀNH CÔNG!
echo ========================================
echo.

:: Dùng đường dẫn tuyệt đối
set "PUBLISH_DIR=D:\STR_Translator_C#\SubtitleGeneratorWinForms\bin\Release\net8.0-windows\win-x64\publish"

if exist "%PUBLISH_DIR%" (
    echo.
    echo Đã tìm thấy:
    echo %PUBLISH_DIR%
    if exist "ffmpeg.exe" (
        copy /Y "ffmpeg.exe" "%PUBLISH_DIR%\"
    ) else (
        echo Không tìm thấy ffmpeg.exe
    )
    if exist "yt-dlp.exe" (
        copy /Y "yt-dlp.exe" "%PUBLISH_DIR%\"
    ) else (
        echo Không tìm thấy yt-dlp.exe
    )
    if exist "PROMT.txt" (
        copy /Y "PROMT.txt" "%PUBLISH_DIR%\"
    ) else (
        echo Không tìm thấy PROMT.txt
    )
    echo.
    echo Đã copy xong.
    explorer "%PUBLISH_DIR%"
) else (
    echo.
    echo [LỖI] Không tìm thấy thư mục publish:
    echo %PUBLISH_DIR%
)
echo.
pause