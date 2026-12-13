@echo off
echo Build started
echo LogInit: Display: Loading modules
for /L %%i in (1,1,200) do echo LogCook: Display: Cooked package %%i
echo LogBlueprint: Warning: Sample warning line
echo LogLinker: Error: Sample error line
echo 0 error(s), 1 warning(s)
timeout /t 3 /nobreak >nul
echo Build finished
exit /b 1
