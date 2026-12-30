LineLens 0.8.5 for Windows x64 - unsigned offline OCR preview
https://github.com/WhatsFish/LineLens/releases/tag/windows-v0.8.5

On Windows 11 22H2 or newer, use Extract All, then double-click LineLens.cmd.
Keep the entire folder together. You can also open app\LineLens.exe directly.
The .NET 10 desktop runtime, CPU OCR models and ONNX Runtime are included.
No SDK, Windows OCR language pack or model download is required.
Exit any previous copy from its tray menu before starting this one so that
the video shortcuts are available. Settings shows the version and build ID.
Settings can check for joint releases and Windows preview patches. Automatic
checks at startup can be disabled. Only an explicit upgrade downloads Setup.
The installer leaves this portable folder intact. Use Start after installing.

Try the built-in sample from the local capture menu, then choose subtitle
recognition from the same menu. This step does not contact a model service.
Expect "We decided to call it a day." You can paste a sentence instead.

CPU inference needs Microsoft Visual C++ x64 v14.44 or newer. If missing,
download and install the official Microsoft runtime from
https://aka.ms/vs/17/release/vc_redist.x64.exe then restart LineLens.
The public ZIP does not include the installer. Setup may require admin rights.
The local capture menu lets you switch to Windows OCR for this run only.
That fallback needs English (US) OCR and is not guaranteed to work without
Windows package identity. Stop following before switching.

The app can reuse saved settings or discover Magpie on this computer.
Review the service and model in Settings and explicitly
allow sending text before using AI. Local gateways may forward text. Uncheck
the permission and save to cancel queued requests and revoke access. This
cannot recall text already sent.
Use the home buttons to study a sentence, look up a word or copy the selected
card. The compact panel also offers word lookup in its overflow menu.
Star a point to save it locally. Open the notebook to edit notes or export a
JSON backup before moving to a new computer. MaiMemo sync is optional and
requires an explicit connection. Only eligible terms are sent to MaiMemo.
Alt+1 studies the foreground video. Alt+2 starts or stops following it.
If either key is taken, the app tries Ctrl+1 and Ctrl+2 together. Check the
home screen or standby bar for active shortcuts. Change them in Settings.

Study uses the selected model and up to eight prior captions from the same
video. AI extraction defaults on when you start following with an authorized model.
For local recognition only, turn it off in the window picker before selecting
a video. The picker and follow panel remember the same choice across restarts.
Unmatched suggestions are skipped without blocking later captions.
Provider usage charges may apply. See licenses for component terms.
