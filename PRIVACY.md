# Privacy Policy — Cosmo Media Player Pro

Effective date: December 15, 2026

This policy covers the Cosmo Media Player Pro desktop app by CosmoLoop, both the Microsoft
Store edition ("Wallpaper - Cosmo Media Player Pro") and the edition published on GitHub.

## In short

- The app has no account, no sign-in, no ads, no analytics and no tracking.
- CosmoLoop does not run a server for the app and does not collect, receive or sell any of
  your data.
- To show lyrics and track details, the app sends the **title and artist of the song that is
  playing** to the public music services listed below. Nothing else about you is sent.

## What stays on your PC

- **Now-playing information.** The app reads the title, artist, album, cover picture, playback
  state and position that your music player shares with Windows. This is used only to draw the
  wallpaper.
- **Sound for the visualizer.** The app listens to what your PC is playing (system audio
  output) to draw the spectrum analyzer. The audio is analysed in memory and is never recorded,
  saved or sent anywhere. The app does not use your microphone.
- **Your settings and background picture.** Settings are saved on your PC. A background picture
  you choose is copied into the app's own folder on your PC so it can be shown.
- **A log file** with technical start-up and error messages is kept in your Windows temporary
  folder. It is not sent anywhere.

## What is sent to other services

These requests contain the song's title and artist (search words), plus what every web request
carries: your IP address and basic technical details such as the browser engine version. They
are made directly from your PC to these services; CosmoLoop does not see them.

| Service | Used for | Sent | Can be turned off |
|---|---|---|---|
| LRCLIB (lrclib.net) | Synced lyrics | Song title and artist | Settings → Lyrics → Karaoke lyrics |
| Apple iTunes Search (itunes.apple.com) | Track details and high-resolution cover | Song title and artist, and the country part of your Windows language setting (for example "KR") to pick the store region | Settings → General → Online track info |
| Deezer API (api.deezer.com) | Track details (album, tempo) | Song title and artist | Settings → General → Online track info |

Cover pictures found this way are downloaded from Apple's and Deezer's image servers. Each
service handles requests under its own privacy policy:

- LRCLIB: https://lrclib.net
- Apple: https://www.apple.com/legal/privacy/
- Deezer: https://www.deezer.com/legal/personal-datas

With both settings turned off, the app makes no internet requests of its own.

**GitHub edition only:** that edition also asks GitHub (api.github.com) whether a newer version
exists and, if you allow it, downloads it from GitHub. The Microsoft Store edition does not do
this; the Microsoft Store installs its updates.

## Children

The app does not knowingly collect any personal information from anyone, including children.

## Changes

If this policy changes, the new version will be posted at this address with a new effective
date.

## Contact

Questions about this policy: open an issue at https://github.com/cosmolabs-kr/Wallpaper/issues
