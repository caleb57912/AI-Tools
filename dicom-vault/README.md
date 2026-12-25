<div align="center">

# DICOM Vault

**Keeps medical images and documents encrypted on your computer, with a viewer built for reading them.**

Free · Nothing to install · Works offline

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>

---

> [!IMPORTANT]
> This is not a certified medical device. Do not use it as the only basis for a diagnosis.

## 🤔 The problem it solves

Scans arrive on a CD or as a folder of files that anyone using the computer can open. This app stores them, along with reports and letters, in one encrypted vault. Each person signs in with their own name and password.

![The viewer with measurements on a made-up CT scan](images/viewer.png)

*All pictures here use a computer-made test scan and a made-up patient.*

## ✨ What you get

| | |
|---|---|
| 🔒 **An encrypted vault** | Images, documents, patient names, notes and measurements are all encrypted. It locks by itself when you step away |
| 👥 **People and a log** | Administrators and standard users. An encrypted log records who opened, changed, printed or saved what, and wrong passwords |
| 🩻 **A full viewer** | Scroll, window, zoom, pan, magnify, CT presets, up to nine views, cine, rotate and flip |
| 📏 **Measurements** | Length, angle, Cobb angle, areas with average and spread, single points, arrows and text |
| 🧭 **Three planes** | Rebuilds axial, coronal and sagittal views, with MIP, MinIP and average slabs. Click a spot to find it in every view |
| 🕘 **Comparison** | Opens an older study beside the new one and scrolls them together by position |
| 📄 **Documents** | Keeps PDFs, pictures, text and Word files with the study |
| 📤 **Safe sharing** | Saves copies with the patient's details removed from the file tags |
| 💾 **Checked backups** | Compares every file in the backup with the vault, reminds you when one is due, and restores from the sign-in screen |

## 🔒 Is it safe?

- **Strong, standard encryption.** AES-256-GCM, using the encryption built into Windows. Changed or damaged files are detected and refused.
- **Strong passwords.** New passwords need 15 characters and can't be common words, dates or keyboard patterns. Wrong tries bring a wait that restarting the app doesn't skip.
- **Passwords are never stored.** If every password and the recovery key are lost, nobody can open the vault.
- **Old passwords stop working.** After a password change, not even an old copy of the vault's key file opens it.
- **It works offline.** The app has no network features.
- **Nothing is decrypted to disk** unless you choose to save a copy.

What it can't protect against:

- **The files you import stay where they were, unencrypted.** Delete them yourself after checking the import.
- **An unlocked vault.** While it's open, malware on the computer or someone at the keyboard can see what you see. Windows may also write memory to disk, so turn on BitLocker or device encryption.
- **Old backups.** They still open with the passwords from the day they were made. Delete the ones you no longer need.
- **File sizes, counts and names of people.** The number and size of files, and the names people sign in with, are visible to anyone who can open the vault folder. Patient names are not.
- **Names burned into the picture.** Removing patient details cleans the file tags, not text that is part of the image, which is common on ultrasound.

## 🚧 What it can't do

- Show JPEG 2000 images or video. They are stored safely and can be saved out again.
- Make 3D models, tilted planes or PET SUV values.
- Be shared between Windows accounts. The vault folder only opens for the account that made it and for computer administrators.
- Make you HIPAA compliant by itself. That also depends on your policies, training and computers.
- Receive scans over a network from a scanner or PACS.
- Preview Word files. Save a copy to open one.

---

<div align="center">

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>
