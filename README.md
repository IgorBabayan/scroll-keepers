# ScrollKeeper – Cross-Platform ESO Addon Manager

**A free, open-source addon manager for The Elder Scrolls Online (ESO), and a modern alternative to Minion built with Avalonia UI for Windows, Linux and macOS.**

[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-0078D4)](https://github.com/IgorBabayan/scroll-keepers) [![Avalonia UI](https://img.shields.io/badge/UI-Avalonia-8B44AC)](https://avaloniaui.net/) [![Release](https://img.shields.io/github/v/release/IgorBabayan/scroll-keepers)](https://github.com/IgorBabayan/scroll-keepers/releases/latest) [![License](https://img.shields.io/github/license/IgorBabayan/scroll-keepers)](LICENSE) [![Downloads](https://img.shields.io/github/downloads/IgorBabayan/scroll-keepers/total)](https://github.com/IgorBabayan/scroll-keepers/releases)

[Official website](https://igorbabayan.github.io/scroll-keepers/) · [Download latest release](https://github.com/IgorBabayan/scroll-keepers/releases/latest) · [Download via GameDock](https://github.com/IgorBabayan/game-dock) · [Report an issue](https://github.com/IgorBabayan/scroll-keepers/issues)

![ScrollKeeper cross-platform ESO addon manager](docs/images/browse-addons.png)

## Overview

ScrollKeeper helps ESO players discover, install and organize addons and shared libraries from a modern cross-platform desktop interface built with C# and Avalonia UI. Instead of manually downloading archives and tracking dependencies, browse the addon catalog, inspect addon information and manage your installed collection in one place.

## Supported platforms and technology

| Platform | Target |
| --- | --- |
| Windows | Native desktop |
| Linux | Desktop (ESO via a compatible game setup) |
| macOS | Desktop |

Built with C#, .NET and [Avalonia UI](https://avaloniaui.net/). Check GitHub Releases for available packages. The addon manager does not itself provide game compatibility on Linux.

## Features

| Feature | Description |
| --- | --- |
| Addon discovery | Search by name, author or category; sort by popularity, recent updates or name. |
| One-click installation | Install directly from the catalog. |
| Dependency handling | Install recognized required libraries alongside addons. |
| Installed collection | View addons and libraries in separate collapsible sections. |
| Addon details | Inspect descriptions, versions, authors, categories, changelogs and download statistics. |
| Screenshot viewer | Browse addon pictures inside the app. |
| Dependency-aware removal | Review selected folders and unused shared libraries before removal. |
| Refresh controls | Reload the catalog or installed collection. |
| ESOUI integration | Open original addon pages directly. |
| Dark interface | Clear status indicators and installation notifications. |

## Download

### Direct download

Visit [GitHub Releases](https://github.com/IgorBabayan/scroll-keepers/releases/latest) and select the available build for your operating system (Windows, Linux or macOS). Release availability may vary by platform.

### Download via GameDock

Visit [GameDock](https://github.com/IgorBabayan/game-dock), the launcher for related gaming utilities, to access the launcher-based download option.

## Screenshots

### Browse ESO addons

![Search and sort ESO addons in ScrollKeeper](docs/images/browse-addons.png)

### Install addons and dependencies

![Installation confirmation with required ESO libraries](docs/images/install-success.png)

### Installed addons and libraries

![Installed collection with separate library section](docs/images/installed-addons.png)

### Addon information

![Addon description, version and changelog](docs/images/addon-details.png)

### Picture gallery

![ESO addon screenshot gallery](docs/images/screenshot-gallery.png)

### Dependency-aware removal

![Removal confirmation listing folders and unused libraries](docs/images/remove-addon.png)

## Getting started

1. Download and open ScrollKeeper.
2. Confirm the configured ESO addon directory. A typical Windows path is `Documents\Elder Scrolls Online\live\AddOns` (your Documents location may differ). On Linux and macOS, select the AddOns folder for your ESO installation; its location depends on your game setup.
3. Open Browse and search for an addon.
4. Inspect its details and click Install.
5. Review the installation notification and required libraries.
6. Use Installed to manage your collection or refresh the installed list.

> Close ESO before changing or removing addon files. Review removal confirmations, especially when you have manually installed or modified addons.

## Frequently asked questions

### Is ScrollKeeper a Minion alternative?

Yes. ScrollKeeper provides an alternative workflow for ESO addon discovery, installation and organization across supported desktop platforms.

### Which platforms are supported?

ScrollKeeper is a cross-platform application built with Avalonia UI, targeting Windows, Linux and macOS. Consult the release page for available builds for your operating system.

### Is ScrollKeeper free?

Yes. ScrollKeeper is open source under the MIT license.

### Can ScrollKeeper install required libraries?

Yes, when the addon requirements are recognized. Installed libraries appear in the installation summary and Libraries section.

### Can I see the original ESOUI listing?

Yes. Open the addon details and choose the ESOUI link.

### How do I remove addons?

Use the remove control in Installed and review the folders and unused libraries identified before confirming.

## Support and contributing

Bug reports, suggestions and pull requests are welcome. Use [GitHub Issues](https://github.com/IgorBabayan/scroll-keepers/issues) and include the app version, operating system and version, reproduction steps and relevant error messages or screenshots. Browse [pull requests](https://github.com/IgorBabayan/scroll-keepers/pulls) to contribute.

## Credits

Thanks to [ESOUI](https://www.esoui.com/), addon authors and the Elder Scrolls Online community.

## License

[MIT License](LICENSE).

## Disclaimer

ScrollKeeper is an unofficial community project. It is not affiliated with, sponsored by or endorsed by ZeniMax Online Studios or Bethesda Softworks. The Elder Scrolls Online and related names are trademarks of their respective owners.
