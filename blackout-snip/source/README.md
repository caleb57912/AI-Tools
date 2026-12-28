<div align="center">

# 🛠️ Source code

**For anyone who wants to read, check or build the app. To just use it, go to the [tool's page](../README.md).**

[← Blackout Snip](../README.md)

</div>

---

The app is written in C# with Windows Forms and targets .NET Framework 4.6.2, so it runs on Windows without installing anything. Nothing from outside Windows ships with it.

## 🧭 What each file does

| File | What it does |
|---|---|
| [`ScrubFile.cs`](ScrubFile.cs) | Picks the right reader for a file, saves the clean copy and checks it |
| [`PictureFile.cs`](PictureFile.cs), [`WindowsPictures.cs`](WindowsPictures.cs) | Photos and pictures |
| [`PdfFile.cs`](PdfFile.cs), [`PdfWriter.cs`](PdfWriter.cs) | Draws PDF pages with Windows' own reader, and writes a new PDF that holds only pictures |
| [`OfficeFile.cs`](OfficeFile.cs) | Word, Excel and PowerPoint |
| [`MediaFile.cs`](MediaFile.cs) | Audio and video |
| [`InternetMark.cs`](InternetMark.cs) | Keeps Windows' "came from the internet" mark on clean copies, so Office stays careful with them |
| [`Picture.cs`](Picture.cs) | Holds pixels, erases them and checks saved pictures |
| [`Canvas.cs`](Canvas.cs), [`ScreenPicker.cs`](ScreenPicker.cs) | The preview you draw on, and the screen capture |
| [`MainForm.cs`](MainForm.cs), [`Theme.cs`](Theme.cs) | The window, colors and buttons |
| [`BlackoutSnip.csproj`](BlackoutSnip.csproj) | Build settings and version number |
| `app.ico`, `window.ico`, `app.manifest` | Icons and Windows settings |

Start with `ScrubFile.cs`. Settings you can change are in the **VARIABLES** block at the top of each file.

## 💡 Why it works

- **Pictures and PDFs** are rebuilt from the pixels you can see, so hidden data has no way to come along.
- **Black boxes** overwrite the pixels. The tests erase two different secrets and check that both files come out identical.
- **Office files** are a zip of small documents. Each one is cleaned or dropped, and any part the app doesn't know is reported instead of trusted.
- **Audio and video** keep only the parts a player needs. The rest is dropped or overwritten with zeros.

## 🔨 Build and test

You need the [.NET SDK](https://dotnet.microsoft.com/download) on Windows. From the `blackout-snip` folder, run:

```powershell
.\tests\run.ps1
```

This builds the app to `bin\BlackoutSnip.exe` and runs every check. The files in [`tests/samples`](../tests/samples/) and [`tests/demo`](../tests/demo/) are made up. They come from [`make_samples.py`](../tests/make_samples.py) and [`make_demo.py`](../tests/make_demo.py).

## 🚀 How a release is made

GitHub builds the app and runs every check each time the code changes. Pushing a tag such as `blackout-snip-v2.1` also publishes the download. The steps are in [this workflow](../../.github/workflows/blackout-snip.yml).

---

<div align="center">

[← Blackout Snip](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
