<div align="center">

# 🛠️ Source code

**For anyone who wants to read, check or build the Windows app. To just use it, go to the [tool's page](../README.md).**

[← Password Cleanup Tool](../README.md)

</div>

---

The app is written in C# with Windows Forms and targets .NET Framework 4.6.2, so it runs on Windows without installing anything.

## 🧭 What each file does

| File | What it does |
|---|---|
| [`MainForm.cs`](MainForm.cs) | The window: buttons, previews and saving |
| [`PasswordList.cs`](PasswordList.cs) | Reads the exports, removes duplicates and finds reused or leaked passwords |
| [`LastPassList.cs`](LastPassList.cs) | Builds the LastPass import file and sorts sites into folders |
| [`MyGlueList.cs`](MyGlueList.cs) | Builds the MyGlue import file |
| [`ExcelReport.cs`](ExcelReport.cs) | Writes the Excel report of passwords to change |
| [`Theme.cs`](Theme.cs) | Colors, fonts and rounded buttons |
| [`PasswordCleanupTool.csproj`](PasswordCleanupTool.csproj) | Build settings and version number |
| `app.ico`, `window.ico`, `app.manifest` | Icons and Windows settings |

Start with `PasswordList.cs`, which does the main work. Settings you can change, such as file names and folder rules, are in the **VARIABLES** block at the top of the files that use them.

## 🔨 Build it

You need the [.NET SDK](https://dotnet.microsoft.com/download) on Windows. From this folder, run:

```powershell
dotnet build -c Release
```

The app is saved to `bin\Release\net462\PasswordCleanupTool.exe`.

## 🚀 How a release is made

GitHub builds the app and checks that it opens each time the code changes. Pushing a tag such as `password-cleanup-tool-v2.0` also publishes the download, with the app's SHA-256 hash in the release notes. The steps are in [this workflow](../../.github/workflows/password-cleanup-tool.yml).

---

<div align="center">

[← Password Cleanup Tool](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
