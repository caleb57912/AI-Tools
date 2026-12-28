<div align="center">

# 🛠️ Source code

**For anyone who wants to read, check or build DICOM Viewer. To just use it, go to the [tool's page](../README.md).**

[← DICOM Viewer](../README.md)

</div>

---

The app is C# with Windows Forms. It uses only what comes with Windows, with no outside packages.

## 🧭 What each file does

| File | What it does |
|---|---|
| [`Studies.cs`](Studies.cs) | Finds and reads DICOM files in folders, discs and zip files |
| [`Dicom.cs`](Dicom.cs), [`DicomNames.cs`](DicomNames.cs) | Reads the DICOM format |
| [`Codecs.cs`](Codecs.cs), [`Jpeg2000.cs`](Jpeg2000.cs) | RLE, JPEG, lossless JPEG, JPEG-LS and JPEG 2000 |
| [`Imaging.cs`](Imaging.cs), [`Measure.cs`](Measure.cs) | Pixels, SUV, series order, three-plane rebuilds and measurements |
| [`Measurements.cs`](Measurements.cs) | Saves measurements in a file of their own and reads them back |
| [`Practice.cs`](Practice.cs), `practice.zip` | The practice scans that come with the app |
| [`Viewport.cs`](Viewport.cs), [`Viewer.cs`](Viewer.cs) | The viewer |
| [`StudyList.cs`](StudyList.cs), [`Documents.cs`](Documents.cs) | The list of open studies, reports and PDFs |
| [`MainForm.cs`](MainForm.cs), [`Theme.cs`](Theme.cs) | Main window and colors |

## 🔨 Build and test

Windows already includes the compiler. From this folder:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /noconfig "@build.rsp"
```

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /noconfig "@..\tests\build.rsp"
```

The app and tests are saved in `dicom-viewer\bin`. Give the tests a new folder to work in:

```powershell
..\bin\Tests.exe C:\Temp\viewer-test
```

The practice scans are computed by [`PracticeScans.cs`](../tests/PracticeScans.cs), so no real patient is in them. To make them again, run `..\bin\Tests.exe practice <new folder> <path to opj_compress.exe>`.

To run one part, add its name: `opening`, `images`, `damaged` or `windows`.

The tests make their own scans, and the window tests run on a hidden desktop. The JPEG 2000 test images in `tests/jpeg2000.zip` are computer-made pictures compressed with [OpenJPEG](https://github.com/uclouvain/openjpeg), to check that this app reads the same pixels.

## 🚀 How a release is made

GitHub builds the app and runs every test each time the code changes. Pushing a tag such as `dicom-viewer-v1.4.0` also publishes the download with its SHA-256 hashes. The steps are in [this workflow](../../.github/workflows/dicom-viewer.yml).

---

<div align="center">

[← DICOM Viewer](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
