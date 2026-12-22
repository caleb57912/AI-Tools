<div align="center">

# 📖 How to use the Password Cleanup Tool

**Five steps, from scattered passwords to one clean list.**

[← Password Cleanup Tool](../README.md)

</div>

---

**Before you start:** [download the app](https://github.com/caleb57912/AI-Tools/releases/download/password-cleanup-tool-v2.0/PasswordCleanupTool.exe) and open it. There is nothing to install. Windows may show a warning because the app isn't code-signed.

## 1. Export your passwords

Do this in every browser you use. Each one saves a file ending in `.csv`. Menu names can differ a little between versions, so each row links to a full guide.

| Browser | Where to find it | Full guide |
|---|---|---|
| **Chrome** | Menu (⋮) → Passwords and autofill → Google Password Manager → Settings → Export passwords | [Google](https://support.google.com/chrome/answer/13068232) |
| **Edge** | Menu (…) → Settings → Passwords and autofill → Microsoft Password Manager → More (…) → Export passwords | [Microsoft](https://support.microsoft.com/en-us/edge/export-passwords-in-microsoft-edge) |
| **Firefox** | Menu (☰) → Passwords → More (…) → Export | [Mozilla](https://support.mozilla.org/en-US/kb/export-login-data-firefox) |
| **Brave** | Menu (☰) → Passwords and autofill → Password Manager → Settings → Export passwords | [1Password](https://support.1password.com/import-brave/) |
| **LastPass** | Vault → Advanced Options → Export | [Bitwarden](https://bitwarden.com/help/import-from-lastpass/) |

> [!WARNING]
> These files show your passwords in plain text. Don't email them or save them in a synced folder such as OneDrive.

## 2. Open the files in the app

Click **Select CSV files** and choose all of your exports at once. Hold **Ctrl** to pick more than one.

![The app after loading two exports](../images/step-1-exports-loaded.png)

## 3. Add any leaked passwords (optional)

If you know a password was in a breach, type it in the box, one per line. The app will find every site that uses it. Skip this if you don't have any.

## 4. Tick the lists you want and save

Tick a box to see a preview at the bottom. Passwords stay hidden unless you tick **Show passwords**. When it looks right, click **Save list(s)**.

### 🧹 Delete duplicate rows

Saves one copy of each login. The preview shows sites that have more than one password saved, so you can check which is current.

![Clean list preview showing two sites with more than one password](../images/step-2-clean-list.png)

### 🚨 Find reused and compromised passwords

Shows which passwords to change. Sites with the same group number share one password, and leaked passwords are listed first in red.

![Report preview with leaked passwords in red](../images/step-3-passwords-to-change.png)

### 📤 LastPass or MyGlue import file

Makes a file you can import into either one. For LastPass, known sites are sorted into folders. You can double-click a name or folder to change it before saving.

![LastPass preview with logins sorted into folders](../images/step-4-lastpass-import.png)

### What gets saved

| List | File name | Shows passwords? |
|---|---|---|
| Clean list | `Logins-Deduped.csv` | Yes |
| Passwords to change | `Passwords-To-Change.xlsx` | Only if you tick **Include passwords in this report** |
| LastPass import | `LastPass-Import.csv` | Yes |
| MyGlue import | `MyGlue-Import.csv` | Yes |

Large LastPass lists are split into several files.

## 5. Clean up

1. Change the passwords on your list, starting with the leaked ones.
2. If you imported into a password manager, check that everything arrived. Exports leave out attachments, authenticator codes and custom fields.
3. Delete the exported files and any saved list that shows passwords, then empty the Recycle Bin.

---

<div align="center">

[← Password Cleanup Tool](../README.md) · [Browser version](../browser-version/) · [All tools](../../README.md)

</div>
