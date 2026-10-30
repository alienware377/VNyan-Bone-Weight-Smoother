@echo off
setlocal EnableDelayedExpansion
REM Rebuilds the plugin from source: compiles the DLL with Unity's Roslyn compiler, then
REM builds the .vnobj AssetBundle via Unity batchmode, then stages dist\.
REM
REM Usage:  build_vnobj.bat ["<your VNyan folder>"]
REM The VNyan folder is the one with VNyan.exe inside it. Without an argument the script
REM uses the VNYAN environment variable, or else looks for VNyan the same way install.ps1 does.
REM Set UNITY to a Unity.exe path to use an editor other than 2022.3.22f1 from Unity Hub.

set "PROJ=%~dp0"
set "VNYANDIR=%~1"
if not defined VNYANDIR if defined VNYAN set "VNYANDIR=%VNYAN%"
if not defined VNYANDIR (
    for /f "usebackq delims=" %%P in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJ%install.ps1" -ListFound`) do (
        if not defined VNYANDIR if exist "%%P\VNyan.exe" set "VNYANDIR=%%P"
    )
)
if not defined VNYANDIR ( echo ERROR: Couldn't find VNyan. Run: build_vnobj.bat "<your VNyan folder>" & goto :fail )

set "MGD=%VNYANDIR%\VNyan_Data\Managed"
set "VNI=%MGD%\VNyanInterface.dll"
set "UBUILD=%PROJ%_unitybuild"
set "PLUGINS=%UBUILD%\Assets\Plugins"
set "DLL=%PLUGINS%\VNyanBoneWeightSmoother.dll"
if not defined UNITY set "UNITY=C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe"

echo VNyan folder: "%VNYANDIR%"
if not exist "%MGD%\UnityEngine.dll" ( echo ERROR: VNyan managed DLLs not found at "%MGD%". & goto :fail )
if not exist "%VNI%" ( echo ERROR: VNyanInterface.dll not found at "%VNI%". & goto :fail )
if not exist "%UNITY%" ( echo ERROR: Unity 2022.3.22f1 not found. Install it via Unity Hub, or set UNITY to your Unity.exe. & goto :fail )

REM --- locate a C# compiler: Roslyn csc.exe from any Unity Hub editor (2019/2020 ship it),
REM     else the compiler inside the UNITY editor itself (2021 and later run csc.dll with dotnet.exe) ---
set "CSC="
set "CSCARG="
for /d %%E in ("C:\Program Files\Unity\Hub\Editor\*") do (
    if exist "%%E\Editor\Data\Tools\Roslyn\csc.exe" if not defined CSC set "CSC=%%E\Editor\Data\Tools\Roslyn\csc.exe"
)
for %%U in ("%UNITY%") do set "UDATA=%%~dpUData"
if not defined CSC if exist "!UDATA!\Tools\Roslyn\csc.exe" set "CSC=!UDATA!\Tools\Roslyn\csc.exe"
if not defined CSC if exist "!UDATA!\DotNetSdkRoslyn\csc.dll" if exist "!UDATA!\NetCoreRuntime\dotnet.exe" (
    set "CSC=!UDATA!\NetCoreRuntime\dotnet.exe"
    set "CSCARG="!UDATA!\DotNetSdkRoslyn\csc.dll""
)
if not defined CSC ( echo ERROR: No C# compiler found in your Unity editor. & goto :fail )

echo [1/3] Compiling VNyanBoneWeightSmoother.dll ...
if not exist "%PLUGINS%" mkdir "%PLUGINS%"
"!CSC!" !CSCARG! -target:library -nostdlib+ -noconfig -optimize+ -out:"%DLL%" ^
 -reference:"%MGD%\mscorlib.dll" ^
 -reference:"%MGD%\netstandard.dll" ^
 -reference:"%MGD%\System.dll" ^
 -reference:"%MGD%\System.Core.dll" ^
 -reference:"%MGD%\UnityEngine.dll" ^
 -reference:"%MGD%\UnityEngine.CoreModule.dll" ^
 -reference:"%MGD%\UnityEngine.AnimationModule.dll" ^
 -reference:"%MGD%\Unity.Collections.dll" ^
 -reference:"%MGD%\UnityEngine.SharedInternalsModule.dll" ^
 -reference:"%MGD%\UnityEngine.UIModule.dll" ^
 -reference:"%MGD%\UnityEngine.UI.dll" ^
 -reference:"%MGD%\UnityEngine.TextRenderingModule.dll" ^
 -reference:"%MGD%\UnityEngine.UnityWebRequestModule.dll" ^
 -reference:"%VNI%" ^
 "%PROJ%BoneWeightSmoother.cs" "%PROJ%BoneWeightSmootherWindow.cs" "%PROJ%WindowDrag.cs" "%PROJ%PluginChrome.cs"
if not exist "%DLL%" ( echo ERROR: DLL compile failed. & goto :fail )
REM The plugin's own dependency must sit beside it or Unity cannot load the type.
if not exist "%PLUGINS%\VNyanInterface.dll" copy /Y "%VNI%" "%PLUGINS%\" >nul

echo [2/3] Building .vnobj via Unity batchmode (this can take a few minutes) ...
"%UNITY%" -batchmode -quit -projectPath "%UBUILD%" -executeMethod BoneSmootherBuild.Build -logFile "%UBUILD%\build.log"
set "VNOBJ=%UBUILD%\AssetBundles\BoneWeightSmoother.vnobj"
if not exist "%VNOBJ%" ( echo ERROR: .vnobj build failed. See "%UBUILD%\build.log". & goto :fail )

echo [3/3] Staging dist\ ...
if not exist "%PROJ%dist" mkdir "%PROJ%dist"
copy /Y "%DLL%"   "%PROJ%dist\" >nul
copy /Y "%VNOBJ%" "%PROJ%dist\" >nul

echo.
echo Build complete. dist\ contains:
echo   VNyanBoneWeightSmoother.dll
echo   BoneWeightSmoother.vnobj
echo Run install.bat to install into VNyan.
pause
exit /b 0

:fail
echo.
echo *** Build failed. ***
pause
exit /b 1
