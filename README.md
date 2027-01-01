# Dual Speakers

Play Windows audio through two or more outputs at once. Choose your devices, start playback, and adjust the delay for each speaker if you hear an echo.

**[Download DualSpeakers.exe](https://github.com/superthunder-afk/DualSpeakers/releases/latest/download/DualSpeakers.exe)** · [Releases and checksums](https://github.com/superthunder-afk/DualSpeakers/releases/latest)

## Get started

You need 64-bit Windows, .NET Framework 4.8, two or more enabled playback devices, and [VB-Audio VB-CABLE](https://vb-audio.com/Cable/). The virtual cable is a separate driver and is not included in the download.

1. Install VB-CABLE using the manufacturer's instructions. Keep the standard **CABLE Input (VB-Audio Virtual Cable)** playback device enabled under its original name. Set it to stereo, 48 kHz in Windows sound settings.
2. Run `DualSpeakers.exe`. The standalone EXE is unsigned. You can also build it from source below.
3. Select two or more speakers. Click **Refresh** if you just connected a device.
4. Click **Start**. Apps using the Windows default output will play through the selected devices. If a player is pinned to a specific device, switch it to **Default**.
5. Click **Stop** to restore your previous output and change the selection.

Closing the window hides the app in the system tray. Right-click the tray icon to turn playback on or off, reopen the controls, or exit. The Windows taskbar menu also offers **Turn on** and **Turn off**.

## Timing and limitations

The app uses Windows audio timestamps to compensate for clock drift between devices. It adds buffering, so you may notice a delay in games or live monitoring. Windows cannot measure the time sound takes to travel from a speaker to your seat.

Open **Adjust speaker timing** and add delay to the speaker you hear first. The buttons change the delay by 1 ms. You can also enter a number from 0 to 500 ms. Bluetooth latency can vary during playback. Perfect acoustic sync is not guaranteed.

If an output disconnects, stop playback, click **Refresh**, and select the available devices again. If Windows stays on CABLE Input after an unexpected shutdown, select your regular speakers from the Windows output menu.

## What changes on your PC

While running, Dual Speakers switches the default media output to CABLE Input and reads its playback mix through WASAPI loopback. It sends the mix to each selected output and uses output packet timestamps for timing. The app does not open a microphone, save audio files, or send audio over the network. Other apps listening to VB-CABLE can receive the same audio.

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
