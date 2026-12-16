# Source and build guide

[English](README.md) | [日本語](README.ja.md)

`src/` contains C# source, WPF XAML, the project file, and tests. `locales/` contains translations. The repository keeps the app and native DLLs in the adjacent `binary/` folder.

## Requirements

Windows 10/11 x64, .NET Framework 4.8, and PowerShell.

The compiler and 97 unit tests do not require a controller or ViGEmBus. The build script also packages native DLLs from the binary release. Running the app requires those DLLs and ViGEmBus.

## Building

Run this inside the `source/` folder:

```powershell
.\Build.ps1
```

The default output is `../binary/`; intermediate files go to `.build/`. Native DLLs in `../binary/native/` are checked against the SHA-256 hashes in [dependencies.json](dependencies.json).

Custom outputs also receive the runtime configuration, translations, native DLLs, instructions, and licenses. Close the app before building if the output path contains its running EXE.

```powershell
.\Build.ps1 -BuildDirectory .\.build -OutputDirectory C:\Build\Switch2XInput
```

## Building from the source-only ZIP

Extract the binary ZIP too, and point the script to its `native` folder. The source package excludes EXE/DLL files and personal settings.

```powershell
.\Build.ps1 -NativeDirectory C:\Downloads\Switch2XInputTray\native
```

The script reports an error if a DLL is missing or its SHA-256 hash does not match. It does not download files or install drivers.

To open the project in Visual Studio, use [src/Switch2XInputTray.csproj](src/Switch2XInputTray.csproj).

## UI rendering and translation

After building, render the Japanese and English settings screens without accessing the controller:

```powershell
.\.build\ProtocolTests.exe --ui .\.build\preview
```

A normal build runs 97 unit tests. The test executable's Windows integration-test arguments are not run automatically.

See [locales/README.txt](locales/README.txt) for translation editing and language-file creation.

### Multiple gamepad buttons

A gamepad binding keeps its first Xbox target in GamepadButton. Multiple-button mode stores the other targets in the optional AdditionalButtons array. Each profile gets its own copy. BackButtonMapper combines the outputs with the physical controls in a single report. The UI tests cover both languages, profile changes, clearing one side and switching back to a single button or keyboard shortcut.

### Per-app profiles

Profiles.cs resolves the foreground executable and handles routing, swaps and key releases. ProfileEditor.cs keeps the unsaved UI draft separate. Existing settings.json files load as Default. Each entry in Profiles stores the full executable path and an independent mapping.

Run .\.build\ProtocolTests.exe --foreground-check on an interactive Windows desktop to test foreground resolution with simulated inputs. This test sends no keys, saves no settings and requires no driver.

## License

The app is licensed under [MIT](LICENSE.txt). Third-party notices and the corresponding libusb source are in [licenses/](licenses/). Native DLL download locations and SHA-256 hashes are recorded in [dependencies.json](dependencies.json).
