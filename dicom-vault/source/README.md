<div align="center">

# 🛠️ Source code

**For anyone who wants to read, check or build DICOM Vault. To just use it, go to the [tool's page](../README.md).**

</div>

---

The app is C# with Windows Forms. It uses only what comes with Windows, with no outside packages.

## 🧭 What each file does

| File | What it does |
|---|---|
| [`Crypto.cs`](Crypto.cs) | Calls the Windows encryption, hashing and random number functions |
| [`SafeKey.cs`](SafeKey.cs) | Keeps keys scrambled in memory except while they are used |
| [`Passwords.cs`](Passwords.cs) | Decides whether a new password is good enough |
| [`Keys.cs`](Keys.cs) | `vault.key`: the people who can sign in, and the master key sealed for each of them |
| [`Vault.cs`](Vault.cs) | The encrypted store: files, index, activity log, key changes, backup, restore and repair |
| [`Dicom.cs`](Dicom.cs), [`DicomNames.cs`](DicomNames.cs) | Reads and writes DICOM, and removes patient details |
| [`Codecs.cs`](Codecs.cs) | RLE, JPEG, lossless JPEG and JPEG-LS |
| [`Imaging.cs`](Imaging.cs), [`Measure.cs`](Measure.cs) | Pixels, series order, three-plane rebuilds and measurements |
| [`Viewport.cs`](Viewport.cs), [`Viewer.cs`](Viewer.cs) | The viewer |
| [`Library.cs`](Library.cs), [`Importer.cs`](Importer.cs), [`Documents.cs`](Documents.cs) | Study list, importing and documents |
| [`People.cs`](People.cs) | The People and Activity log windows |
| [`MainForm.cs`](MainForm.cs), [`Theme.cs`](Theme.cs) | Sign-in screen, main window, automatic locking and colors |

## 🔐 How the vault is protected

- A random 256-bit master key protects the vault. It is sealed separately for each person and for the recovery key. Each password opens only that person's own key, through PBKDF2-HMAC-SHA-512 with 600,000 rounds.
- Changing or resetting a password, removing someone, changing a role or using the recovery key makes a new master key, so an old copy of `vault.key` no longer opens the vault. If the computer stops half way, the next sign-in finishes the change.
- All encryption, hashing and random numbers come from Windows' own cryptography library (CNG). The tests also run with Windows' FIPS mode on. That doesn't make the app FIPS certified.
- While the vault is open, its keys are kept scrambled by Windows and are only readable for the moment they are used. A test searches the app's memory for them. Typed passwords and decrypted pictures can't be protected this way, and neither is safe from malware on an unlocked computer.
- Wrong sign-ins in a row are counted in `tries.dat`, so the wait goes on after a restart. This slows down guessing in the app. It can't slow down guessing on a stolen copy of the vault, which is why passwords have to be long.
- Each file has its own random key and is encrypted with AES-256-GCM in 1 MB blocks, so blocks can't be changed, reordered or cut off unnoticed.
- The study list and activity log are encrypted too. Each log entry is chained to the one before it, and the position of the last entry is sealed separately, so missing entries are noticed.
- The number of log entries is also written to the Windows Application event log, with a random vault ID and nothing about patients. If an older copy of the log is put back, the app warns at the next sign-in. This needs the event log on the same computer: a computer administrator can clear it, and old events are overwritten in time.
- Wrong passwords are sealed with a public key, so they can be recorded while the vault is locked but only read after signing in. A name that isn't in the vault is recorded as unknown, in case someone typed their password there.
- Roles are enforced by the app. Everyone who can sign in can decrypt the vault, so a skilled person with a valid password could get around them.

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

To run one part, add its name: `vault`, `keys`, `changes`, `security`, `images`, `damaged` or `windows`.

The tests make their own scans, and the window tests run on a hidden desktop.

---

<div align="center">

[← DICOM Vault](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
