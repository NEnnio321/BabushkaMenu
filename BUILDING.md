# Building

## The mod (`mod/`)

Needs the [.NET SDK](https://dotnet.microsoft.com/download) (6 or newer) and Red Life with MelonLoader 0.7.3 installed.
Start the game once with MelonLoader so it generates `MelonLoader\Il2CppAssemblies` — the project compiles against those
files from **your own** install. They are the game's code, so never commit them.

```
cd mod
dotnet build -c Release
```

- Game in another library: `dotnet build -c Release -p:RedLifeDir="D:\SteamLibrary\steamapps\common\Red Life"`
- Copy straight into Mods: add `-p:CopyToMods=true`

Output: `mod/bin/Release/net6.0/BabushkaMenu.dll`

### Custom sounds (optional)

The repo uses sounds synthesized in code (`Sfx.cs`). To use your own, create `mod/SfxData.cs` (git-ignored):

```csharp
namespace BabushkaMenu
{
    static class SfxData
    {
        public const string Click = "...";   // base64 of 48 kHz mono 16-bit little-endian PCM
        public const string Swosch = "...";
    }
}
```

Make the PCM with ffmpeg, e.g. `ffmpeg -i click.mp3 -ac 1 -ar 48000 -f s16le click.raw`, then base64-encode it.
The project picks the file up automatically. Only commit sounds you have the rights to share.

## The installer (`installer/`)

Native Win32 + GDI+, built with MinGW-w64 (Linux, or the MSYS2 MINGW64 shell on Windows).

1. Build the mod first. `build.sh` copies `BabushkaMenu.dll` in and embeds it in the exe.
2. `cd installer && ./build.sh`

`click.wav` / `swosch.wav` come from `python tools/make_sounds.py` (same synth as the mod).
Output: `installer/BabushkaMenuSetup.exe`

## Releasing

Attach `BabushkaMenuSetup.exe` and `BabushkaMenu.dll` to a GitHub release. Don't commit binaries to the repo.
