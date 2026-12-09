@echo off
rem Verify Runtime/ (rule-based generator, prompt assembler) without Unity.
rem Needs: the C# compiler bundled with Windows (.NET Framework 4.x) and Python 3.10+.
rem   PowerShell / cmd : .\verify.bat
rem   Git Bash         : ./verify.bat
rem Real model run (LM Studio server on): verify.bat --live [url] [model]
rem Naming reaction scenarios only (LM Studio server on): verify.bat --live-name [url] [model] [--format] [--no-prefetch] [--react-only | --echo-only]
rem   (url/model are optional and positional; the -- options may come in any order, e.g. verify.bat --live-name --react-only;
rem    --react-only and --echo-only cannot be combined - exit code 2 with usage)
rem Device test on PC (LM Studio, no checks): verify.bat --device [--repeat 4] [--gap 30] [--seed 0] [--fresh] ... (see DeviceRun.cs)
setlocal
cd /d "%~dp0"
set PYTHONIOENCODING=utf-8
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo C# compiler not found: %CSC%
    exit /b 2
)
if not exist bin mkdir bin

echo [1/3] expected prompts from run.py
python dump_expected_prompts.py ..\..\npc-prompt-test bin\expected_prompts.json
if errorlevel 1 exit /b 1

echo [2/3] compile (C# 5)
"%CSC%" -nologo -codepage:65001 -langversion:5 -r:System.Web.Extensions.dll -r:System.Net.Http.dll -out:bin\verify.exe Program.cs DeviceRun.cs ..\Runtime\*.cs
if errorlevel 1 exit /b 1

echo [3/3] verify
bin\verify.exe .. ..\..\npc-prompt-test\data bin\expected_prompts.json %*
exit /b %errorlevel%
