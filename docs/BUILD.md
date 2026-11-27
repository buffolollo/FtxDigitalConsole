# Build and publish

Requires the .NET 10 SDK; `global.json` pins SDK 10.0.404 with
`rollForward: latestFeature`.

## Debug / Release

```powershell
dotnet build FtxDigitalConsole.csproj -c Debug
dotnet build FtxDigitalConsole.csproj -c Release
dotnet run --project FtxDigitalConsole.csproj
```

A framework-dependent executable is produced in
`bin\Debug\net10.0-windows\` or `bin\Release\net10.0-windows\`.

## Standalone publish

```powershell
dotnet publish FtxDigitalConsole.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None `
  -o publish\standalone
```

`publish\standalone\FtxDigitalConsole.exe` runs on a Windows x64 PC without a
.NET runtime installation. The `publish/` directory is gitignored.

## Third-party code

The native FT8/FT4 codec in `Digital/` is a C# port of the MIT-licensed
`kgoba/ft8_lib` reference implementation. The attribution and licence text are
in `Digital/LICENSE-ft8_lib.txt`. Sequencing follows WSJT-X v3.0.2 behaviour;
no WSJT-X source code is included in this repository.
