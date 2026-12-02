@echo off
rem Builds dist\PeteKLink.exe: one self-contained file, no .NET install needed to run it.
cd /d "%~dp0"
dotnet publish src\PeteKLink\PeteKLink.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
