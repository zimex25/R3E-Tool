@echo off
rem Builds both programs with the compiler that is part of Windows (.NET Framework 4).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set CORE=src\Zstd.cs src\Kluns.cs src\Skeleton.cs src\Twins.cs src\Brothers.cs src\Mates.cs src\Hidden.cs src\Orders.cs src\Mend.cs src\Sides.cs src\Relay.cs src\StandIns.cs src\Glasses.cs src\Copies.cs src\CopyList.cs src\Joined.cs src\Civic.cs src\Weave.cs src\Flag.cs src\Patch.cs src\Smear.cs src\Sisters.cs src\Team.cs src\Mirror.cs src\Track.cs src\Dds.cs src\ZeroFill.cs src\Realign.cs src\Repair.cs src\Heal.cs src\Dress.cs src\Graft.cs src\Rims.cs src\Straps.cs src\Quads.cs src\Knit.cs src\Cover.cs src\Refill.cs src\Cars.cs src\Look.cs src\Export.cs src\Fbx.cs src\Game.cs
set DATA=/resource:src\twins.txt,twins.txt /resource:src\brothers.txt,brothers.txt /resource:src\orders.txt,orders.txt /resource:src\joins.txt,joins.txt /resource:src\patches.txt,patches.txt /resource:src\icon.ico,icon.ico /win32icon:src\icon.ico
"%CSC%" /nologo /unsafe /optimize /platform:x64 /nowarn:0649 /target:winexe "/out:R3E Tool.exe" %DATA% src\Gui.cs src\Theme.cs src\Render.cs %CORE% || exit /b 1
"%CSC%" /nologo /unsafe /optimize /platform:x64 /nowarn:0649 /out:r3e.exe %DATA% src\Cli.cs %CORE% || exit /b 1
echo Done: R3E Tool.exe and r3e.exe