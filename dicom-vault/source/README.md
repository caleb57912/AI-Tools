<div align="center">

# 🛠️ Source code

**For anyone who wants to read, check or build DICOM Vault. To just use it, go to the [tool's page](../README.md).**

</div>

---

The app is C# with Windows Forms. It uses only what comes with Windows, with no outside packages.

## 🧭 What each file does

| File | What it does |
|---|---|
| [`Crypto.cs`](Crypto.cs) | Calls the Windows encryption functions |
| [`Vault.cs`](Vault.cs) | The encrypted store: keys, files, index, activity log, backup and repair |
| [`Dicom.cs`](Dicom.cs), [`DicomNames.cs`](DicomNames.cs) | Reads and writes DICOM, and removes patient details |
| [`Codecs.cs`](Codecs.cs) | RLE, JPEG, lossless JPEG and JPEG-LS |
| [`Imaging.cs`](Imaging.cs), [`Measure.cs`](Measure.cs) | Pixels, series order, three-plane rebuilds and measurements |
| [`Viewport.cs`](Viewport.cs), [`Viewer.cs`](Viewer.cs) | The viewer |
| [`Library.cs`](Library.cs), [`Importer.cs`](Importer.cs), [`Documents.cs`](Documents.cs) | Study list, importing and documents |
| [`MainForm.cs`](MainForm.cs), [`Theme.cs`](Theme.cs) | Lock screen, main window, automatic locking and colors |

## 🔐 How the vault is protected

- A random 256-bit master key is wrapped twice: once by your password (PBKDF2-HMAC-SHA-512, 600,000 rounds) and once by the recovery key.
- Each file has its own random key and is encrypted with AES-256-GCM in 1 MB blocks, so blocks can't be changed, reordered or cut off unnoticed.
- The study list and activity log are encrypted too, and each log entry is chained to the one before it.
- Someone who can write to the vault folder could replace the whole folder with an older copy of itself. The app can't detect that.

## 🔨 Build and test

Windows already includes the compiler. From this folder:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /noconfig "@build.rsp"
```

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /noconfig "@..\tests\build.rsp"
```

The app and tests are saved in `dicom-vault\bin`. Give the tests a new folder to work in:

```powershell
..\bin\Tests.exe C:\Temp\vault-test
```

The tests make their own scans, and the window tests run on a hidden desktop.

---

<div align="center">

[← DICOM Vault](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
