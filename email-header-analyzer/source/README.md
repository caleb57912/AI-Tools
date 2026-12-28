<div align="center">

# 🛠️ Source code

**For anyone who wants to read, check or build the Windows app.**

[← Email Header Analyzer](../README.md)

</div>

---

The app is written in C# with Windows Forms and targets .NET Framework 4.6.2, so it runs on Windows without installing anything.

## 🧭 What each file does

| File | What it does |
|---|---|
| [`MainForm.cs`](MainForm.cs) | The window: pasting, the three views and the report buttons |
| [`EmailHeaders.cs`](EmailHeaders.cs) | Splits the text into headers and reads names, addresses and dates |
| [`MailRoute.cs`](MailRoute.cs) | Works out the route from the Received headers |
| [`SenderCheck.cs`](SenderCheck.cs) | Runs the checks and decides PASS, WARN or FAIL |
| [`ArcRecord.cs`](ArcRecord.cs) | Reads the results saved before a mail filter, such as Inky, passed the email on |
| [`DomainList.cs`](DomainList.cs) | Finds who a domain belongs to, so `mail.example.co.uk` matches `example.co.uk` |
| [`IpLookup.cs`](IpLookup.cs) | Asks RIPEstat about public IP addresses when the button is clicked |
| [`Report.cs`](Report.cs) | Writes the text report |
| [`Theme.cs`](Theme.cs) | Colors, fonts and rounded buttons |
| `domain-endings.txt.gz` | The [Public Suffix List](https://publicsuffix.org/), under the [Mozilla Public License 2.0](https://mozilla.org/MPL/2.0/) |

Start with `SenderCheck.cs`, which does the main work. Settings you can change are in the **VARIABLES** block at the top of the files that use them.

## 🔨 Build it

You need the [.NET SDK](https://dotnet.microsoft.com/download) on Windows. From this folder, run:

```powershell
dotnet build -c Release
```

The app is saved to `bin\Release\net462\EmailHeaderAnalyzer.exe`.

## 🧪 Test it

From this folder, run:

```powershell
..\tests\run.ps1
```

It checks the app against made-up emails, then opens the window and uses it the way a person would.

## 🚀 How a release is made

GitHub builds and tests the app each time the code changes. Pushing a tag such as `email-header-analyzer-v1.5.0` also publishes the download. The steps are in [this workflow](../../.github/workflows/email-header-analyzer.yml).

---

<div align="center">

[← Email Header Analyzer](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
