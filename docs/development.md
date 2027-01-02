# Building GAIA Code for Windows

Run these commands from the root of this repository in PowerShell 7 on x64 Windows. Install the .NET 10 SDK and Windows App SDK tooling for WinUI 3. For Visual Studio, include the WinUI application development workload.

## Test the trusted device SDK

For SDK development, place a Windows Assistant checkout containing the
trusted-device and failure recovery APIs in `../gaia-windows`. From the
Code checkout, build the interactive app with the sibling project enabled.
The normal [source build](#build-from-source) includes the same features.

```powershell
dotnet build src/GaiaCode.sln -p:UseLocalGaiaSdk=true --configfile src/NuGet.Config
dotnet test src/GaiaCode.Tests/GaiaCode.Tests.csproj -p:UseLocalGaiaSdk=true --no-build
$build = Resolve-Path 'src/GaiaCode.WinUI/bin/Debug/net10.0-windows10.0.22621.0/win-x64'
& "$build/GaiaCode.exe"
```

On a development server with trusted devices enabled, enter the API
endpoint and move to the pairing code field. **Stay signed in on this PC**
should appear unchecked. Close any earlier tray instance before testing.
For an account-free [loopback test](testing.md#trusted-device-smoke), use
the separate smoke build.

The explicit switch prevents another checkout from changing SDK selection.
Default builds, CI and manual builds use the exact SDK source revision
below. The package is built from that source locally. No published package
is required. Run the release helper against the pinned checkout before
packaging. Never distribute smoke builds.

## Build from source

The client uses Gaia.Sdk 4.13.0 from an exact [Gaia.Sdk source revision](https://github.com/gaia-framework/gaia-windows/tree/472b24e9d4a6e75dd84a76978c3551c2eab2e467). Create a separate sibling checkout for that SDK. The helper packs it, restores the solution, builds the app, compares the SDK binary with the fresh build and runs the unit tests.

```powershell
git clone https://github.com/gaia-framework/gaia-windows.git ../windows-sdk-pinned
git -C ../windows-sdk-pinned switch --detach 472b24e9d4a6e75dd84a76978c3551c2eab2e467
$app = 'src/GaiaCode.WinUI/GaiaCode.WinUI.csproj'
./eng/Build-Preview.ps1 -WindowsRepository ../windows-sdk-pinned
dotnet run --project $app --no-build
```

The app maps only `Gaia.Sdk` to the local `artifacts/sdk-feed` and uses NuGet.org for public dependencies. The default cache is under `artifacts/nuget-packages`. Run the helper once before opening `src/GaiaCode.sln`. It checks the exact package reference against the SDK project’s stable version before packing.

After moving XAML files, old compiled controls can remain under `src/GaiaCode.WinUI/bin/<configuration>` even after `dotnet clean`. If the MSI payload check reports extra files, compare the published paths with `Installer/Package.wxs`. Clear stale generated controls in that build output and publish again. Keep the payload check enabled.

If a previous build used a different SDK with the same package number, use a fresh package cache and rerun the helper in the same shell.

```powershell
$env:NUGET_PACKAGES = Join-Path $PWD "artifacts/packages-$([guid]::NewGuid())"
./eng/Build-Preview.ps1 -WindowsRepository ../windows-sdk-pinned -Configuration Release
```

## Solution layout

Open [GaiaCode.sln](../src/GaiaCode.sln) in Visual Studio and select **GaiaCode.WinUI** as the startup project.

| Location | Responsibility |
| --- | --- |
| [GaiaCode.WinUI](../src/GaiaCode.WinUI) | App startup, window lifetime, WinUI resources, keyboard and pointer input, file pickers and dialogs. [Workbench](../src/GaiaCode.WinUI/Views/Workbench) groups the live view with its feature handlers. [Offline](../src/GaiaCode.WinUI/Views/Offline) holds the snapshot window. [Controls](../src/GaiaCode.WinUI/Controls) contains the diff, line gutter and repository access controls. |
| [GaiaCode.Shared](../src/GaiaCode.Shared) | Platform-independent models, snapshot validation, grant and retry logic, observable workbench and offline review view models. The views use compiled bindings to display conversation state, checks and snapshot sections. |
| [GaiaCode.Tests](../src/GaiaCode.Tests) | xUnit tests against the same shared assembly used by WinUI. |
| [GaiaCode.Smoke](../Tests/GaiaCode.Smoke) | Opt-in native smoke checks and a synthetic calendar fixture. The app links the smoke partial classes only when `GaiaSmoke=true`. |
| [Installer](../Installer) | WiX packaging, extracted startup checks and the disposable guest lifecycle test. Build this after publishing the app. |

Read the [architecture guide](architecture.md) for task lifetime, model selection and state ownership. See [native tests](testing.md), [Windows packaging](packaging.md) and [versioning and releases](releases.md) for the respective procedures.
