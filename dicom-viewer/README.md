<div align="center">

# DICOM Viewer

**Opens medical scans from a disc, folder or zip file, with the tools for reading them.**

[<img src="https://img.shields.io/badge/⬇_Download_for_Windows-2EA043?style=for-the-badge" alt="Download for Windows" height="40">](https://github.com/caleb57912/AI-Tools/releases/download/dicom-viewer-v1.4.0/DicomViewer.exe)

Free · Nothing to install · Works offline

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>

---

> [!IMPORTANT]
> This is not a certified medical device. Do not use it as the only basis for a diagnosis. So far it has only been tested on made-up scans.

The app is not code-signed, so Windows may show a warning the first time.

## 🤔 The problem it solves

Scans arrive on a CD or as a folder of files that Windows can't show. Drop them on this app and they open, with the measuring and comparing tools a reader expects.

![The viewer with measurements on a made-up CT scan](images/viewer.png)

*All pictures here use a computer-made test scan and a made-up patient.*

**No scans yet?** Click **Try a practice scan** in the app. It shows no real patient, so you can try anything.

## ✨ What you get

| | |
|---|---|
| 🎓 **Practice scans** | Nine kinds of made-up scans are built in: CT, MRI, X-ray, mammogram, ultrasound, angiogram, PET, bone scan and photo |
| 📂 **Easy opening** | Files, whole folders, CDs, USB drives and zip files. Drag them in, or use **Open** |
| 🗜️ **Compressed scans** | Opens JPEG, lossless JPEG, JPEG-LS, JPEG 2000 and RLE images |
| 🩻 **A full viewer** | Scroll, window, zoom, pan, magnify, CT presets, up to nine views, cine, rotate and flip |
| 📏 **Measurements** | Click and drag to see a distance live. Also angle, Cobb angle, areas with average and spread, single points, arrows and text |
| 💾 **Saved measurements** | Press **Ctrl+S** to keep measurements and key images in a small separate file. They come back when you open the scans again, and the app warns you before unsaved ones are lost |
| 🧭 **Three planes** | Rebuilds axial, coronal and sagittal views, with MIP, MinIP and average slabs. Click a spot to find it in every view |
| 🕘 **Comparison** | Opens an older study beside the new one and scrolls them together by position |
| 🌈 **PET values** | Shows SUV by body weight when the file has the weight, dose and times, with color scales |
| 📐 **Set the scale** | For X-rays without one, measure an object of known size and type its length |
| 📄 **Reports** | Opens reports and PDFs stored as DICOM files |
| 📤 **Save and print** | Copy a view, save it or all key images as pictures, or print. Names can be hidden first |

## 🚀 How it works

1. **Drag** your files, folder or zip file into the app.
2. **Read** the images, measure them and compare them with older scans.
3. **Save** your measurements or pictures if you want to keep them.

[**Follow the full steps with pictures →**](how-to-use/)

## 🔒 Is it safe?

- **Your scans never change.** The app only writes a file when you choose to save one.
- **Saved measurements hold no patient name**, but do hold image numbers and any notes you typed. Treat the file like the scans.
- **It works offline.** The app has no network features, so it never sends your scans anywhere.
- **The code is public.** Anyone can [read it](source/). The download is [built from it by GitHub](../.github/workflows/dicom-viewer.yml).
- **It has no password.** Your scans are as protected as the place you keep them, so use a Windows sign-in and BitLocker.
- **Saved pictures show the patient's name** unless you turn on **View → Hide patient names**. That can't remove names that are part of the image, which is common on ultrasound.

## ✅ Check your download

To make sure the app is exactly the one published here, open PowerShell in the folder you downloaded it to and run this. It should say `True`:

```powershell
(Get-FileHash .\DicomViewer.exe).Hash -eq '7b9a7d618c07091d1dc31d2a7d86b3e00e8203bb7053372d75876807f07acc7f'
```

| Version 1.4.0 | SHA-256 |
|---|---|
| `DicomViewer.exe` | `7b9a7d618c07091d1dc31d2a7d86b3e00e8203bb7053372d75876807f07acc7f` |
| `DICOM-Practice-Scans.zip` | `90084a2d22342f09db0c30c59f980e005afdae656cae606f8b87e554e8b433d6` |

If it says `False`, delete the file and download it again from this page.

## 🚧 What it can't do

- Show video, or images in the new high-throughput JPEG 2000 format. It tells you when a series uses them.
- Show arrows and notes that another system saved separately from the images.
- Make 3D models, tilted planes or PET-CT overlays.
- Receive scans over a network from a scanner or PACS.

---

<div align="center">

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>
