@echo off
rem Removes Navisworks MCP and its AI client registrations (see Manual.html).
call "%~dp0Install.cmd" /uninstall %*
