<div align="center">

# 📖 How to use DICOM Vault

[← DICOM Vault](../README.md)

</div>

---

## 1. Create your vault

Open the app, type your name and choose a password of at least 15 characters. Four or five random words work well. Common words, dates and keyboard patterns are refused. You are the vault's administrator. The app then shows a **recovery key** once. Write it on paper and keep it away from the computer.

If an administrator forgets their password, click **Use the recovery key** on the sign-in screen to choose a new one. The key works once, and you get a new one to write down.

> [!NOTE]
> A vault from version 1.0 is upgraded the first time you open it. Type your name and the password you already use. You get a new recovery key, and version 1.0 can't open the vault after that. Make a new backup afterwards.

## 2. Import

Click **Import DICOM files**, or **Import folder or CD** for a whole disc. Zip files work too. Select a study and click **Add documents** to keep reports or letters with it.

![The library with two studies and their documents](../images/library.png)

> [!WARNING]
> Importing makes an encrypted copy. The original files are still unencrypted, so check the study opens and then delete them.

## 3. Read the images

Double-click a study. Drag series from the left into any view.

| To do this | Use |
|---|---|
| Scroll | Mouse wheel, or **↑ ↓** |
| Choose a tool | **S** scroll, **W** window, **Z** zoom, **P** pan, **M** magnify, **X** locate |
| Measure | **L** length, **A** angle, **B** Cobb, **E** ellipse, **O** rectangle, **V** point, **N** arrow, **T** text |
| CT presets | **1** to **9**, and **0** for the scan's own setting |
| Mark or find a key image | **K** and **J** |
| Play | **Space** |
| Reset the view | **R** |

**Keys** at the top right lists everything.

### Three planes

**MPR / MIP** rebuilds the scan in three directions. With **Locate**, click a spot to find it in every view. Rebuilt views say *Reconstructed*, and measurements on them aren't kept after you close the study.

![The same spot found in three planes](../images/three-planes.png)

### Compare with an older study

Older studies for the same patient are listed on the left. With **Link** on, both scroll together by position.

![New and older scans side by side](../images/compare.png)

## 4. Add other people

Give everyone their own sign-in, so the log shows who did what. Go to **Vault settings → People → Add a person**. The password you type there is temporary, and they have to choose their own when they first sign in.

| | Standard user | Administrator |
|---|---|---|
| Import, view, measure, add notes, print, save copies | ✅ | ✅ |
| Back up, check files, change their own password | ✅ | ✅ |
| Delete studies | | ✅ |
| Manage people, settings and the recovery key | | ✅ |
| Read the activity log | | ✅ |

If someone other than an administrator forgets their password, select them in **People** and click **New temporary password**. When someone leaves, click **Remove**.

## 5. Read the activity log

**Vault settings → Activity log** lists who opened, imported, changed, printed, saved or deleted what, with the patient ID and study, and every wrong password. You can search it, save a copy for Excel, and click **Mark as reviewed** to record that you checked it.

> [!WARNING]
> A saved copy of the log is not encrypted and holds patient IDs.

A line that starts with **WARNING** means part of the log is missing or was changed outside the app. Find out why before you carry on.

## 6. Lock, back up and restore

- **After 5 wrong passwords in a row** you have to wait, from 5 seconds up to 5 minutes. Restarting the app doesn't skip the wait.
- **Ctrl+L** locks at once. The vault also locks after 10 minutes without use, and when Windows locks or sleeps. An administrator can change the time in **Vault settings**.
- **Vault settings → Back up the vault** makes an encrypted copy and compares every file with the vault. Use another drive. Backing up again to the same folder adds what's new, repairs damage and removes what you deleted. The library reminds you after 7 days.
- **Make a new backup after changing a password or removing someone.** Older backups still open with the old passwords.
- **Check every stored file for damage** reads every file and reports problems.
- **Restore a backup** is on the sign-in screen. Lock the vault, choose the backup, then an empty folder. Sign in with the password you used when the backup was made, and the app checks every file. Your backup isn't changed.

---

<div align="center">

[← DICOM Vault](../README.md) · [All tools](../../README.md)

</div>
