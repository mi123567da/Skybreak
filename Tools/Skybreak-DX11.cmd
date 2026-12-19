@echo off
setlocal
pushd "%~dp0" || exit /b 1
start "" ".\Skybreak.exe" -force-d3d11 %*
popd
endlocal
