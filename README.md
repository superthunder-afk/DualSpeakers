# Dual Speakers

Play audio through two or more speakers or headphones at the same time on Windows 10 and 11. **One portable EXE. No VB-CABLE installation required.**

**[Download DualSpeakers.exe](https://github.com/superthunder-afk/DualSpeakers/releases/latest/download/DualSpeakers.exe)** · [Releases and checksums](https://github.com/superthunder-afk/DualSpeakers/releases/latest)

[Website](https://speakers.d1vy.in) · [Personal use license](LICENSE)

[Windows dual audio setup guide](https://speakers.d1vy.in/play-audio-on-two-devices/) · [Fix speaker echo and delay](https://speakers.d1vy.in/fix-speaker-delay/)

## In-app updates

Starting with v3.5, Dual Speakers checks GitHub for a newer stable release shortly after opening and every 24 hours while running. Click **Update & restart** when ready. Playback pauses briefly and resumes if it was on. The app keeps your speaker settings, calibration and startup path. Use a writable folder. The previous EXE is kept next to the app with a `.previous` suffix.

Version 3.4 and earlier require one final manual upgrade. Exit from the tray, download the new EXE and replace the old one at the same path.

Uncheck **Automatically check GitHub for updates** to turn off scheduled checks. **Check for updates** still works on demand. Update requests go to GitHub, which receives the app version and normal connection information. Speaker preferences and audio stay local. Downloads are checked against GitHub's SHA-256 digest, asset size and assembly identity. The EXE is unsigned. Only install updates if you trust this repository.

## Get started

Use 64-bit Windows with .NET Framework 4.8 and two or more enabled playback devices. If you are upgrading, exit the old version from the tray first.

1. Download and open `DualSpeakers.exe`. The EXE is unsigned. You can also build it from source below.
2. Check two or more speakers. Click **Refresh** if you just connected a device.
3. Leave **Main output** on the suggested speaker or choose another checked device. By default, the app favors a main output with a longer processing period so faster devices can mirror it. A saved choice takes priority.
4. Click **Start** and play audio. If your player is pinned to a specific output, switch it to **Default**.
5. Click **Stop** to stop mirroring and restore the previous output. Normal Windows playback continues.

Closing the window hides the app in the system tray. Right-click the tray icon to turn playback on or off, reopen the controls, or exit. The Windows taskbar menu also offers **Turn on** and **Turn off**.

## Start with Windows

Keep the EXE in a permanent folder. Select your speakers and check **Start in the background with Windows**. At your next sign-in the app starts in the tray, restores your last selected outputs and uses your saved timing. It never runs calibration tones at sign-in. If a saved device is unavailable, the app retries for two minutes and then stays idle. Connect the device, open the tray controls, click **Refresh**, then **Start**.

Uncheck the box to disable startup. If you move the EXE, toggle the option off and on again to register the new path.

## Auto-calibrate

1. Select your speakers and pause music, games and other audio. In direct mode, Auto-calibrate may switch and save a different main output. To keep a specific main output, use manual timing controls instead.
2. Click **Auto-calibrate**. The app starts playback if needed and plays three quiet test sounds. Leave playback running until the result appears.
3. If a correction is needed, the app tries it and plays three more sounds to verify the change. It saves an improvement locally. Canceling, an unreliable reading or a failed check restores your previous timing.

The test compares Windows playback timestamps. It uses no microphone and keeps test audio only in memory. It cannot measure the room, speaker electronics or Bluetooth processing after the sound leaves Windows. Run it again after changing your speakers or main output. If a test fails, check for muted devices, pause other audio and try again.

## If you hear an echo

Windows plays audio directly through the main speaker. Dual Speakers copies the mix to other speakers using Windows WASAPI loopback. Version 3.1 requests a shorter shared audio period on compatible mirrored outputs and tracks their clocks to reduce drift. If the driver or another application prevents this, playback falls back to standard buffering.

- If the main speaker plays first, open **Adjust speaker timing**. On low-latency mirrors, try a small negative adjustment in 1 ms steps. You can type fractional values down to −8 ms. This uses available buffer time and cannot play audio before Windows supplies it. A standard-buffer fallback ignores negative values.
- If the mirror plays first, add delay to it. You can enter up to 500 ms. **Reset delays** clears all adjustments.
- If the controls cannot bring the devices into sync, click **Stop**, swap **Main output**, and start again. Direct mode cannot delay the main speaker.
- If you already use [VB-CABLE](https://vb-audio.com/Cable/), the optional **VB-CABLE** entry under **Main output** lets you delay every speaker independently. This adds buffering. The option appears when the standard CABLE Input device is enabled under its original name.

Use stereo devices at 48 kHz for the low-latency path. Matching digital timing cannot guarantee acoustic sync. Bluetooth, speaker processing and listening distance all affect the sound you hear. Exclusive-mode playback or protected streams may not be available to loopback. If a device disconnects, stop playback, click **Refresh**, and select the available devices again.

## What changes on your PC

If needed, Dual Speakers temporarily switches the Windows default media output to the selected main device. The app reads that device's playback mix, including sounds from other programs using the same output. It does not open a microphone, save audio files, or send audio over the network. In optional cable mode, other apps listening to the virtual cable can receive the same audio. If the app closes unexpectedly, choose your regular speakers in Windows sound settings.

Device selections and delays are stored locally in `%LOCALAPPDATA%\DualSpeakers\choices.txt`. Stop the app before deleting that file to reset preferences.

## Build from source

On 64-bit Windows with .NET Framework 4.8, run this command in PowerShell from the repository folder.

```powershell
.\Build.ps1
```

The script uses the .NET Framework C# compiler and the WPF assemblies installed with Windows. It creates `DualSpeakers.exe` in the same folder. No NuGet packages are needed.

### Publish an update

Increase AssemblyVersion in App.cs, for example to `3.6.0.0`, then run Build.ps1. Create a new stable GitHub release with the matching tag `v3.6.0`, attach the resulting `DualSpeakers.exe` under that exact name, and mark the release as latest. Verify that GitHub reports a SHA-256 digest for the uploaded asset. The updater ignores drafts, prereleases and older versions. A source commit alone does not trigger an update.

## Command line

| Command | Action |
| --- | --- |
| `DualSpeakers.exe /show` | Open the controls |
| `DualSpeakers.exe /on` | Start with the saved outputs |
| `DualSpeakers.exe /off` | Stop playback and keep the app available |
| `DualSpeakers.exe /exit` | Stop playback and quit |

## License

Dual Speakers is source available for personal, noncommercial use. You may study, build and modify it for yourself. Sales, paid bundles and commercial use require prior written permission from superthunder-afk. Share the official download link. See the [full terms](LICENSE).
