<div align="center">

# 🔑 Password Cleanup Tool

**Turns messy password exports into one clean list and shows which passwords to change.**

<img src="https://img.shields.io/badge/Version-2.0-2EA043?style=for-the-badge">
<img src="https://img.shields.io/badge/Platform-Windows-0078D4?style=for-the-badge">
<img src="https://img.shields.io/badge/Language-C%23-512BD4?style=for-the-badge&logo=dotnet&logoColor=white">

</div>

---

![Password Cleanup Tool with sample data](screenshot.png)

## ⬇️ Get it

| Version | How | What you get |
|---|---|---|
| **Windows app** | Download `PasswordCleanupTool.exe` from the [latest release](../../../releases/latest) and open it | Everything |
| **Browser version** | Save [web-version.html](web-version.html) to your computer and open it in a browser | Removes duplicates and finds reused or compromised passwords, but doesn't make LastPass or MyGlue files |

There is nothing to install. The app isn't code-signed, so Windows may show a warning the first time.

## ▶️ Use it

1. **Export your passwords** as a CSV file from the password settings of each browser, or from LastPass.
2. Click **Select CSV files** and choose all of them.
3. If you know some passwords were in a breach, paste them in, one per line.
4. Tick the lists you want, look over the preview, and click **Save list(s)**.
5. **Clean up.** Once you've checked the results, delete the exports and saved lists that contain passwords.

## 📤 What you can save

| List | File | Contains passwords |
|---|---|---|
| Clean list without duplicates | `Logins-Deduped.csv` | Yes |
| Passwords to change | `Passwords-To-Change.xlsx` | Only if you tick the box |
| LastPass import | `LastPass-Import.csv` | Yes |
| MyGlue import | `MyGlue-Import.csv` | Yes |

## 🔒 Good to know

- Files with passwords are plain text, so anyone who can open them can read them. Don't email them or leave them in a synced folder.
- The app doesn't look up breaches online. It only checks against the passwords you paste in.
- Browser and LastPass exports leave out things like attachments. Check the import before deleting anything from the original.

## 🛠️ Build it yourself

You need the .NET SDK on Windows. The app targets .NET Framework 4.6.2.

```powershell
dotnet build -c Release
```

---

<div align="center">

[← Back to AI Tools](../README.md)

</div>
