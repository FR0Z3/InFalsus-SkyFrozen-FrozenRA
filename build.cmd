@echo off
setlocal
rem FrozenRA local debug build (no install). Usage: build.cmd [-GameDir <path>]
set "ROOT=%~dp0"
set "GAMEDIR=E:\Misc\DSH-InFalsus-CHN-Translation\InFalsus-CHN-Translation\gameFolder"
:parse
if "%~1"=="" goto done
if /i "%~1"=="-GameDir" (
  set "GAMEDIR=%~2"
  shift
  shift
  goto parse
)
shift
goto parse
:done
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
dotnet build "%ROOT%\src\FrozenRA\FrozenRA.csproj" -c Debug --nologo -p:GameDir="%GAMEDIR%"
if errorlevel 1 exit /b 1
pwsh -NoProfile -File "%ROOT%\tools\Check-FrozenRa150Bindings.ps1" -Root "%ROOT%" -GameDir "%GAMEDIR%"
exit /b %errorlevel%
