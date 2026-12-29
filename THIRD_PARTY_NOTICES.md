# Third-party components

The [MIT license](LICENSE) covers GAIA Code's own source. Dependencies retain
their respective licenses and attribution requirements.

The WinUI app and its shared library declare their direct dependencies in
[GaiaCode.WinUI.csproj](src/GaiaCode.WinUI/GaiaCode.WinUI.csproj) and
[GaiaCode.Shared.csproj](src/GaiaCode.Shared/GaiaCode.Shared.csproj). They include
Windows App SDK, H.NotifyIcon, NAudio, AngleSharp, Markdig and CommunityToolkit.Mvvm.
The build obtains Gaia.Sdk from the pinned [GAIA Windows](https://github.com/gaia-framework/gaia-windows)
checkout. That project's [license](https://github.com/gaia-framework/gaia-windows/blob/main/LICENSE.md)
applies to the SDK.

Before [packaging](docs/packaging.md), review the resolved NuGet packages in each
project's `obj/project.assets.json` and the files included in the MSI. Preserve the
applicable copyright, license and notice files with redistributed components.
