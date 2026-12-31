@echo off
call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
cd /d "%~dp0"
cl /nologo /LD /W3 /utf-8 /EHsc /O2 /MT /std:c++17 dx9ref.cpp /Fe:dx9ref.dll user32.lib || exit /b 1
