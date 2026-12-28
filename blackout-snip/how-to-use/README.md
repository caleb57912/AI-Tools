<div align="center">

# 📖 How to use Blackout Snip

**Three steps, from a file with secrets to a copy you can share.**

[← Blackout Snip](../README.md)

</div>

---

**Before you start:** [download the app](https://github.com/caleb57912/AI-Tools/releases/download/blackout-snip-v2.1/BlackoutSnip.exe) and open it. There is nothing to install. Windows may show a warning because the app isn't code-signed.

## 1. Add your files

Click **Open files...** and choose one or more, or drag them onto the window. To capture your screen instead, click **New snip** and drag over the part you want.

**What was found** on the left lists what is hiding in the file you clicked. This photo holds the place it was taken:

![A made-up photo, with its hidden details listed on the left](../images/photo.png)

## 2. Black out anything private

This works for pictures, PDFs and snips. Office, audio and video files have no preview, so go to step 3.

| Button | What it does |
|---|---|
| **Black box** | Drag from corner to corner. Everything inside turns solid black |
| **Black brush** | Paint over uneven shapes |
| **Crop** | Drag over the part to keep. The rest is cut off for good |

Scroll to zoom, and drag with the right mouse button to move around. In a PDF, use **<** and **>** to look at every page.

![A card number blacked out on a made-up invoice](../images/marked.png)

> [!WARNING]
> Letting go of the mouse erases, and there is no undo. Press **Esc** while you drag to cancel. If you mark the wrong spot, click **Remove from list** and open the file again. A new snip has no original, so take it again.

### Was it already marked in black?

Black marker on a phone often lets writing show through. Tick **Show faint marks** to lighten the dark areas on screen. If you can read anything, cover it with a **Black box**.

![Writing that shows through a black marker on a made-up letter](../images/faint.png)

## 3. Save the clean copy

Click **Save clean copy...** for one file, or **Save all...** to put every file in one folder. The app checks each copy, then shows a result:

| Result | What it means |
|---|---|
| **PASS** | Hidden details are gone. Look it over once more, then share it |
| **WARN** | It was saved and checked, but read **Check these yourself** first. PDFs, Office files, audio and video always say this |
| **FAIL** | It was not saved. The message says why |

![The result after saving](../images/saved.png)

Share the file that ends in `-clean`. The original still has everything in it.

### Good to know

- **TIFF files with several pages** are saved as a PDF. **Animated GIFs** keep only the first frame.
- **Word files:** tracked changes are accepted, so added text stays and deleted text goes.
- **Text under black highlighting** in Word and PowerPoint turns into █████. Excel cells with black text on black are emptied.
- **Copy picture** copies the page you are looking at, ready to paste into a chat or email.

---

<div align="center">

[← Blackout Snip](../README.md) · [Source code](../source/) · [All tools](../../README.md)

</div>
