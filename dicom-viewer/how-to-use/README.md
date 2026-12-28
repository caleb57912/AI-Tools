<div align="center">

# 📖 How to use DICOM Viewer

**Three steps, from a disc or folder of scans to images you can read and measure.**

[← DICOM Viewer](../README.md)

</div>

---

**Before you start:** [download the app](https://github.com/caleb57912/AI-Tools/releases/download/dicom-viewer-v1.4.0/DicomViewer.exe) and open it. There is nothing to install. Windows may show a warning because the app isn't code-signed.

## Start with a practice scan

Click **Try a practice scan**, then pick a type. Each one suggests something to try. They were made by a computer and show no real patient.

![The practice scans that come with the app](../images/practice.png)

In the viewer, they are under **Open → Practice scan**. To practice opening files too, download [the same scans as a zip file](https://github.com/caleb57912/AI-Tools/releases/download/dicom-viewer-v1.4.0/DICOM-Practice-Scans.zip) and drag it into the window.

## 1. Open your scans

Drag files, a folder or a zip file into the window. You can also click **Open files**, or **Open folder or CD** for a whole disc.

If everything belongs to one patient, the newest study opens right away. Otherwise you get a list. Double-click a study to view it. **Studies** at the top left brings you back to the list.

![The list of open studies](../images/studies.png)

## 2. Read the images

Drag series from the left into any view.

| To do this | Use |
|---|---|
| Scroll | Mouse wheel, or **↑ ↓** |
| Choose a tool | **S** scroll, **W** window, **Z** zoom, **P** pan, **M** magnify, **X** locate |
| Measure a distance | Click **Measurement** or press **L**, then click and drag. The size shows while you drag |
| Other marks | **A** angle, **B** Cobb, **E** ellipse, **O** rectangle, **V** point, **N** arrow, **T** text |
| CT presets | **1** to **9**, and **0** for the scan's own setting |
| Mark or find a key image | **K** and **J** |
| Play | **Space** |
| Reset the view | **R** |
| Full screen | **F11** |
| Copy or print the view | **Ctrl+C** or **Ctrl+P** |

**Keys** at the top right lists everything.

### Three planes

**MPR / MIP** rebuilds the scan in three directions. With **Locate**, click a spot to find it in every view. Rebuilt views say *Reconstructed*.

![The same spot found in three planes](../images/three-planes.png)

### Compare with an older study

Open both studies. Older ones for the same patient are listed on the left. With **Link** on, both scroll together by position.

![New and older scans side by side](../images/compare.png)

### PET scans

Values show as **SUV** when the file has what's needed. If they show as **BQML**, something is missing, such as the patient's weight. **Presets** has SUV ranges and color scales.

### X-rays without a scale

If lengths show in pixels, draw a length over something of known size, such as a marker. Then choose **More marks → Set the scale from the selected length** and type its size in mm. This is only exact for objects at the same depth as the marker.

## 3. Save or print

> [!TIP]
> Press **Ctrl+S** to save measurements and key images. The app suggests the folder your scans are in. Keep the file there and they come back when you open the scans again. If you close the app first, it asks whether to save.

Use the **Save** menu to copy the view, save it as a picture, save every key image of the series, or print. To leave the patient's name out, choose **View → Hide patient names** first.

---

<div align="center">

[← DICOM Viewer](../README.md) · [Source code](../source/) · [All tools](../../README.md)

</div>
