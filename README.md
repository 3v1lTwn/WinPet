# WinPet 🐾

**Turn your real pet into an animated, interactive Windows desktop companion — 100% free, 100% offline, and zero API keys required.**

> Looking for macOS? Check out the sister project **[MacPet](https://github.com/3v1lTwn/MacPet)**!

<p align="center">
  <a href="https://github.com/3v1lTwn/WinPet/releases/latest">
    <img src="https://img.shields.io/badge/Download-WinPet.exe%20(Windows%2010%2F11)-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="Download WinPet.exe" />
  </a>
  <a href="https://github.com/sponsors/3v1lTwn">
    <img src="https://img.shields.io/badge/Sponsor-GitHub%20Sponsors-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white" alt="GitHub Sponsors" />
  </a>
  <a href="https://buymeacoffee.com/3v1lTwn">
    <img src="https://img.shields.io/badge/Buy%20Me%20a%20Coffee-Support-FFDD00?style=for-the-badge&logo=buymeacoffee&logoColor=black" alt="Buy Me a Coffee" />
  </a>
</p>

<p align="center">
  <a href="https://github.com/3v1lTwn/WinPet/actions/workflows/ci.yml">
    <img src="https://github.com/3v1lTwn/WinPet/actions/workflows/ci.yml/badge.svg" alt="CI" />
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?logo=windows" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/.NET-8.0%20WPF-512BD4?logo=dotnet&logoColor=white" alt=".NET 8 WPF" />
  <img src="https://img.shields.io/badge/API%20Keys-None-22c55e" alt="Zero API Keys" />
  <img src="https://img.shields.io/badge/License-MIT-blue" alt="MIT License" />
</p>

<p align="center">
  <img src="docs/demo.gif" alt="WinPet Windows 10/11 Desktop Demo" width="760" />
</p>

WinPet is a lightweight, native **C# / .NET 8 WPF** Windows system-tray desktop pet app. Generate a **4×3 (12-pose)** sprite sheet of your real cat, dog, bird, or any pet using any free AI tool (**Gemini**, **ChatGPT**, **Claude**, etc.), drop the image into **WinPet Studio**, and watch your pet automatically slice every pose, remove the white background locally, and come alive across your Windows desktop!

---

## ✨ Features

- **100% Free, 100% Offline, Zero API Keys**: No accounts, no API keys, no subscriptions, and zero network requests inside the app.
- **Standard 4×3 (12-Pose) Animation Engine**: Automatic on-device sprite slicing, border-seeded white background removal (preserving white fur!), white-edge defringing, shared body-height scaling, smooth crossfade blending, and distance-driven gait phase (zero foot sliding or moonwalking).
- **Living Mode, Smart Window Climbing & Occlusion**: Toggle **Living Mode** and watch your pet leap onto floating window corners, climb up their edges onto title bars, walk across visible foreground windows (automatically ignoring hidden background windows via Win32 `EnumWindows` occlusion), and hop down to chase toys or treats.
- **Seamless Multi-Monitor Crossing**: Pets walk automatically across connected Windows displays.
- **Throwable Tennis Ball & Biscuit Treat**: Toss a shaded bouncing ball (`🎾`) — grab and throw it with your mouse off open windows — or drop a biscuit treat (`🦴`) from the system tray, Studio, or right-click menu.
- **Interactive Gestures**: Click to hop with hearts, rub/hover back-and-forth to pet (120Hz-safe), drag & toss with gravity, Follow Mouse mode, and Multi-Pet desktop support.
- **Cross-Platform `.winpet` / `.macpet` Archives**: Export and import multi-pose pet packs seamlessly between Windows (WinPet) and macOS (MacPet).
- **System Tray App & Windows Startup**: Lives quietly in the Windows taskbar notification area with optional Launch at Windows Startup.

---

## 🛠️ Quick Start

### Option 1: Download Prebuilt `WinPet.exe` (Easiest)

1. Click **[Download WinPet.exe](https://github.com/3v1lTwn/WinPet/releases/latest)** and unzip `WinPet-v1.0.0-win-x64.zip`.
2. Run `WinPet.exe` (single-file self-contained Windows x64 app — no .NET runtime install required!).

### Option 2: Build from Source on Windows

```powershell
git clone https://github.com/3v1lTwn/WinPet.git
cd WinPet
dotnet test
dotnet run --project src/WinPet/WinPet.csproj
```

---

## 📄 License

MIT License — see [LICENSE](LICENSE) for full details.
