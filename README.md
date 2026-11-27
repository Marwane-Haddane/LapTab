# LapTab � Edge Glass

LapTab is a portable Windows desktop app with a file-conversion wheel, a screen-edge shelf and a webcam-aligned prompter.

![LapTab shelf, conversion wheel, and prompter](docs/laptab.webp)

## Open LapTab

Use the Windows x64 installer to create a LapTab shortcut on your Desktop. You can also run a portable build from an extracted folder.

Extract the entire ZIP and open `LapTab.exe` from the extracted folder. Keep the accompanying files together. The packaged build targets 64-bit Windows 10 version 2004 or later and Windows 11. It includes the .NET desktop runtime.

Closing the launcher leaves LapTab in the notification area. Use **Open LapTab** to reopen it or **Quit LapTab** to stop the overlays and shortcuts.

| Tool | Use it |
| --- | --- |
| Convert | Hold **Ctrl** as you drag files in Explorer, then release over an output format. Press **Tab** while dragging for image tools and ZIP. **Choose files** also works without a drag. |
| Shelf | Move to the top-center edge or press **Ctrl + Alt + S**. Drop in text, files, links or images. Drag a clipping into another app, create a quick note, or pin items to keep them after quitting. |
| Prompter | Press **Ctrl + Alt + P**. Import a script or paste it in **Edit script**. Start the microphone for voice tracking, use the arrow controls to move manually, or use the Play button for timed scrolling. |

Choose **Output folder** to change where LapTab writes conversions. The default is the source folder. Images dragged directly from a browser go to Downloads by default. LapTab keeps existing files and uses a numbered name when needed.

## Conversion and speech support

- Image tools include PNG, JPG, BMP, rotation, a centered square crop, and edge-connected solid-background removal. WebP encoding is offered when FFmpeg is on `PATH`. Animated images export as stills.
- PDF merging combines rendered pages and images into one PDF. It produces image-based pages. DOCX and PPTX conversions extract text into a new layout, so they are suitable for readable content exports. Exact Office layout, HWP/HWPX and vector image export are outside this build.
- The prompter imports TXT, DOCX, and PDF. PDF import uses a Windows OCR language. Voice tracking uses the installed Windows desktop speech recognizer and only accesses the default microphone after you start it.
- Windows capture exclusion starts enabled for the prompter. Check it with the screen-sharing or recording app you plan to use. The overlay shows whether Windows reports the setting active.

## Build from source

Use the .NET 8 SDK on Windows with the Windows .NET Framework 4.x speech runtime. Open PowerShell in `Source` to build or publish.

```powershell
dotnet build LapTab.csproj
dotnet publish LapTab.csproj -c Release -r win-x64 --self-contained true
./Installer/Build.ps1
```
