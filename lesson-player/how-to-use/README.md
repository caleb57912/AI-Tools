<div align="center">

# 📖 How to use Lesson Player

[← Lesson Player](../README.md)

</div>

---

## 1. Get the page

Open [**Lesson-Player.html**](../source/Lesson-Player.html) and click the **Download raw file** button (a down arrow) at the top right. Double-click the file you downloaded. If it opens in a browser other than Edge or Chrome, right-click it, choose **Open with**, then pick one of those two.

## 2. Choose your folder

Click **Choose folder** and pick the folder your recordings are saved in. When the browser asks, allow it to view and save files there.

![The first screen, with the Choose folder button](../images/choose-folder.png)

You can't pick all of Desktop, Documents or Downloads, because browsers block that. A folder inside one of them is fine.

Next time, click **Choose folder** again. The browser starts at the last folder you used, and your last video opens by itself. It asks every time so that no other web page can get into your folder.

**Recording with OBS?** In **Settings → Output**, set the recording path to this folder and the format to MP4. New recordings are then already in the right place.

## 3. Open a video

Click **Open a video** and pick one. If it is somewhere else, a copy is made in your folder.

## 4. Add comments

Start typing in the box under the video. The video pauses, and the comment keeps the moment you started typing. Press **Enter** to add it.

![A made-up lesson with four comments](../images/player.png)

- Click a time in the list, or a dot under the video, to go to that moment.
- **Edit** and **Delete** are next to each comment. Delete asks for a second click.

## 5. Add notes, links and files

They are under the video. Everything saves by itself, and the top of the page shows when.

![Notes, links, resources and sharing](../images/notes-and-sharing.png)

## 6. Share it

1. Tick what people should see.
2. Click **Make a copy to share**. This makes a new folder that ends in *to share*, inside your folder.
3. Send that whole folder, for example as a zip file or on a USB drive.

People open **Start here.html** in it. If they got a zip file, they need to extract it first.

![What people see when they open a shared lesson](../images/shared-page.png)

## Where things are saved

For a video named `Intro.mp4`, your folder will have:

| Name | What it is |
|---|---|
| `Intro.mp4` | Your video, unchanged |
| `Intro.mp4.notes.json` | Your comments, notes and links |
| `Intro.mp4 files` | The files you added |
| `Intro to share` | The copy to send. Safe to delete afterward |

If you rename or move the video, do the same with the first three so they stay together.

---

<div align="center">

[← Lesson Player](../README.md) · [Source code](../source/) · [All tools](../../README.md)

</div>
