<div align="center">

# 📖 How to use DICOM Vault

[← DICOM Vault](../README.md)

</div>

---

## 1. Create your vault

Open the app and choose a password of at least 12 characters. The app then shows a **recovery key** once. Write it on paper and keep it away from the computer. It is the only way in if you forget the password.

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

## 4. Lock and back up

- **Ctrl+L** locks at once. The vault also locks after 10 minutes without use, and when Windows locks or sleeps. Change the time in **Vault settings**.
- **Vault settings → Back up the vault** makes an encrypted copy. Use another drive. Backing up again to the same folder adds what's new and removes what you deleted.
- **Check every stored file for damage** reads every file and reports problems.

---

<div align="center">

[← DICOM Vault](../README.md) · [All tools](../../README.md)

</div>
