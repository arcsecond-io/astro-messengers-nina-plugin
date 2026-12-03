# Building AstroMessengers.NINA.Plugin

## Targets

| Target | NINA references | Purpose |
|---|---|---|
| `net8.0-windows` | NINA 3.2 (`NINA.Plugin` 3.2.0.9001) | **The build we ship.** NINA 3.3 runs on .NET 10, which loads .NET 8 assemblies. |
| `net10.0-windows` | NINA 3.3 (`NINA.Plugin` 3.3.0.x-nightly) | Never shipped: the build fails as soon as the code uses an API NINA 3.3 changed or removed. |

CI also runs [`tools/NinaCompatCheck`](tools/NinaCompatCheck/Program.cs) on the shipped DLL: every NINA
type and member it references, signatures included, must resolve against NINA 3.3's assemblies.

The plugin compiles against NINA's NuGet packages with `ExcludeAssets="runtime"`; NINA provides them,
and `Newtonsoft.Json`, MEF and `CommunityToolkit.Mvvm`, at runtime. The plugin ships one file:
`AstroMessengers.NINA.Plugin.dll`.

## Prerequisites

| Need | Install |
|---|---|
| .NET 10 SDK | builds both targets (on macOS and Linux too, `EnableWindowsTargeting=true`) |
| .NET 8 runtime (Windows) | to run the `net8.0-windows` tests |
| NINA 3.2 or 3.3 (Windows) | only for end-to-end testing |

## Build, test, check

```bash
dotnet build AstroMessengers.NINA.Plugin.sln -c Release
```

```bash
dotnet test tests/AstroMessengers.NINA.Plugin.Tests/AstroMessengers.NINA.Plugin.Tests.csproj -c Release
```

```bash
dotnet run --project tools/NinaCompatCheck -c Release -- src/AstroMessengers.NINA.Plugin/bin/Release/net8.0-windows/AstroMessengers.NINA.Plugin.dll tests/AstroMessengers.NINA.Plugin.Tests/bin/Release/net10.0-windows
```

The tests need the Windows Desktop runtime. On macOS add the Windows Desktop reference assemblies as a
third argument to the compat check (`~/.nuget/packages/microsoft.windowsdesktop.app.ref/10.0.x/ref/net10.0`),
and run the tests from a scratch `net8.0` NUnit project that compiles the NINA-free sources
(`src/…/Alerts/*.cs` except `AlertStream.cs`, `src/…/Api/Models/RigModels.cs`) with the test files, with
`AssemblyName` set to `AstroMessengers.NINA.Plugin.Tests`.

## Release

Pushing a `vMAJOR.MINOR.PATCH.BUILD` tag runs [`release.yml`](.github/workflows/release.yml): it checks
the tag against `AssemblyFileVersion`, publishes the `net8.0-windows` build, zips the DLL, stamps
`manifest.json` with the version and the zip's SHA-256, and attaches both to a GitHub Release.
Submitting the manifest to the NINA plugin registry is manual.

## Trying it inside NINA (Windows)

1. `dotnet publish src/AstroMessengers.NINA.Plugin -c Release -f net8.0-windows -o out/`
2. Copy `out\AstroMessengers.NINA.Plugin.dll` into `%LOCALAPPDATA%\NINA\Plugins\3.0.0\Astro Messengers\`
   (`3.0.0` for every NINA 3.x).
3. Start NINA, open **Plugins → Installed → Astro-Messengers.io Alerts**, sign in. Against a local
   arcsecond-back, set `"server_url"` in `%LOCALAPPDATA%\NINA\PluginData\AstroMessengers\account.json`.
4. In an alert's editor, tick N.I.N.A. and this rig; **Send a test** sends the latest matching event
   (declined unless *Observe test alerts* is on).
