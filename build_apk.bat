@echo off
echo ============================================
echo   Building AR Chess 3D Android APK...
echo ============================================
set UNITY_EXE=C:\UnityEditors\6000.0.84f1\Editor\Unity.exe
set PROJECT_PATH=%~dp0UnityProject
set LOG_FILE=%~dp0build_apk.log

"%UNITY_EXE%" -batchmode -quit -projectPath "%PROJECT_PATH%" -buildTarget Android -executeMethod ARChess.EditorTools.ARChessProjectBuilder.BuildAndroidAPK -logFile "%LOG_FILE%"

if %ERRORLEVEL% EQU 0 (
    echo.
    echo [SUCCESS] APK built successfully: %~dp0Build\ARChess.apk
) else (
    echo.
    echo [ERROR] Build failed with code %ERRORLEVEL%. Check %LOG_FILE%
)
pause
