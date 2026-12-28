<div align="center">

# 🤖 AI Tools

**Free, offline Windows tools that keep private data, such as passwords and medical scans, on your own computer.**

<img src="https://img.shields.io/badge/Status-2_tools_ready-2EA043?style=for-the-badge" alt="Status: 2 tools ready">
<img src="https://img.shields.io/badge/C%23-Windows_Forms-512BD4?style=for-the-badge" alt="Main tech: C# with Windows Forms">
<img src="https://img.shields.io/badge/Focus-Privacy_%26_password_hygiene-0A7E8C?style=for-the-badge" alt="Focus: privacy and password hygiene">
<img src="https://img.shields.io/badge/Built_with-Claude-D97757?style=for-the-badge&logo=claude&logoColor=white" alt="Built with Claude">

</div>

---

> ### 📖 Start here: [**Password Cleanup Tool →**](password-cleanup-tool/)
> Find the passwords you reuse and get them into one clean list. Have medical scans to open instead? Go to the [**DICOM Viewer →**](dicom-viewer/)

## 🎯 What it does

These tools solve everyday computer problems without uploading anything. Each one has its own page that explains what it does, how to get it and how to use it. You don't need to know how to code, and there is nothing to install.

## 🔑 Password Cleanup Tool

**Passwords saved in three different browsers? This puts them in one clean list and tells you which ones to change.**

<a href="password-cleanup-tool/"><img src="password-cleanup-tool/images/step-3-passwords-to-change.png" alt="Password Cleanup Tool listing reused and compromised passwords, using made-up sample data" width="720"></a>

- 🧹 **Removes duplicates** across Chrome, Edge, Brave, Firefox and LastPass
- 🚨 **Finds risky passwords** that you reuse or that you know were leaked
- 🔌 **Works offline**, so your passwords never leave your computer

| I want to... | Go to |
|---|---|
| See what it does | [**Password Cleanup Tool →**](password-cleanup-tool/) |
| Get it for Windows | [**⬇️ Download the app**](https://github.com/caleb57912/AI-Tools/releases/download/password-cleanup-tool-v2.0/PasswordCleanupTool.exe) |
| Follow the steps with pictures | [**How to use it →**](password-cleanup-tool/how-to-use/) |
| Use it on a Mac or Linux computer | [**Browser version →**](password-cleanup-tool/browser-version/) |
| Read the code | [**Source code →**](password-cleanup-tool/source/) |

## 🩻 DICOM Viewer

**Got medical scans on a disc or in a folder? This opens them, with the tools for reading them.**

<a href="dicom-viewer/"><img src="dicom-viewer/images/viewer.png" alt="DICOM Viewer showing measurements on a made-up CT scan" width="720"></a>

- 📂 **Opens scans** from folders, CDs and zip files, and never changes them
- 🎓 **Has practice scans built in**, so you can learn it without a real patient's images
- 📏 **Measures as you drag**, and can save your measurements for next time
- 🧭 **Compares and rebuilds**, with older scans side by side and views from three directions
- 🔌 **Works offline**, so scans never leave your computer

It is not a certified medical device, so do not use it as the only basis for a diagnosis.

| I want to... | Go to |
|---|---|
| See what it does | [**DICOM Viewer →**](dicom-viewer/) |
| Get it for Windows | [**⬇️ Download the app**](https://github.com/caleb57912/AI-Tools/releases/download/dicom-viewer-v1.4.0/DicomViewer.exe) |
| Follow the steps with pictures | [**How to use it →**](dicom-viewer/how-to-use/) |
| Read the code | [**Source code →**](dicom-viewer/source/) |

## 🔒 Security notes

- **Nothing is uploaded.** Neither app has any code that connects to the internet. An automated test also checks that DICOM Viewer opens no network connections.
- **Your original files stay as they are.** The tools only write the files you choose to save. Saved password lists are plain text, so delete them when you're done.
- **The apps are not code-signed.** Windows may show a warning the first time you open one.
- **You can check your download.** Each app's SHA-256 hash, a fingerprint of the file, is published with it. Here is how for the [Password Cleanup Tool](password-cleanup-tool/#-check-your-download) and [DICOM Viewer](dicom-viewer/#-check-your-download).
- **The builds are public.** GitHub builds each download from the code here, using [these steps](.github/workflows/). The outside action they use is pinned to an exact commit, so it can't change unnoticed.
- **All sample data is made up.** No real passwords or patient scans are in this repo.

## 🧰 Tech stack

| Tool | Purpose |
|---|---|
| C# and Windows Forms | Both Windows apps |
| .NET Framework | Runs the apps. No outside packages ship with them |
| HTML and JavaScript | The browser version of the Password Cleanup Tool, in a single file |
| GitHub Actions | Builds and checks each app when its code changes, and publishes the downloads |
| Claude | Writes the code, as explained below |

## 💡 How these are made

I bring the problem and make the design decisions. Claude, Anthropic's AI assistant, writes the code. All of it is here for anyone to read.

## 📁 Repository map

| Folder | What's inside |
|---|---|
| [`password-cleanup-tool/`](password-cleanup-tool/) | The tool's page, [picture guide](password-cleanup-tool/how-to-use/), [browser version](password-cleanup-tool/browser-version/) and [source code](password-cleanup-tool/source/) |
| [`dicom-viewer/`](dicom-viewer/) | The tool's page, [picture guide](dicom-viewer/how-to-use/), [source code](dicom-viewer/source/) and [automated tests](dicom-viewer/tests/) |
| [`.github/workflows/`](.github/workflows/) | The build, check and release steps for each tool |

## 🔗 Related work

| Repo | Focus |
|---|---|
| [SOC-Homelab](https://github.com/caleb57912/SOC-Homelab) | Detect and respond: a SOC segment defending a real home network |
| [Threat-Triages](https://github.com/caleb57912/Threat-Triages) | Real EDR, email and sign-in alert triages, sanitized, with runbooks |
| [AWS-Migration-Design](https://github.com/caleb57912/AWS-Migration-Design) | Cloud security architecture: a HIPAA-aligned migration in Terraform |
| [Coding-Projects](https://github.com/caleb57912/Coding-Projects) | Python security tooling, built from real tasks |

---

<div align="center">

**Caleb Santora** · Security+ · CySA+ · SecurityX · Associate of ISC2

[GitHub Profile](https://github.com/caleb57912)

</div>
