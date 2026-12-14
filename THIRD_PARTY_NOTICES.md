# Third-party notices

ZaxLet is built on the components below. Each keeps its own license.

| Component | Used for | License | Source |
|---|---|---|---|
| QRCoder 1.6.0 (Raffael Herrmann) | QR codes for phone pairing | MIT | https://github.com/codebude/QRCoder |
| PDFsharp 6.2.4 (empira Software GmbH) | PDF image recompression | MIT | https://github.com/empira/PDFsharp |
| softcam 1.8.1 (tshino) | Virtual camera (DirectShow), compiled from source into `softcam.dll` | MIT, text in [docs/licenses/softcam-MIT.txt](docs/licenses/softcam-MIT.txt) | https://github.com/tshino/softcam |
| pinyin-data 0.16.0 (mozillazg) | Character to pinyin table, downloaded with the optional Latin script pack (first reading of each CJK character, stored as `pinyin.gz`) | MIT, text in [docs/licenses/pinyin-data-MIT.txt](docs/licenses/pinyin-data-MIT.txt) | https://github.com/mozillazg/pinyin-data |
| ZXing core 3.5.3 (ZXing authors) | QR scanning for phone pairing in the Android app, bundled as `android/lib/core-3.5.3.jar` | Apache-2.0 | https://github.com/zxing/zxing |
| Microsoft.Windows.SDK.NET, WinRT.Runtime | Windows media session (SMTC), notifications | MIT (Microsoft) | https://github.com/microsoft/CsWinRT |
| Concentus 2.2.3 (Logan Stromberg) | Opus audio decoding for phone audio stream | BSD-3-Clause (Opus/Xiph license) | https://github.com/lostromb/concentus |
| Microsoft.Web.WebView2 1.0.4370.26 (Microsoft) | Embedded browser window for YouTube and Spotify. Optional addon: downloaded from nuget.org (SHA-256 checked) only when you ask for it, not part of the installer. Uses the Edge WebView2 runtime already installed in Windows | BSD-3-Clause-style (LICENSE.txt in the package) | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| Simple Icons (path data for the YouTube, Spotify, WhatsApp, Discord and Google Meet logos, in `Core/BrandIcons.cs`) | Service buttons and web window icons. The logos are trademarks of their owners | CC0-1.0 | https://github.com/simple-icons/simple-icons |

## Optional downloads (not redistributed)

These are fetched on the user's request from Settings > Add-ons, checked against a pinned SHA-256, and stored under `%LOCALAPPDATA%\ZaxLet`. They are not part of this repository or of the installer.

| Add-on | Source | Note |
|---|---|---|
| LibNMeCab 0.10.1 and IPAdic dictionary | nuget.org | Kanji to romaji. Each package carries its own license terms. |
| ffmpeg (gyan.dev build) | gyan.dev | Media tools (optional add-on). Licensed under the LGPL/GPL terms of that build. |
| uBlock Origin Lite (uBOLite MV3) | github.com/uBlockOrigin/uBOL-home | Optional WebView2 ad-blocking extension (downloaded on user request, not bundled). Licensed under GPL-3.0. |
| U2-NetP ONNX (`u2netp.onnx`, rembg) | github.com/danielgatis/rembg | Optional AI background removal model (downloaded on user request, not bundled). Licensed under Apache-2.0. |
| whisper.cpp + `ggml-tiny.bin` | github.com/ggml-org/whisper.cpp & huggingface.co/ggerganov/whisper.cpp | Optional offline voice dictation CLI and model (downloaded on user request, not bundled). Licensed under MIT. |

## Online services

Lyrics and other data come from third-party services (LRCLIB, LyricsPlus, NetEase Cloud Music, QQ Music, Kugou, Open-Meteo, ipwho.is, OpenStreetMap Nominatim). ZaxLet is not affiliated with any of them and queries them only as described in the README.
