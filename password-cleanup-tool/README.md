<div align="center">

<img src="images/icon.png" alt="" width="96">

# Password Cleanup Tool

**Turns scattered browser passwords into one clean list, and shows which ones to change.**

[<img src="https://img.shields.io/badge/⬇_Download_for_Windows-2EA043?style=for-the-badge" alt="Download for Windows" height="40">](https://github.com/caleb57912/AI-Tools/releases/download/password-cleanup-tool-v2.0/PasswordCleanupTool.exe)

Free · Nothing to install · Works offline

[How to use it](how-to-use/) · [Browser version](browser-version/) · [Source code](source/) · [← All tools](../README.md)

</div>

---

## 🤔 The problem it solves

Browsers have been saving your passwords for years. Now the same login is in Chrome and Firefox, some sites have two different passwords saved, and one old password is used everywhere. Sorting that out by hand takes hours.

This tool reads the password lists your browsers can export and does the sorting for you.

![The app listing reused and compromised passwords, using made-up sample data](images/step-3-passwords-to-change.png)

*All pictures here use made-up accounts.*

## ✨ What you get

| | |
|---|---|
| 🧹 **One clean list** | Duplicates are removed. If a site has two different passwords saved, both are kept and pointed out so you can check which is current |
| 🚨 **A list of passwords to change** | Shows every site that shares a password, and any password you say was leaked |
| 📤 **A file ready for a password manager** | Makes an import file for LastPass, sorted into folders, or for MyGlue |

## 🚀 How it works

1. **Export** your saved passwords from each browser.
2. **Open** those files in the app.
3. **Tick** the lists you want and save them.

[**Follow the full steps with pictures →**](how-to-use/)

## 🔒 Is it safe?

- **It works offline.** The app never sends your passwords anywhere.
- **It keeps nothing.** Only the lists you choose to save are written to your computer.
- **Your original files are never changed.**
- **The code is public.** Anyone can [read it](source/). The download is [built from it by GitHub](../.github/workflows/password-cleanup-tool.yml).

Exported password files are plain text that anyone can open, so delete them when you're done. The [last step of the guide](how-to-use/#5-clean-up) covers this.

## ❓ Questions

**Windows warned me about the app. Why?**
The app isn't code-signed, which is a paid certificate, so Windows doesn't recognize the publisher.

**Does it check whether my passwords were leaked?**
Not online. You paste in the passwords you know were leaked, and it finds every site that uses them.

**I don't have Windows.**
Use the [browser version](browser-version/). It does the cleanup and the password check, but doesn't make password manager files.

---

<div align="center">

[How to use it](how-to-use/) · [Browser version](browser-version/) · [Source code](source/) · [← All tools](../README.md)

</div>
