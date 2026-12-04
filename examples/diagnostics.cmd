@echo off
rem 通用故障诊断入口。复制到 payload\help\ 后，配置里的 diagnostics.command 指向它。
rem 报告写到桌面，文件名要和配置里的 diagnostics.reportFileName 一致。
setlocal
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0diagnostics.ps1"
echo.
pause
