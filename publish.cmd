@echo off
rem Builds dist\PeteKLink.exe: one self-contained file, no .NET install needed to run it.
cd /d "%~dp0"
rem A running PeteKLink.exe can't be overwritten but can be renamed: move it aside first.
if exist dist\PeteKLink.old.exe del /q dist\PeteKLink.old.exe 2>nul
if exist dist\PeteKLink.exe if not exist dist\PeteKLink.old.exe ren dist\PeteKLink.exe PeteKLink.old.exe
dotnet publish src\PeteKLink\PeteKLink.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
