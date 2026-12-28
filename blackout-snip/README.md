<div align="center">

<img src="images/icon.png" alt="" width="96">

# Blackout Snip

**Removes the hidden details from a file before you share it, and blacks out what you mark for good.**

[<img src="https://img.shields.io/badge/⬇_Download_for_Windows-2EA043?style=for-the-badge" alt="Download for Windows" height="40">](https://github.com/caleb57912/AI-Tools/releases/download/blackout-snip-v2.1/BlackoutSnip.exe)

Free · Nothing to install · Works offline

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>

---

## 🤔 The problem it solves

Files say more than you can see. A photo can hold the place it was taken. A black box in a PDF often sits on top of text that anyone can still copy. A Word file can keep deleted sentences, comments and your name.

This app shows what it finds and saves a clean copy. Your original file is never changed.

![The app with a card number blacked out on a made-up invoice](images/marked.png)

*All pictures here use made-up files.*

## ✨ What it cleans

| | |
|---|---|
| 🖼️ **Pictures** | Location, phone model, dates, edit history, thumbnails and parts that were cropped off. JPG, PNG, GIF, BMP, TIFF, WebP, HEIC and AVIF |
| 📄 **PDFs** | Text under black boxes, comments, attachments, scripts and author details. Every page becomes a picture, so its text can't be selected any more |
| 📝 **Word, Excel and PowerPoint** | Author, comments, tracked changes, hidden text, speaker notes, macros, cropped-off parts of pictures and text under black highlighting. DOCX, XLSX and PPTX |
| 🎵 **Audio and video** | Tags, cover pictures, dates, timecodes, invisible data tracks, and location that cameras store inside the frames, between them or as subtitles. The sound and picture stay the same. MP3, WAV, FLAC, M4A, MP4 and MOV |
| ✂️ **New snips** | Capture part of your screen and black things out before anyone sees it |

## 🚀 How it works

1. **Open** your files, or drop them on the window.
2. **Drag** over anything private in a picture or PDF. It turns solid black, with nothing underneath.
3. **Save** the clean copy and share that one.

[**Follow the full steps with pictures →**](how-to-use/)

## 🔒 Is it safe?

- **It works offline.** The app never sends your files anywhere.
- **It keeps nothing.** It only writes the files you choose to save.
- **Every copy is checked.** The app opens each clean copy again and looks for leftovers. If it finds any, the copy is thrown away and you are told.
- **It tells you what it can't clean.** Those points are listed under **Check these yourself**, so read them before you share.
- **The code is public.** Anyone can [read it](source/). The download is [built from it by GitHub](../.github/workflows/blackout-snip.yml).

## 🚧 What it can't do

- **It can't judge what is private.** Anything you can still see or hear in a file stays, unless you black it out.
- **You can't draw on Word, Excel or PowerPoint files.** To black out part of one, save it as a PDF in Office and open that.
- **Blacking out can't be undone.** To start over, remove the file from the list and open the original again.
- It only warns about hidden sheets, hidden rows, pivot tables, files inside files, ordinary subtitles and video that was trimmed but not removed.
- It can't look inside the frames of less common video types, such as AV1 or ProRes. It tells you when that is the case.
- It doesn't open older Office files (`.doc`, `.xls`, `.ppt`), files with a password, MKV, AVI, OGG, SVG or zip files.

## ❓ Questions

**Windows warned me about the app. Why?**
The app isn't code-signed, which is a paid certificate, so Windows doesn't recognize the publisher.

**Why can't it open my HEIC or WebP picture?**
Windows needs add-ons from the Microsoft Store for those:

- **HEIC:** HEIF Image Extensions and HEVC Video Extensions. Microsoft may charge a small amount for the second one.
- **AVIF:** HEIF Image Extensions and AV1 Video Extension.
- **WebP:** WebP Image Extensions.

You can also save the picture as JPG first, which always works.

---

<div align="center">

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>
