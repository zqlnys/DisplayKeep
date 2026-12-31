@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem The tray application provides the full path to its own executable.
if not defined DISPLAYKEEP_EXE exit /b 2
if not defined DISPLAYKEEP_OWNER exit /b 2
"%DISPLAYKEEP_EXE%" --hold
exit /b %errorlevel%
