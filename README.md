# Dual Speakers

Play Windows audio through two or more outputs at once. **One portable EXE. No VB-CABLE installation required.**

**[Download DualSpeakers.exe](https://github.com/superthunder-afk/DualSpeakers/releases/latest/download/DualSpeakers.exe)** · [Releases and checksums](https://github.com/superthunder-afk/DualSpeakers/releases/latest)

## Get started

Use 64-bit Windows with .NET Framework 4.8 and two or more enabled playback devices. If you are upgrading, exit the old version from the tray first.

1. Download and open `DualSpeakers.exe`. The EXE is unsigned. You can also build it from source below.
2. Check two or more speakers. Click **Refresh** if you just connected a device.
3. Leave **Main output** on the suggested speaker or choose another checked device.
4. Click **Start** and play audio. If your player is pinned to a specific output, switch it to **Default**.
5. Click **Stop** to stop mirroring and restore the previous output. Normal Windows playback continues.

Closing the window hides the app in the system tray. Right-click the tray icon to turn playback on or off, reopen the controls, or exit. The Windows taskbar menu also offers **Turn on** and **Turn off**.

## If you hear an echo

Windows plays audio directly through the main speaker. The app copies that audio to the other speakers using Windows WASAPI loopback. Each mirror needs a short buffer. The app follows device clocks to reduce drift, but the main speaker can still play first. Bluetooth and hardware processing can add further delay.

- If the main speaker plays first, click **Stop**, swap **Main output**, and start again. Direct mode cannot delay the main speaker.
- If a mirrored speaker plays first, open **Adjust speaker timing** and add delay to that speaker. Use the 1 ms buttons or type a value from 0 to 500 ms.
- If you already use [VB-CABLE](https://vb-audio.com/Cable/), the optional **VB-CABLE** entry under **Main output** lets you delay every speaker independently. This adds buffering. The option appears when the standard CABLE Input device is enabled under its original name.

The app sends stereo audio. For best results, use stereo devices at 48 kHz. Exclusive-mode playback or protected streams may not be available to loopback. If a device disconnects, stop playback, click **Refresh**, and select the available devices again.

## What changes on your PC

If needed, Dual Speakers temporarily switches the Windows default media output to the selected main device. The app reads that device's playback mix, including sounds from other programs using the same output. It does not open a microphone, save audio files, or send audio over the network. In optional cable mode, other apps listening to the virtual cable can receive the same audio. If the app closes unexpectedly, choose your regular speakers in Windows sound settings.

Device selections and delays are stored locally in `%LOCALAPPDATA%\DualSpeakers\choices.txt`. Stop the app before deleting that file to reset preferences.

## Build from source

On 64-bit Windows with .NET Framework 4.8, run this command in PowerShell from the repository folder.

```powershell
.\Build.ps1
```

The script uses the .NET Framework C# compiler and the WPF assemblies installed with Windows. It creates `DualSpeakers.exe` in the same folder. No NuGet packages are needed.

## Command line

| Command | Action |
| --- | --- |
| `DualSpeakers.exe /show` | Open the controls |
| `DualSpeakers.exe /on` | Start with the saved outputs |
| `DualSpeakers.exe /off` | Stop playback and keep the app available |
| `DualSpeakers.exe /exit` | Stop playback and quit |
