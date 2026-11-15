# Tele-Prompter
Perhaps the best and easiest-to-use free teleprompter software available

I spent a long time looking for a teleprompter that is easy to use, offers the features that have proven important to me in practice, and is also free and straightforward to install. After many years of hands-on experience, I had a fairly clear idea of what matters to me in a teleprompter. Since I couldn’t find a suitable solution, a solution of my own gradually took shape.

The user interface is available in German or English. Word documents are supported directly, and texts can also be edited directly in the controller. Stream Deck and ShuttleXpress are supported without any additional drivers.

![Tele-Prompter controller with document editor, settings and live preview](docs/teleprompter.png)

## Features

- Separate controller and presenter windows, with second-screen support.
- German and English interface.
- Import Word `.docx` and plain text files; edit text in the controller and export to Word.
- Adjustable scrolling speed, font size, text width, alignment and colour. (Mouse, Keyboard, Streamdeck, ShuttleXpress)
- Mirroring and rotation for teleprompter displays.
- Cue markers, document library and controller preview.
- Direct Stream Deck and ShuttleXpress integration.
- HTTP controls for integrations such as Bitfocus Companion.

## Download and installation

1. Open the [latest release](https://github.com/peteraellig/Tele-Prompter/releases/latest).
2. Download **Tele-Prompter-Setup-1.0.2.2-win-x64.exe**.
3. Run the installer and start **Tele-Prompter** from the Start menu.

Requires Windows 10/11, 64-bit (x64). The .NET runtime is included. Microsoft Edge WebView2 Runtime is required; the installer includes Microsoft's bootstrapper and installs it when missing (internet access required for that download).

Installation is per user and does not require administrator rights. The installer is not digitally signed; Windows may display a publisher or SmartScreen warning. Uninstall through Windows Settings → Apps. User-created documents and preferences are retained when uninstalling.

## Getting started

The [German and English user guide (PDF)](docs/Teleprompter_user_guide.pdf) includes illustrated controls and the HTTP API reference. It is also included in the installer.

Connect your presenter display, then launch the application. Select German or English in the controller. Load a Word or text document, or enter text directly, and apply it to the display. Adjust the text size, scrolling speed and mirror settings as needed, then start playback.

The application communicates directly with supported USB controllers. Close other software that is using the same Stream Deck or ShuttleXpress if the device cannot be opened.

## Local data and network controls

Documents are stored in the `documents` folder inside the per-user installation directory (`%LOCALAPPDATA%\Programs\Tele-Prompter`). WebView2 preferences and any local crash log are also stored beside the application. Release packages do not contain saved documents, browser profiles or development-machine settings.

The HTTP API is enabled by default on TCP port **8090** and listens on local network interfaces. It has no authentication. Use it only on a trusted network; disable it with the API switch in the controller when not needed. The installer does not create a firewall exception. The port is configurable in the controller.

## Build from source

Install the .NET 10 SDK and Inno Setup 7 on Windows, then run:

```powershell
.\installer\build.ps1
```

The script builds a self-contained Windows x64 release, downloads the signed Microsoft WebView2 bootstrapper, includes dependency license notices and creates the installer in `artifacts\installer`. It does not run tests or benchmarks. When changing package versions, update the bundled third-party notices and license files as well.

## License

This project's source code is licensed under the [BSD Zero Clause License (0BSD)](LICENSE). Third-party components retain their own licenses; the installer includes their notices in `THIRD-PARTY-NOTICES.txt` and `third-party-licenses`.

## Network security / Netzwerksicherheit

**English:** The HTTP remote-control API has no password protection and transmits data without encryption. When the API is enabled, anyone who can reach its network port can control the teleprompter and retrieve the currently loaded text. Use network remote control only on closed, trusted production networks. On public or shared networks, such as guest Wi-Fi, turn the API off in the controller. Local operation with the keyboard, mouse, Stream Deck or ShuttleXpress does not require the API.

**Deutsch:** Die HTTP-Fernsteuerung (API) hat keinen Passwortschutz und überträgt Daten unverschlüsselt. Bei aktivierter API kann jeder, der ihren Netzwerkport erreicht, den Teleprompter steuern und den aktuell geladenen Text abrufen. Verwenden Sie die Netzwerk-Fernsteuerung deshalb nur in geschlossenen, vertrauenswürdigen Produktionsnetzwerken. Schalten Sie die API in öffentlichen oder gemeinsam genutzten Netzwerken, etwa einem Gäste-WLAN, in der Steuerung aus. Für die lokale Bedienung mit Tastatur, Maus, Stream Deck oder ShuttleXpress wird die API nicht benötigt.
